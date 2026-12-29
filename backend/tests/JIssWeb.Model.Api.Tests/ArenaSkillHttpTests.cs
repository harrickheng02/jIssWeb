using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;

namespace JIssWeb.Model.Api.Tests;

[Collection("ForumAntiSpam")]
public sealed class ArenaSkillHttpTests(ForumAntiSpamIntegrationFixture fx)
{
    private IMongoDatabase Db => fx.Factory.Services.GetRequiredService<IMongoClient>().GetDatabase(fx.DatabaseName);
    private IMongoCollection<InAppNotificationRecord> Inbox =>
        Db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);
    private IMongoCollection<ArenaInquiryTaskRecord> Tasks => Db.GetCollection<ArenaInquiryTaskRecord>("arena_inquiry_tasks");

    private async Task<ObjectId> GrantAsync(string user, string skill)
    {
        var id = ObjectId.GenerateNewId();
        await Db.GetCollection<BsonDocument>("user_skill_inventory").InsertOneAsync(new BsonDocument
        {
            { "_id", id }, { "UserId", user }, { "SkillId", skill },
            { "GrantedAtUtc", DateTime.UtcNow }, { "Consumed", false },
        });
        return id;
    }

    private static HttpRequestMessage Inquiry(string user, string target = "ask-recipient") => new(HttpMethod.Post, "/api/arena/skills/public-inquiry")
    {
        Content = JsonContent.Create(new { targetUserId = target, question = "你怎么看待这场讨论？" }),
        Headers = { Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(user)) },
    };

    [Fact]
    public async Task Inquiry_uses_registered_gate_and_returns_pending_state_without_target()
    {
        const string user = "skill-reviewer";
        await GrantAsync(user, "public_inquiry");
        var gate = new FixedModerationGate
        {
            Decision = new ModerationDecision("pending_review", true, new ModerationVerdict("spam", 0.96, "review")),
        };
        using var factory = fx.CreateFactory(b => b.ConfigureTestServices(s => s.AddSingleton<IContentModerationGate>(gate)));
        using var client = factory.CreateClient();
        var response = await client.SendAsync(Inquiry(user));
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("ask-recipient", json);
        Assert.Equal(1, gate.Calls);
        var data = JsonDocument.Parse(json).RootElement.GetProperty("data");
        Assert.Equal("pending_review", data.GetProperty("state").GetString());
        var id = data.GetProperty("postId").GetString();
        var post = await Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName).Find(p => p.Id == id).SingleAsync();
        Assert.Equal("pending_review", post.State);
        Assert.Equal("spam", post.ModerationFlag);
        Assert.Equal(post.Body, post.Excerpt);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/forum/posts/" + id)).StatusCode);
        Assert.False(await Inbox.Find(n => n.PostId == id).AnyAsync());
        await ApproveAsync(id!, user, ForumModerationSources.Llm);
        var readAt = DateTime.UtcNow.AddMinutes(-1);
        await Inbox.UpdateOneAsync(n => n.PostId == id, Builders<InAppNotificationRecord>.Update.Set(n => n.ReadAtUtc, readAt));
        await ApproveAsync(id!, user, ForumModerationSources.Duplicate);
        var notice = await Inbox.Find(n => n.PostId == id).SingleAsync();
        Assert.Equal("ask-recipient", notice.RecipientSubId);
        Assert.Equal("ArenaInquiry", notice.Type);
        Assert.Equal(readAt, notice.ReadAtUtc!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Equal(user, notice.ActorSubId);
    }

    [Fact]
    public async Task Direct_publication_does_not_charge_the_recipient_for_the_automated_review()
    {
        const string sender = "review-gate-sender", receiver = "review-gate-recipient";
        await GrantAsync(sender, "public_inquiry");
        var gate = new Mock<IContentModerationGate>();
        var passed = DateTime.MaxValue;
        gate.Setup(g => g.EvaluateAsync(It.IsAny<ModerationRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await Task.Delay(25);
                passed = DateTime.UtcNow.AddMilliseconds(-1);
                return ModerationDecision.Pass;
            });
        var effect = new ArenaSkillEffectsService(Db, gate.Object);
        var result = await effect.PublicInquiryAsync(sender, receiver, "你认为原因是什么？");
        var task = await Tasks.Find(t => t.InquiryPostId == result!.PostId).SingleAsync();
        Assert.InRange(task.RespondByUtc, passed.AddHours(24), DateTime.UtcNow.AddHours(24));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_question_under_long_review_gets_a_single_full_window_on_first_publication(bool resume)
    {
        const string sender = "review-window-sender", receiver = "review-window-reader";
        await GrantAsync(sender, "public_inquiry");
        var gate = new FixedModerationGate
        {
            Decision = new ModerationDecision("pending_review", true, new ModerationVerdict("spam", 0.96, "review")),
        };
        using var factory = fx.CreateFactory(b => b.ConfigureTestServices(s => s.AddSingleton<IContentModerationGate>(gate)));
        using var client = factory.CreateClient();
        using var response = await client.SendAsync(Inquiry(sender, receiver));
        response.EnsureSuccessStatusCode();
        var postId = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement
            .GetProperty("data").GetProperty("postId").GetString()!;
        var submission = DateTime.UtcNow.AddDays(-4);
        await Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName).UpdateOneAsync(p => p.Id == postId,
            Builders<ForumPostRecord>.Update.Set(p => p.CreatedAtUtc, submission));
        await Tasks.UpdateOneAsync(t => t.InquiryPostId == postId, Builders<ArenaInquiryTaskRecord>.Update
            .Set(t => t.CreatedAtUtc, submission).Set(t => t.RespondByUtc, submission.AddHours(24)));
        Assert.False(await Inbox.Find(n => n.PostId == postId).AnyAsync());
        var before = DateTime.UtcNow.AddMilliseconds(-1);
        await ApproveAsync(postId, sender, ForumModerationSources.Llm, resume: resume);
        var first = await Tasks.Find(t => t.InquiryPostId == postId).SingleAsync();
        Assert.InRange(first.RespondByUtc, before.AddHours(24), DateTime.UtcNow.AddHours(24));
        Assert.Equal(submission, first.CreatedAtUtc, TimeSpan.FromMilliseconds(1));
        var notice = await Inbox.Find(n => n.PostId == postId).SingleAsync();
        Assert.Equal(receiver, notice.RecipientSubId);
        await ApproveAsync(postId, sender, ForumModerationSources.Duplicate);
        var again = await Tasks.Find(t => t.InquiryPostId == postId).SingleAsync();
        Assert.Equal(first.RespondByUtc, again.RespondByUtc);
        Assert.Equal(1, await Inbox.CountDocumentsAsync(n => n.PostId == postId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Resuming_after_publication_keeps_the_first_deadline_and_counts_an_intervening_reply(bool replied)
    {
        // Simulate the interruption between publishing the post and activating the task.
        const string sender = "resume-question-sender", receiver = "resume-question-reader";
        var id = ObjectId.GenerateNewId().ToString();
        var published = DateTime.UtcNow.AddHours(-3);
        var post = new ForumPostRecord
        {
            Id = id, AuthorSubId = sender, Title = "公开质询", Body = "还有别的解释吗？", Board = "general",
            State = "published", IsInquiry = true, CreatedAtUtc = published.AddDays(-3),
            InquiryPublishedAtUtc = published,
        };
        await Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName).InsertOneAsync(post);
        await Tasks.InsertOneAsync(new ArenaInquiryTaskRecord
        {
            InquiryPostId = id, TargetUserId = receiver, NotificationPending = true, AwaitingPublication = true,
            CreatedAtUtc = published.AddDays(-3), RespondByUtc = published.AddDays(-2),
        });
        if (replied)
            await Db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName).InsertOneAsync(new ForumReplyRecord
            {
                Id = ObjectId.GenerateNewId().ToString(), PostId = id, AuthorSubId = receiver, Body = "另一种解释。",
                State = "published", CreatedAtUtc = published.AddMinutes(3),
            });
        await ApproveAsync(id, sender, ForumModerationSources.Llm, resume: true);
        var task = await Tasks.Find(t => t.InquiryPostId == id).SingleAsync();
        Assert.False(task.AwaitingPublication);
        Assert.Equal(published.AddDays(1), task.RespondByUtc, TimeSpan.FromMilliseconds(1));
        Assert.Equal(replied, task.Responded);
        Assert.Equal(!replied, await Inbox.Find(n => n.PostId == id).AnyAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unread_poll_during_activation_does_not_prevent_credit_for_an_intervening_reply(bool pending)
    {
        var id = ObjectId.GenerateNewId().ToString();
        const string receiver = "activation-reader", sender = "activation-author";
        var start = DateTime.UtcNow.AddHours(-2);
        await Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName).InsertOneAsync(new ForumPostRecord
        {
            Id = id, AuthorSubId = sender, IsInquiry = true, Title = "公开质询", Board = "general",
            State = "published", InquiryPublishedAtUtc = start, CreatedAtUtc = start.AddDays(-3),
        });
        await Db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName).InsertOneAsync(new ForumReplyRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), PostId = id, AuthorSubId = receiver, State = "published",
            CreatedAtUtc = start.AddMinutes(1), Body = "已回应",
        });
        // 模拟已解除待发布、尚未来得及补认回复。旧任务可能已经清除了待通知标记。
        await Tasks.InsertOneAsync(new ArenaInquiryTaskRecord
        {
            InquiryPostId = id, TargetUserId = receiver, NotificationPending = pending,
            CreatedAtUtc = start.AddDays(-3), RespondByUtc = start.AddDays(1),
        });
        if (pending)
            await Db.GetCollection<BsonDocument>("arena_inquiry_tasks").UpdateOneAsync(
                new BsonDocument("InquiryPostId", id), Builders<BsonDocument>.Update.Set("ReplyCheckPending", true));
        using var poll = new HttpRequestMessage(HttpMethod.Get, "/api/forum/notifications/unread-count")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(receiver)) },
        };
        (await fx.Client.SendAsync(poll)).EnsureSuccessStatusCode();
        Assert.False(await Inbox.Find(n => n.PostId == id).AnyAsync());
        await ApproveAsync(id, sender, ForumModerationSources.Llm, resume: true);
        var task = await Tasks.Find(t => t.InquiryPostId == id).SingleAsync();
        Assert.True(task.Responded);
        Assert.Equal(start.AddDays(1), task.RespondByUtc, TimeSpan.FromMilliseconds(1));
        Assert.False(await Inbox.Find(n => n.PostId == id).AnyAsync());
    }

    [Fact]
    public async Task Later_discussion_and_reapproval_of_an_expired_public_post_cannot_reopen_it()
    {
        const string sender = "old-question-sender", receiver = "old-question-reader";
        await GrantAsync(sender, "public_inquiry");
        using var question = await fx.Client.SendAsync(Inquiry(sender, receiver));
        question.EnsureSuccessStatusCode();
        var id = JsonDocument.Parse(await question.Content.ReadAsStringAsync()).RootElement
            .GetProperty("data").GetProperty("postId").GetString()!;
        var cutoff = DateTime.UtcNow.AddHours(-1);
        await Tasks.UpdateOneAsync(t => t.InquiryPostId == id, Builders<ArenaInquiryTaskRecord>.Update
            .Set(t => t.CreatedAtUtc, cutoff.AddHours(-24)).Set(t => t.RespondByUtc, cutoff));
        await ApproveAsync(id, sender, ForumModerationSources.Duplicate);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/forum/posts/{id}/replies")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(receiver)) },
            Content = JsonContent.Create(new { body = "错过时限，但我还想补充意见。" }),
        };
        (await fx.Client.SendAsync(request)).EnsureSuccessStatusCode();
        var final = await Tasks.Find(t => t.InquiryPostId == id).SingleAsync();
        Assert.Equal(cutoff, final.RespondByUtc, TimeSpan.FromMilliseconds(1));
        Assert.False(final.Responded);
        Assert.Equal(1, await Inbox.CountDocumentsAsync(n => n.PostId == id && n.Type == "ArenaInquiry"));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public async Task An_approved_reply_counts_by_original_submission_time(int offsetMs, bool expected)
    {
        var id = ObjectId.GenerateNewId().ToString();
        var reply = ObjectId.GenerateNewId().ToString();
        var deadline = DateTime.UtcNow.AddHours(-1);
        const string receiver = "response-clock-test";
        await Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName).InsertOneAsync(new ForumPostRecord
        {
            Id = id, AuthorSubId = "clock-sender", Title = "公开质询", Body = "你有什么建议？", Board = "general",
            State = "published", CreatedAtUtc = deadline.AddDays(-1), IsInquiry = true,
        });
        await Tasks.InsertOneAsync(new ArenaInquiryTaskRecord
        {
            InquiryPostId = id, CreatedAtUtc = deadline.AddDays(-1), RespondByUtc = deadline, TargetUserId = receiver,
        });
        await Db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName).InsertOneAsync(new ForumReplyRecord
        {
            Id = reply, PostId = id, AuthorSubId = receiver, Body = "我的建议。", State = "pending_review",
            CreatedAtUtc = deadline.AddMilliseconds(offsetMs),
        });
        await ApproveAsync(id, receiver, ForumModerationSources.Llm, reply);
        Assert.Equal(expected, (await Tasks.Find(t => t.InquiryPostId == id).SingleAsync()).Responded);
    }

    private async Task ApproveAsync(string postId, string author, string source, string? replyId = null, bool resume = false)
    {
        var queue = Db.GetCollection<ForumModerationQueueRecord>(ForumMongoSetup.ModerationQueueCollectionName);
        var row = new ForumModerationQueueRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), AuthorSubId = author, TargetType = replyId is null ? "post" : "reply", Source = source,
            TargetId = replyId ?? postId, PostId = postId, BoardId = "general", CreatedAtUtc = DateTime.UtcNow,
        };
        if (resume)
            row.InProgress = new ForumReviewDecision
            {
                AuditId = ObjectId.GenerateNewId().ToString(), Approve = true, ActorSub = "admin",
                DecidedAtUtc = DateTime.UtcNow.AddDays(-2), RetryAfterUtc = DateTime.UtcNow.AddDays(-2).AddMinutes(2),
            };
        await queue.InsertOneAsync(row);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/mod/review-queue/{row.Id}/approve")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken("admin", "admin")) },
        };
        (await fx.Client.SendAsync(request)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Only_the_recipient_gets_the_inquiry_and_can_answer_it()
    {
        const string user = "skill-asker";
        await GrantAsync(user, "public_inquiry");
        var response = await fx.Client.SendAsync(Inquiry(user));
        response.EnsureSuccessStatusCode();
        var postId = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement
            .GetProperty("data").GetProperty("postId").GetString();
        var notice = await Inbox.Find(n => n.PostId == postId).SingleAsync();
        Assert.Equal("ask-recipient", notice.RecipientSubId);
        foreach (var sub in new[] { "other-reader", "ask-recipient" })
        {
            var auth = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(sub));
            var list = await fx.Client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/forum/notifications")
                { Headers = { Authorization = auth } });
            var json = await list.Content.ReadAsStringAsync();
            Assert.Equal(sub == "ask-recipient", json.Contains(notice.Id));
            Assert.DoesNotContain("ask-recipient", json);
            var reply = new HttpRequestMessage(HttpMethod.Post, $"/api/forum/posts/{postId}/replies")
            {
                Headers = { Authorization = auth }, Content = JsonContent.Create(new { body = "我也关注这个话题。" }),
            };
            (await fx.Client.SendAsync(reply)).EnsureSuccessStatusCode();
            var task = await Tasks.Find(t => t.InquiryPostId == postId).SingleAsync();
            Assert.Equal(sub == "ask-recipient", task.Responded);
        }
    }

    [Fact]
    public async Task Only_the_recipient_gets_the_deadline_and_a_public_reply_completes_it()
    {
        const string author = "question-owner";
        const string recipient = "question-recipient";
        await GrantAsync(author, "public_inquiry");
        using var created = await fx.Client.SendAsync(Inquiry(author, recipient));
        created.EnsureSuccessStatusCode();
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync())
            .RootElement.GetProperty("data").GetProperty("postId").GetString()!;
        var task = await Tasks.Find(t => t.InquiryPostId == id).SingleAsync();

        async Task Check(string? actor, bool answered = false)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/forum/posts/" + id);
            if (actor is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
                    JwtTestTokens.CreateAccessToken(actor, actor == "admin" ? "admin" : "member"));
            using var response = await fx.Client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(recipient, json);
            Assert.DoesNotContain(task.Id, json);
            var data = JsonDocument.Parse(json).RootElement.GetProperty("data");
            Assert.Equal(actor == recipient, data.TryGetProperty("myInquiry", out var mine));
            if (actor != recipient) return;
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal(task.RespondByUtc, mine.GetProperty("respondByUtc").GetDateTime());
            Assert.Equal(answered, mine.GetProperty("responded").GetBoolean());
            Assert.Equal(2, mine.EnumerateObject().Count());
        }

        foreach (var actor in new[] { null, author, "third-party", "admin", recipient })
            await Check(actor);
        using var reply = new HttpRequestMessage(HttpMethod.Post, $"/api/forum/posts/{id}/replies")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(recipient)) },
            Content = JsonContent.Create(new { body = "这是我对这件事的理解。" }),
        };
        (await fx.Client.SendAsync(reply)).EnsureSuccessStatusCode();
        await Check(recipient, true);
        await Check(author);
    }

    [Fact]
    public async Task A_reply_to_an_older_inquiry_without_the_marker_still_completes_its_task()
    {
        const string target = "legacy-inquiry-recipient";
        var post = new ForumPostRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), Title = "公开质询", Body = "请谈谈你的观察。",
            AuthorSubId = "legacy-asker", Board = "general", State = "published", CreatedAtUtc = DateTime.UtcNow,
        };
        await Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName).InsertOneAsync(post);
        await Tasks.InsertOneAsync(new ArenaInquiryTaskRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), TargetUserId = target, InquiryPostId = post.Id,
            CreatedAtUtc = post.CreatedAtUtc, RespondByUtc = post.CreatedAtUtc.AddHours(24),
        });
        using var reply = new HttpRequestMessage(HttpMethod.Post, $"/api/forum/posts/{post.Id}/replies")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(target)) },
            Content = JsonContent.Create(new { body = "我的观察是这样的。" }),
        };
        (await fx.Client.SendAsync(reply)).EnsureSuccessStatusCode();
        Assert.True((await Tasks.Find(t => t.InquiryPostId == post.Id).SingleAsync()).Responded);
    }

    [Fact]
    public async Task A_rejected_notice_cannot_fail_a_published_post_and_only_its_recipient_retries_delivery()
    {
        const string caller = "ask-once";
        const string target = "offline-inbox";
        var item = await GrantAsync(caller, "public_inquiry");
        await Inbox.InsertOneAsync(new InAppNotificationRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), Type = "ForumWarning", RecipientSubId = target,
            CreatedAtUtc = DateTime.UtcNow, ReadAtUtc = DateTime.UtcNow,
        });
        var index = await Inbox.Indexes.CreateOneAsync(new CreateIndexModel<InAppNotificationRecord>(
            Builders<InAppNotificationRecord>.IndexKeys.Ascending(n => n.RecipientSubId),
            new CreateIndexOptions<InAppNotificationRecord>
            {
                Name = "reject_inquiry_notice_once", Unique = true,
                PartialFilterExpression = Builders<InAppNotificationRecord>.Filter.Eq(n => n.RecipientSubId, target),
            }));
        string id;
        try
        {
            using var response = await fx.Client.SendAsync(Inquiry(caller, target));
            response.EnsureSuccessStatusCode();
            var data = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
            Assert.Equal("published", data.GetProperty("state").GetString());
            id = data.GetProperty("postId").GetString()!;
            Assert.False(await Inbox.Find(n => n.PostId == id).AnyAsync());
        }
        finally
        {
            await Inbox.Indexes.DropOneAsync(index);
        }

        async Task<int> GetUnreadAsync(string sub)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/forum/notifications/unread-count")
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(sub)) },
            };
            using var response = await fx.Client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement
                .GetProperty("data").GetProperty("count").GetInt32();
        }

        await GetUnreadAsync(caller);
        Assert.False(await Inbox.Find(n => n.PostId == id).AnyAsync());
        await Task.WhenAll(GetUnreadAsync(target), GetUnreadAsync(target));
        Assert.Equal(1, await GetUnreadAsync(target));
        Assert.Equal(target, (await Inbox.Find(n => n.PostId == id).SingleAsync()).RecipientSubId);
        var inventory = Db.GetCollection<BsonDocument>("user_skill_inventory");
        Assert.True((await inventory.Find(new BsonDocument("_id", item)).SingleAsync())["Consumed"].AsBoolean);
        Assert.Single(await Db.GetCollection<ForumPostRecord>("forum_posts").Find(p => p.AuthorSubId == caller).ToListAsync());
    }

    [Fact]
    public async Task A_pending_answer_only_finishes_the_inquiry_after_approval()
    {
        const string user = "skill-asker-pending-reply";
        await GrantAsync(user, "public_inquiry");
        var response = await fx.Client.SendAsync(Inquiry(user));
        response.EnsureSuccessStatusCode();
        var id = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement
            .GetProperty("data").GetProperty("postId").GetString()!;
        var gate = new FixedModerationGate
        {
            Decision = new ModerationDecision("pending_review", true, new ModerationVerdict("spam", 0.96, "review")),
        };
        using var factory = fx.CreateFactory(b => b.ConfigureTestServices(s => s.AddSingleton<IContentModerationGate>(gate)));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken("ask-recipient"));
        var submitted = await client.PostAsJsonAsync($"/api/forum/posts/{id}/replies", new { body = "我从另一个角度看这个问题。" });
        submitted.EnsureSuccessStatusCode();
        var reply = JsonDocument.Parse(await submitted.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
        Assert.Equal("pending_review", reply.GetProperty("state").GetString());
        Assert.False((await Tasks.Find(t => t.InquiryPostId == id).SingleAsync()).Responded);
        await ApproveAsync(id, "ask-recipient", ForumModerationSources.Llm, reply.GetProperty("id").GetString());
        Assert.True((await Tasks.Find(t => t.InquiryPostId == id).SingleAsync()).Responded);
    }

    [Theory]
    [InlineData("muted", 403, "FORUM_MUTED")]
    [InlineData("blocked", 400, "BLOCKED_CONTENT")]
    [InlineData("local", 400, "BLOCKED_CONTENT")]
    [InlineData("rate", 429, "RATE_LIMITED")]
    [InlineData("repeat", 429, "DUPLICATE_CONTENT_REJECTED")]
    public async Task Inquiry_cannot_bypass_forum_rules_or_spend_a_rejected_attempt(string mode, int status, string code)
    {
        var user = "skill-check-" + mode;
        var item = await GrantAsync(user, "public_inquiry");
        if (mode == "muted") fx.Sanctions.SetMuted(user);
        var blocked = new Mock<IForumBlockedWordFilter>();
        blocked.Setup(x => x.Evaluate(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(mode switch { "blocked" => BlockedWordEvaluation.Reject, "local" => BlockedWordEvaluation.Local, _ => BlockedWordEvaluation.Pass });
        var limits = new Mock<IForumPostRateLimitService>();
        limits.Setup(x => x.IsPostCreateRateLimitedAsync(user, It.IsAny<string>(), false, false)).ReturnsAsync(mode == "rate");
        var signals = new Mock<IForumBehaviorSignalService>();
        signals.Setup(x => x.IsDuplicateContentAsync(user, It.IsAny<string>(), It.IsAny<string>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(mode == "repeat");
        using var factory = fx.CreateFactory(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton(blocked.Object);
            s.AddSingleton(limits.Object);
            s.AddSingleton(signals.Object);
        }));
        using var client = factory.CreateClient();
        var response = await client.SendAsync(Inquiry(user));
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync());
        var inventory = Db.GetCollection<BsonDocument>("user_skill_inventory");
        Assert.False((await inventory.Find(new BsonDocument("_id", item)).SingleAsync())["Consumed"].AsBoolean);
        Assert.False(await Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName).Find(p => p.AuthorSubId == user).AnyAsync());
    }

    [Fact]
    public async Task Released_rewards_hide_legacy_targets_and_only_show_the_recipients_actual_amount()
    {
        const string user = "reward-reader";
        const string target = "private-reveal-actor";
        var events = Db.GetCollection<ArenaPointsEventRecord>(ArenaMongoSetup.PointsEventsCollectionName);
        foreach (var (post, amount) in new[] { ("standard", 50), ("legend", 275), ("hidden", 100), ("wrong-user", 75), ("missing", 0) })
        {
            var key = $"event-{post}-{target}";
            if (amount > 0)
                await events.InsertOneAsync(new ArenaPointsEventRecord
                {
                    UserId = post == "wrong-user" ? "another" : user, TargetUserId = target,
                    EventId = key, Type = "accusation_hit", Delta = amount, WeekId = "week-" + post,
                    OccurredAt = DateTime.UtcNow, NotifyEligible = true,
                });
            await Inbox.InsertOneAsync(new InAppNotificationRecord
            {
                Id = ObjectId.GenerateNewId().ToString(), RecipientSubId = user, ActorSubId = target,
                Type = "ArenaRevealHit", EventId = key, PostId = post, PostTitle = "自白", BatchId = "batch-" + post,
                CreatedAtUtc = DateTime.UtcNow, ReleasedAtUtc = post == "hidden" ? null : DateTime.UtcNow,
            });
        }

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/forum/notifications")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(user)) },
        };
        using var response = await fx.Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(target, json);
        Assert.DoesNotContain("eventId", json);
        var items = JsonDocument.Parse(json).RootElement.GetProperty("data").GetProperty("items")
            .EnumerateArray().ToDictionary(item => item.GetProperty("postId").GetString()!);
        Assert.Equal(4, items.Count);
        Assert.DoesNotContain("hidden", items.Keys);
        var hidden = await Inbox.Find(n => n.RecipientSubId == user && n.PostId == "hidden").SingleAsync();
        using var mark = new HttpRequestMessage(HttpMethod.Post, $"/api/forum/notifications/{hidden.Id}/read")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(user)) },
        };
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Client.SendAsync(mark)).StatusCode);
        Assert.Null((await Inbox.Find(n => n.Id == hidden.Id).SingleAsync()).ReadAtUtc);
        Assert.Equal(50, items["standard"].GetProperty("pointsAwarded").GetInt32());
        Assert.Equal(275, items["legend"].GetProperty("pointsAwarded").GetInt32());
        Assert.False(items["wrong-user"].TryGetProperty("pointsAwarded", out _));
        Assert.False(items["missing"].TryGetProperty("pointsAwarded", out _));
        Assert.All(items.Values, item =>
        {
            Assert.Equal("", item.GetProperty("actorId").GetString());
            Assert.Equal("系统", item.GetProperty("actorDisplayName").GetString());
        });
    }

    [Fact]
    public async Task Scan_accepts_a_private_request_body_and_never_caches_a_result()
    {
        const string user = "skill-scan";
        await GrantAsync(user, "behavior_scan");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/arena/skills/behavior-scan")
        {
            Content = JsonContent.Create(new { targetUserId = "user-author" }),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(user)) },
        };
        var response = await fx.Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("body", json);
        Assert.DoesNotContain("user-author", json);
    }
}
