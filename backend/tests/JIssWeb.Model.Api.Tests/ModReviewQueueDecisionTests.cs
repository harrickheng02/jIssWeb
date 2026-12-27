using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Model.Api.Controllers;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;

namespace JIssWeb.Model.Api.Tests;

public sealed class ModReviewQueueDecisionTests(ContentModerationIntegrationFixture fx) : IClassFixture<ContentModerationIntegrationFixture>
{
    [Theory]
    [InlineData("pending", "pending_review", "approve")]
    [InlineData("pending", "pending_review", "reject")]
    [InlineData("flagged", "published", "approve")]
    [InlineData("flagged", "published", "reject")]
    // A later edit can hide a reply without replacing its unique queue entry.
    [InlineData("flagged", "pending_review", "approve")]
    [InlineData("flagged", "pending_review", "reject")]
    public async Task OnlyChangesInReplyVisibilityAffectTheParentCount(string status, string state, string action)
    {
        var row = await SeedAsync("reply", status, state);
        using var client = fx.Factory.CreateClient();
        var decision = await DecideAsync(client, row.Id, action, "reviewer");

        await AssertDecisionAsync(row, decision);
    }

    [Theory]
    [InlineData("post", "reject")]
    [InlineData("reply", "reject")]
    [InlineData("reply", "approve")]
    public async Task OverlappingDecisionsHaveOneWinnerAndOneAudit(string target, string secondAction)
    {
        var row = await SeedAsync(target, "pending", "pending_review");
        // Hold the first queue read until both requests have their snapshots. No sleep
        // or assumed winner. The observer never changes a Mongo command or result.
        using var bothRead = new CountdownEvent(2);
        var reads = 0;
        var timedOut = false;
        var queueName = fx.Queue().CollectionNamespace.FullName;
        var settings = fx.Db().Client.Settings.Clone();
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandSucceededEvent>(e =>
        {
            if (e.CommandName != "find") return;
            var cursor = e.Reply["cursor"].AsBsonDocument;
            if (cursor["ns"] != queueName || Interlocked.Increment(ref reads) > 2) return;
            bothRead.Signal();
            if (!bothRead.Wait(TimeSpan.FromSeconds(10))) timedOut = true;
        });
        await using var factory = fx.CreateFactory(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IMongoClient>();
            services.AddSingleton<IMongoClient>(_ => new MongoClient(settings));
        }));
        using var client = factory.CreateClient();

        var results = await Task.WhenAll(
            DecideAsync(client, row.Id, "approve", "first"),
            DecideAsync(client, row.Id, secondAction, "second"));

        Assert.False(timedOut, "The second request did not reach the queue read.");
        await AssertDecisionAsync(row, results);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    public async Task RetryFinishesInterruptedDecisionWithoutChangingActorOrDoubleCounting(bool approve, bool counted, bool auditWritten)
    {
        var row = await SeedAsync("reply", "pending", approve ? "pending_review" : "published");
        var decision = new ForumReviewDecision
        {
            ActorSub = "original", Approve = approve, AuditId = ObjectId.GenerateNewId().ToString(),
            DecidedAtUtc = DateTime.UnixEpoch.AddDays(50), RetryAfterUtc = DateTime.UnixEpoch.AddDays(51)
        };
        await fx.Queue().UpdateOneAsync(x => x.Id == row.Id,
            Builders<ForumModerationQueueRecord>.Update.Set(x => x.InProgress, decision));
        // Simulate a process stopping just after changing visibility, or just after auditing.
        var update = Builders<ForumReplyRecord>.Update.Set(x => x.State, approve ? "published" : "deleted")
            .AddToSet(x => x.PendingReviewCounts!, decision.AuditId);
        if (!approve) update = update.Set(x => x.DeletedAtUtc, decision.DecidedAtUtc)
            .Set(x => x.DeletedBySub, "system:ai-moderator");
        await fx.Replies().UpdateOneAsync(x => x.Id == row.TargetId, update);
        var audit = fx.Db().GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName);
        if (counted)
        {
            await fx.Posts().UpdateOneAsync(x => x.Id == row.PostId,
                Builders<ForumPostRecord>.Update.Set(x => x.CommentCount, approve ? 2 : 1)
                    .AddToSet(x => x.PendingReviewCounts!, decision.AuditId));
        }
        if (auditWritten)
        {
            await audit.InsertOneAsync(new ForumModerationAuditRecord
            {
                Id = decision.AuditId, TargetId = row.TargetId, TargetType = row.TargetType,
                Action = approve ? "content.approve" : "content.reject",
                OperatorSub = decision.ActorSub, OccurredAtUtc = decision.DecidedAtUtc,
            });
        }

        using var client = fx.Factory.CreateClient();
        var conflict = await DecideAsync(client, row.Id, approve ? "reject" : "approve", "other");
        Assert.Equal(HttpStatusCode.Conflict, conflict.Status);
        var retry = await DecideAsync(client, row.Id, approve ? "approve" : "reject", "other");
        Assert.Equal(HttpStatusCode.OK, retry.Status);
        var entry = await audit.Find(x => x.TargetId == row.TargetId).SingleAsync();
        Assert.Equal(decision.AuditId, entry.Id);
        Assert.Equal(decision.ActorSub, entry.OperatorSub);
        Assert.Equal(decision.DecidedAtUtc, entry.OccurredAtUtc);
        var saved = await fx.Queue().Find(x => x.Id == row.Id).SingleAsync();
        Assert.Null(saved.InProgress);
        Assert.Null((await fx.Posts().Find(x => x.Id == row.PostId).SingleAsync()).PendingReviewCounts);
        Assert.Null((await fx.Replies().Find(x => x.Id == row.TargetId).SingleAsync()).PendingReviewCounts);
        Assert.Equal(approve ? "approved" : "rejected", saved.Status);
        Assert.Equal(decision.ActorSub, saved.HandledBySub);
        Assert.Equal(decision.DecidedAtUtc, saved.HandledAtUtc);
        Assert.Equal(approve ? 2 : 1, (await fx.Posts().Find(x => x.Id == row.PostId).SingleAsync()).CommentCount);
    }

    [Theory]
    [InlineData("post", "deleted")]
    [InlineData("post", "draft")]
    [InlineData("post", "arena_pending")]
    [InlineData("reply", "deleted")]
    public async Task ApprovalDoesNotRestoreUnavailableContent(string target, string state)
    {
        var row = await SeedAsync(target, "pending", state);
        using var client = fx.Factory.CreateClient();
        var result = await DecideAsync(client, row.Id, "approve", "reviewer");
        Assert.Equal(HttpStatusCode.Conflict, result.Status);
        Assert.Equal("TARGET_UNAVAILABLE", result.Body.Code);
        var saved = await fx.Queue().Find(x => x.Id == row.Id).SingleAsync();
        Assert.Null(saved.InProgress);
        Assert.Equal("pending", saved.Status);
        if (target == "post") Assert.Equal(state, (await fx.Posts().Find(x => x.Id == row.TargetId).SingleAsync()).State);
        else Assert.Equal(state, (await fx.Replies().Find(x => x.Id == row.TargetId).SingleAsync()).State);
        Assert.False(await fx.Db().GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName)
            .Find(x => x.TargetId == row.TargetId).AnyAsync());
    }

    [Fact]
    public async Task MalformedQueueIdActsLikeAMissingRow()
    {
        using var client = fx.Factory.CreateClient();
        var result = await DecideAsync(client, "not-an-id", "reject", "reviewer");
        Assert.Equal(HttpStatusCode.NotFound, result.Status);
        Assert.Equal("NOT_FOUND", result.Body.Code);
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    public async Task RetryAndFreshDecisionOnAnotherReplyCannotDoubleCount(string action)
    {
        var retry = await SeedAsync("reply", "pending", "pending_review");
        var prior = new ForumReviewDecision
        {
            Approve = true, AuditId = ObjectId.GenerateNewId().ToString(), ActorSub = "original",
            DecidedAtUtc = DateTime.UnixEpoch.AddDays(50), RetryAfterUtc = DateTime.UnixEpoch.AddDays(51),
        };
        await fx.Queue().UpdateOneAsync(x => x.Id == retry.Id,
            Builders<ForumModerationQueueRecord>.Update.Set(x => x.InProgress, prior));
        // The first approval stopped between the visibility change and its counter write.
        await fx.Replies().UpdateOneAsync(x => x.Id == retry.TargetId,
            Builders<ForumReplyRecord>.Update.Set(x => x.State, "published")
                .AddToSet(x => x.PendingReviewCounts!, prior.AuditId));

        var fresh = new ForumModerationQueueRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), TargetType = "reply", PostId = retry.PostId,
            TargetId = ObjectId.GenerateNewId().ToString(), BoardId = "general", CreatedAtUtc = DateTime.UtcNow,
        };
        await fx.Queue().InsertOneAsync(fresh);
        await fx.Replies().InsertOneAsync(new ForumReplyRecord
        {
            Id = fresh.TargetId, PostId = fresh.PostId,
            State = action == "approve" ? "pending_review" : "published",
        });
        if (action == "reject")
            await fx.Posts().UpdateOneAsync(x => x.Id == retry.PostId,
                Builders<ForumPostRecord>.Update.Inc(x => x.CommentCount, 1));

        // Hold only the fresh caller after Mongo has changed its reply, before its counter update.
        var written = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var timedOut = false;
        var settings = fx.Db().Client.Settings.Clone();
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandSucceededEvent>(e =>
        {
            if (!string.Equals(e.CommandName, "findAndModify", StringComparison.OrdinalIgnoreCase)) return;
            if (!e.Reply.TryGetValue("value", out var value) || !value.IsBsonDocument ||
                value.AsBsonDocument["_id"].ToString() != fresh.TargetId) return;
            written.TrySetResult(true);
            if (!release.Wait(TimeSpan.FromSeconds(15))) timedOut = true;
        });
        await using var factory = fx.CreateFactory(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IMongoClient>();
            services.AddSingleton<IMongoClient>(_ => new MongoClient(settings));
        }));
        using var client = factory.CreateClient();
        using var retryClient = fx.Factory.CreateClient();
        var first = DecideAsync(client, fresh.Id, action, "new");
        try
        {
            await written.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.OK, (await DecideAsync(retryClient, retry.Id, "approve", "resumer")).Status);
        }
        finally { release.Set(); }
        Assert.Equal(HttpStatusCode.OK, (await first).Status);
        Assert.False(timedOut);
        var actual = (await fx.Posts().Find(x => x.Id == retry.PostId).SingleAsync()).CommentCount;
        var visible = await fx.Replies().CountDocumentsAsync(x => x.PostId == retry.PostId && x.State == "published");
        Assert.Equal(visible, actual);
    }

    [Fact]
    public async Task SecondSourceCannotRejectTheSameReplyUntilInterruptedApprovalIsCounted()
    {
        var first = await SeedAsync("reply", "pending", "pending_review");
        // No sibling may mask an out-of-order decrement clamped to zero.
        await fx.Replies().DeleteOneAsync(x => x.PostId == first.PostId && x.Id != first.TargetId);
        await fx.Posts().UpdateOneAsync(x => x.Id == first.PostId,
            Builders<ForumPostRecord>.Update.Set(x => x.CommentCount, 0));
        var second = new ForumModerationQueueRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), TargetType = "reply", TargetId = first.TargetId,
            PostId = first.PostId, BoardId = first.BoardId, AuthorSubId = first.AuthorSubId,
            Source = ForumModerationSources.Duplicate, Status = "flagged", CreatedAtUtc = DateTime.UtcNow,
        };
        await fx.Queue().InsertOneAsync(second);
        var approval = ExpiredApproval();
        await fx.Queue().UpdateOneAsync(x => x.Id == first.Id,
            Builders<ForumModerationQueueRecord>.Update.Set(x => x.InProgress, approval));
        await fx.Replies().UpdateOneAsync(x => x.Id == first.TargetId,
            Builders<ForumReplyRecord>.Update.Set(x => x.State, "published")
                .AddToSet(x => x.PendingReviewCounts!, approval.AuditId));

        using var client = fx.Factory.CreateClient();
        var blocked = await DecideAsync(client, second.Id, "reject", "second");
        Assert.Equal(HttpStatusCode.Conflict, blocked.Status);
        Assert.Equal("TARGET_BUSY", blocked.Body.Code);
        var waiting = await fx.Queue().Find(x => x.Id == second.Id).SingleAsync();
        Assert.Null(waiting.InProgress);
        Assert.Equal("flagged", waiting.Status);
        var unchanged = await fx.Replies().Find(x => x.Id == first.TargetId).SingleAsync();
        Assert.Equal("published", unchanged.State);
        Assert.Equal(approval.AuditId, Assert.Single(unchanged.PendingReviewCounts!));
        Assert.Equal(0, (await fx.Posts().Find(x => x.Id == first.PostId).SingleAsync()).CommentCount);

        Assert.Equal(HttpStatusCode.OK, (await DecideAsync(client, first.Id, "approve", "resumer")).Status);
        Assert.Equal(1, (await fx.Posts().Find(x => x.Id == first.PostId).SingleAsync()).CommentCount);
        Assert.Equal(HttpStatusCode.OK, (await DecideAsync(client, second.Id, "reject", "second")).Status);
        var post = await fx.Posts().Find(x => x.Id == first.PostId).SingleAsync();
        var reply = await fx.Replies().Find(x => x.Id == first.TargetId).SingleAsync();
        Assert.Equal("deleted", reply.State);
        Assert.Equal(0, post.CommentCount);
        Assert.Null(post.PendingReviewCounts);
        Assert.Null(reply.PendingReviewCounts);
        var audit = fx.Db().GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName);
        Assert.Equal(2L, await audit.CountDocumentsAsync(x => x.TargetId == first.TargetId));
    }

    [Theory]
    [InlineData("post", "pending_review")]
    [InlineData("reply", "pending_review")]
    [InlineData("reply", "published")]
    public async Task ExpiredApprovalWithoutReceiptCannotDecideALaterEdit(string target, string editedState)
    {
        var row = await SeedAsync(target, "flagged", "published");
        var approval = ExpiredApproval();
        await fx.Queue().UpdateOneAsync(x => x.Id == row.Id,
            Builders<ForumModerationQueueRecord>.Update.Set(x => x.InProgress, approval));
        // Editing after the original decision can trigger a new review without replacing the queue row.
        var edited = approval.DecidedAtUtc.AddMinutes(1);
        if (target == "post")
            await fx.Posts().UpdateOneAsync(x => x.Id == row.TargetId,
                Builders<ForumPostRecord>.Update.Set(x => x.State, editedState).Set(x => x.UpdatedAtUtc, edited));
        else
        {
            await fx.Replies().UpdateOneAsync(x => x.Id == row.TargetId,
                Builders<ForumReplyRecord>.Update.Set(x => x.State, editedState).Set(x => x.UpdatedAtUtc, edited));
            if (editedState == "pending_review")
                await fx.Posts().UpdateOneAsync(x => x.Id == row.PostId,
                    Builders<ForumPostRecord>.Update.Inc(x => x.CommentCount, -1));
        }

        using var client = fx.Factory.CreateClient();
        var retry = await DecideAsync(client, row.Id, "approve", "resumer");
        Assert.Equal(HttpStatusCode.Conflict, retry.Status);
        Assert.Equal("TARGET_UNAVAILABLE", retry.Body.Code);
        var saved = await fx.Queue().Find(x => x.Id == row.Id).SingleAsync();
        Assert.Null(saved.InProgress);
        Assert.Equal("flagged", saved.Status);
        var post = await fx.Posts().Find(x => x.Id == row.PostId).SingleAsync();
        if (target == "post") Assert.Equal(editedState, post.State);
        else
        {
            var reply = await fx.Replies().Find(x => x.Id == row.TargetId).SingleAsync();
            Assert.Equal(editedState, reply.State);
            Assert.Null(reply.PendingReviewCounts);
            Assert.Equal(editedState == "published" ? 2 : 1, post.CommentCount);
        }
        Assert.False(await fx.Db().GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName)
            .Find(x => x.TargetId == row.TargetId).AnyAsync());
    }

    private static ForumReviewDecision ExpiredApproval()
    {
        var decided = DateTime.UtcNow.Date.AddDays(-1);
        return new ForumReviewDecision
        {
            ActorSub = "original", Approve = true, AuditId = ObjectId.GenerateNewId().ToString(),
            DecidedAtUtc = decided, RetryAfterUtc = decided.AddMinutes(2),
        };
    }

    [Fact]
    public async Task ActiveDecisionAdvertisesOneChoiceAndRejectsEarlyRetry()
    {
        var row = await SeedAsync("post", "pending", "pending_review");
        var decision = new ForumReviewDecision
        {
            AuditId = ObjectId.GenerateNewId().ToString(), ActorSub = "first", Approve = false,
            DecidedAtUtc = DateTime.UtcNow, RetryAfterUtc = DateTime.UtcNow.Date.AddDays(1)
        };
        await fx.Queue().UpdateOneAsync(x => x.Id == row.Id,
            Builders<ForumModerationQueueRecord>.Update.Set(x => x.InProgress, decision));
        using var client = fx.Factory.CreateClient();
        var retry = await DecideAsync(client, row.Id, "reject", "second");
        Assert.Equal(HttpStatusCode.Conflict, retry.Status);
        Assert.Equal("ALREADY_HANDLED", retry.Body.Code);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/mod/review-queue?status=pending&pageSize=50");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            JwtTestTokens.CreateAccessToken("second", "moderator", new[] { "general" }));
        using var response = await client.SendAsync(request);
        var page = await response.Content.ReadFromJsonAsync<ApiResult<PagedReviewQueueDto>>();
        var item = Assert.Single(page!.Data!.Items, x => x.Id == row.Id);
        Assert.Equal("reject", item.PendingDecision);
        Assert.Equal(decision.RetryAfterUtc, item.RetryAfterUtc);
        Assert.Null(item.HandledAtUtc);
        Assert.Null(item.HandledBySub);

        await fx.Queue().UpdateOneAsync(x => x.Id == row.Id,
            Builders<ForumModerationQueueRecord>.Update.Set(x => x.InProgress!.RetryAfterUtc, DateTime.UnixEpoch));
        var resumed = await DecideAsync(client, row.Id, "reject", "second");
        Assert.Equal(HttpStatusCode.OK, resumed.Status);
        Assert.Equal("first", resumed.Body.Data!.HandledBySub);
        Assert.Null(resumed.Body.Data.PendingDecision);
        Assert.Null(resumed.Body.Data.RetryAfterUtc);
    }

    [Fact]
    public async Task RemovingReplyWithAnAlreadyEmptyCountDoesNotUnderflow()
    {
        var row = await SeedAsync("reply", "flagged", "published");
        await fx.Posts().UpdateOneAsync(x => x.Id == row.PostId, Builders<ForumPostRecord>.Update.Set(x => x.CommentCount, 0));
        using var client = fx.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await DecideAsync(client, row.Id, "reject", "reviewer")).Status);
        var post = await fx.Posts().Find(x => x.Id == row.PostId).SingleAsync();
        Assert.Equal(0, post.CommentCount);
        Assert.Null(post.PendingReviewCounts);
    }

    [Fact]
    public async Task ReplyOwnsTheCounterAndOtherUnfinishedReceiptsSurvive()
    {
        var row = await SeedAsync("reply", "pending", "pending_review");
        var other = await SeedAsync("post", "pending", "pending_review");
        var key = ObjectId.GenerateNewId().ToString();
        await fx.Queue().UpdateOneAsync(x => x.Id == row.Id,
            Builders<ForumModerationQueueRecord>.Update.Set(x => x.PostId, other.PostId));
        await fx.Posts().UpdateOneAsync(x => x.Id == row.PostId,
            Builders<ForumPostRecord>.Update.AddToSet(x => x.PendingReviewCounts!, key));
        using var client = fx.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await DecideAsync(client, row.Id, "approve", "reviewer")).Status);
        var post = await fx.Posts().Find(x => x.Id == row.PostId).SingleAsync();
        Assert.Equal(2, post.CommentCount);
        Assert.Equal(key, Assert.Single(post.PendingReviewCounts!));
        Assert.Equal(0, (await fx.Posts().Find(x => x.Id == other.PostId).SingleAsync()).CommentCount);
    }

    private sealed record Decision(string Action, string Actor, HttpStatusCode Status, ApiResult<ReviewQueueItemDto> Body);

    private static async Task<Decision> DecideAsync(HttpClient client, string id, string action, string actor)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/mod/review-queue/{id}/{action}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            JwtTestTokens.CreateAccessToken(actor, "moderator", new[] { "general" }));
        using var response = await client.SendAsync(req);
        var body = await response.Content.ReadFromJsonAsync<ApiResult<ReviewQueueItemDto>>();
        return new Decision(action, actor, response.StatusCode, body!);
    }

    private async Task<ForumModerationQueueRecord> SeedAsync(string target, string status, string state)
    {
        var postId = ObjectId.GenerateNewId().ToString();
        var isReply = target == "reply";
        var row = new ForumModerationQueueRecord
        {
            Id = ObjectId.GenerateNewId().ToString(),
            TargetType = target, TargetId = isReply ? ObjectId.GenerateNewId().ToString() : postId,
            PostId = postId, BoardId = "general", AuthorSubId = "author", Status = status,
            Verdict = "spam", Confidence = status == "pending" ? 0.95 : 0.6, Reason = "待复核",
            CreatedAtUtc = DateTime.UtcNow,
        };
        await fx.Posts().InsertOneAsync(new ForumPostRecord
        {
            Id = postId, Board = "综合", State = isReply ? "published" : state,
            CommentCount = isReply ? (state == "published" ? 2 : 1) : 0, CreatedAtUtc = DateTime.UtcNow,
        });
        if (isReply)
        {
            // An unrelated public reply exposes accidental decrements for hidden targets.
            await fx.Replies().InsertManyAsync(new[]
            {
                new ForumReplyRecord { Id = ObjectId.GenerateNewId().ToString(), PostId = postId, State = "published" },
                new ForumReplyRecord { Id = row.TargetId, PostId = postId, State = state, AuthorSubId = "author" },
            });
        }
        await fx.Queue().InsertOneAsync(row);
        return row;
    }

    private async Task AssertDecisionAsync(ForumModerationQueueRecord initial, params Decision[] results)
    {
        var post = await fx.Posts().Find(x => x.Id == initial.PostId).SingleAsync();
        var audit = await fx.Db().GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName)
            .Find(x => x.TargetId == initial.TargetId).ToListAsync();
        var outcomes = string.Join(", ", results.Select(x => $"{x.Action}={(int)x.Status}"));
        Assert.True(results.Count(x => x.Status == HttpStatusCode.OK) == 1,
            $"Expected a single decision. {outcomes}, audits={audit.Count}, comments={post.CommentCount}");
        var winner = results.Single(x => x.Status == HttpStatusCode.OK);
        if (results.Length == 2)
        {
            var loser = Assert.Single(results, x => x.Status == HttpStatusCode.Conflict);
            Assert.False(loser.Body.Success);
            Assert.Equal("ALREADY_HANDLED", loser.Body.Code);
        }

        var approved = winner.Action == "approve";
        var state = approved ? "published" : "deleted";
        var row = await fx.Queue().Find(x => x.Id == initial.Id).SingleAsync();
        Assert.True(winner.Body.Success);
        Assert.Equal(approved ? "approved" : "rejected", row.Status);
        Assert.Equal(row.Status, winner.Body.Data!.Status);
        Assert.Equal(state, winner.Body.Data.ContentState);
        Assert.Equal(winner.Actor, row.HandledBySub);
        Assert.NotNull(row.HandledAtUtc);
        var entry = Assert.Single(audit);
        Assert.Equal("content." + winner.Action, entry.Action);
        Assert.Equal(winner.Actor, entry.OperatorSub);
        Assert.Equal(initial.Status, entry.Metadata!["status"]);
        Assert.Equal(initial.Verdict, entry.Metadata["verdict"]);
        Assert.Equal(initial.Confidence, entry.Metadata["confidence"]);
        Assert.Equal(initial.Reason, entry.Metadata["reason"]);
        var deletedBy = approved ? null : "system:ai-moderator";
        if (initial.TargetType == "post")
        {
            Assert.Equal(state, post.State);
            Assert.Equal(deletedBy, post.DeletedBySub);
            return;
        }

        var reply = await fx.Replies().Find(x => x.Id == initial.TargetId).SingleAsync();
        Assert.Null(post.PendingReviewCounts);
        Assert.Null(reply.PendingReviewCounts);
        Assert.Equal(state, reply.State);
        Assert.Equal(deletedBy, reply.DeletedBySub);
        var published = await fx.Replies().CountDocumentsAsync(x => x.PostId == initial.PostId && x.State == "published");
        Assert.Equal(approved ? 2 : 1, published);
        Assert.Equal(published, post.CommentCount);
    }
}
