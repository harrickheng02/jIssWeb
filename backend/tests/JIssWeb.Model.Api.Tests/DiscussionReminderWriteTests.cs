using System.Net;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using static JIssWeb.Model.Api.Tests.DiscussionReminderFixture;

namespace JIssWeb.Model.Api.Tests;

[Collection("DiscussionReminders")]
public class DiscussionReminderWriteTests(DiscussionReminderFixture fx)
{
    private const string Root = "/api/forum/posts";
    private const string Drafts = Root + "/drafts";

    [Fact]
    public async Task A_published_post_and_a_reply_issue_private_notices_without_sanctions_or_changes_to_normal_notifications()
    {
        var op = NewId();
        var replyAuthor = NewId();
        var id = await fx.Post(op);
        var response = await fx.Send(replyAuthor, $"{Root}/{id}/replies", new { body = "语气有些过激" });
        var replyId = response.GetProperty("id").GetString()!;
        Assert.Equal("published", response.GetProperty("state").GetString());
        Assert.DoesNotContain("heated_language", response.GetRawText());
        Assert.Equal(1, (await fx.Posts.Find(p => p.Id == id).SingleAsync()).CommentCount);
        Assert.Equal(1, await fx.Notices.CountDocumentsAsync(n => n.RecipientSubId == op && n.Type == "ReplyToPost" && n.ReplyId == replyId));
        var postNotice = await fx.Notice(op);
        var notice = await fx.Notice(replyAuthor);
        Assert.Null(notice.ReplyId);
        Assert.Equal(id, notice.PostId);
        Assert.Equal(id, postNotice.PostId);
        Assert.NotEqual(notice.Id, postNotice.Id);
        var stored = notice.ToBsonDocument();
        Assert.Equal("heated_language", stored["Reminder"]["Kind"]);
        Assert.Equal(replyId, stored["Reminder"]["ReplyId"]);
        Assert.Equal("综合", stored["Reminder"]["Board"]);
        Assert.DoesNotContain("private-", stored.ToJson());
        Assert.DoesNotContain("语气有些过激", stored.ToJson());
        var thread = (await fx.Send("", Root + "/" + id)).GetRawText();
        Assert.DoesNotContain("personal_attack", thread);
        Assert.DoesNotContain("reminder", thread, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fx.Sanctions.Invocations, i => i.Method.Name == nameof(IUserSanctionClient.CreateSanctionAsync));
    }

    [Theory]
    [InlineData("post")]
    [InlineData("reply")]
    public async Task Only_a_real_edit_of_public_text_triggers_a_reminder(string kind)
    {
        var author = NewId();
        var id = await fx.Post(author, "普通正文");
        var path = Root + "/" + id;
        if (kind == "reply")
        {
            var reply = await fx.Send(author, path + "/replies", new { body = "普通正文" });
            path += "/replies/" + reply.GetProperty("id").GetString();
        }

        await fx.Send(author, path, new { body = "引起提醒的编辑" }, HttpMethod.Put);
        var notice = await fx.Notice(author);
        await fx.Send(author, path, new { body = "  引起提醒的编辑  " }, HttpMethod.Put);
        if (kind == "post") await fx.Send(author, path, new { tags = new[] { "分享" } }, HttpMethod.Put);
        Assert.Equal(notice.Id, (await fx.Notice(author)).Id);
        await fx.Send(author, path, new { body = "待审正文" }, HttpMethod.Put);
        await fx.Send(author, path, new { body = "待审中的新编辑" }, HttpMethod.Put);
        Assert.Equal(notice.Id, (await fx.Notice(author)).Id);
    }

    [Fact]
    public async Task Reposting_the_same_text_retains_local_spam_checks_without_forwarding_the_author_reminder()
    {
        var author = NewId();
        var first = await fx.Post(author);
        var second = await fx.Post(author);
        var queue = fx.Db.GetCollection<ForumModerationQueueRecord>(ForumMongoSetup.ModerationQueueCollectionName);
        Assert.False(await queue.Find(q => q.TargetId == first).AnyAsync());
        var duplicate = await queue.Find(q => q.TargetId == second).SingleAsync();
        Assert.Equal("duplicate", duplicate.Source);
        Assert.Equal("duplicate", duplicate.Verdict);
        Assert.Equal("flagged", duplicate.Status);
        Assert.Null(duplicate.Reason);
        Assert.Null(duplicate.LlmProfileId);
        Assert.DoesNotContain("personal_attack", duplicate.ToJson());
        Assert.Equal(2, await fx.Notices.CountDocumentsAsync(n => n.RecipientSubId == author && n.Type == "DiscussionReminder"));

        await fx.Validate(ForumMongoSetup.ModerationQueueCollectionName, new("Source", new BsonDocument("$ne", "duplicate")));
        try
        {
            var third = await fx.Post(author);
            Assert.True(await fx.Notices.Find(n => n.PostId == third && n.Type == "DiscussionReminder").AnyAsync());
            var draft = await fx.Send(author, Drafts, new { title = "主题", body = "提醒正文", boardId = "general" });
            var id = draft.GetProperty("id").GetString();
            await fx.Send(author, $"{Drafts}/{id}/publish", method: HttpMethod.Post);
            Assert.True(await fx.Notices.Find(n => n.PostId == id && n.Type == "DiscussionReminder").AnyAsync());
        }
        finally { await fx.Validate(ForumMongoSetup.ModerationQueueCollectionName, new()); }
    }

    [Fact]
    public async Task Only_successful_draft_publication_delivers_a_reminder()
    {
        var author = NewId();
        var draft = await fx.Send(author, Drafts, new { title = "草稿", body = "草稿内容", boardId = "general" });
        Assert.False(await fx.Notices.Find(x => x.RecipientSubId == author).AnyAsync());
        var path = $"{Drafts}/{draft.GetProperty("id").GetString()}/publish";
        var result = await fx.Send(author, path, method: HttpMethod.Post);
        Assert.Equal("published", result.GetProperty("state").GetString());
        await fx.Send(author, path, method: HttpMethod.Post, status: HttpStatusCode.NotFound);
        Assert.Equal(draft.GetProperty("id").GetString(), (await fx.Notice(author)).PostId);
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("draft", "spam")]
    [InlineData("post")]
    [InlineData("reply")]
    public async Task An_edit_that_wins_during_classification_cannot_be_overwritten_or_warned(string kind, string verdict = "personal_attack")
    {
        var author = NewId();
        var seed = await fx.Send(author, kind == "draft" ? Drafts : Root,
            new { title = "测试", body = "普通正文", boardId = "general" });
        var post = seed.GetProperty("id").GetString()!;
        var url = (kind == "draft" ? Drafts : Root) + "/" + post;
        var subject = post;
        if (kind == "reply")
        {
            var reply = await fx.Send(author, url + "/replies", new { body = "普通正文" });
            subject = reply.GetProperty("id").GetString()!;
            url += "/replies/" + subject;
        }
        var old = "待分类-" + NewId();
        if (kind == "draft") await fx.Send(author, url, new { body = old }, HttpMethod.Put);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fx.Classifier.Setup(m => m.ClassifyAsync(It.IsAny<string?>(), old, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                started.TrySetResult();
                await resume.Task.WaitAsync(TimeSpan.FromSeconds(10));
                return new ModerationVerdict(verdict, 1, null);
            });
        var delayed = kind == "draft"
            ? fx.Send(author, url + "/publish", method: HttpMethod.Post, status: HttpStatusCode.Conflict)
            : fx.Send(author, url, new { body = old }, HttpMethod.Put, HttpStatusCode.Conflict);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(6));
            await fx.Send(author, url, new { body = "普通正文" }, HttpMethod.Put);
        }
        finally { resume.TrySetResult(); }
        Assert.Equal("CONTENT_CHANGED", (await delayed).GetProperty("code").GetString());
        Assert.False(await fx.Notices.Find(n => n.RecipientSubId == author).AnyAsync());
        Assert.False(await fx.Db.GetCollection<ForumModerationQueueRecord>(ForumMongoSetup.ModerationQueueCollectionName)
            .Find(q => q.TargetId == subject).AnyAsync());
        if (kind == "reply")
            Assert.Equal("普通正文", (await fx.Replies.Find(r => r.Id == subject).SingleAsync()).Body);
        else
        {
            var saved = await fx.Posts.Find(p => p.Id == post).SingleAsync();
            Assert.Equal("普通正文", saved.Body);
            Assert.Equal(kind == "draft" ? "draft" : "published", saved.State);
        }
    }

    [Fact]
    public async Task Draft_publication_fails_open_if_the_existing_severe_queue_is_unavailable()
    {
        var author = NewId();
        var draft = await fx.Send(author, Drafts, new { title = "草稿", body = "待审正文", boardId = "general" });
        var id = draft.GetProperty("id").GetString();
        await fx.Validate(ForumMongoSetup.ModerationQueueCollectionName, new("TargetId", new BsonDocument("$ne", id)));
        try
        {
            var result = await fx.Send(author, $"{Drafts}/{id}/publish", method: HttpMethod.Post);
            Assert.Equal("published", result.GetProperty("state").GetString());
            var post = await fx.Posts.Find(p => p.Id == id).SingleAsync();
            Assert.Equal("published", post.State);
            Assert.Null(post.ModerationFlag);
            Assert.Null(post.Reminder);
        }
        finally { await fx.Validate(ForumMongoSetup.ModerationQueueCollectionName, new()); }
    }

    [Fact]
    public async Task Public_inquiry_reminder_goes_to_the_writer_and_not_the_person_being_asked()
    {
        var user = NewId();
        var target = NewId();
        await fx.Db.GetCollection<SkillInventoryRecord>("user_skill_inventory")
            .InsertOneAsync(new SkillInventoryRecord { UserId = user, SkillId = "public_inquiry" });
        using var scope = fx.Factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ArenaSkillEffectsService>();
        var post = (await service.PublicInquiryAsync(user, target, "质询问题"))!;
        var notice = await fx.Notice(user);
        Assert.Equal(post.PostId, notice.PostId);
        Assert.DoesNotContain(target, notice.ToJson());
        Assert.False(await fx.Notices.Find(n => n.RecipientSubId == target && n.Type == "DiscussionReminder").AnyAsync());
    }
}
