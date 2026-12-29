using System.Net;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using static JIssWeb.Model.Api.Tests.DiscussionReminderFixture;

namespace JIssWeb.Model.Api.Tests;

[Collection("DiscussionReminders")]
public class DiscussionReminderRetentionTests(DiscussionReminderFixture fx)
{
    [Fact]
    public async Task Permanent_erasure_clears_source_and_ordinary_notifications_but_does_not_discard_a_request()
    {
        var author = NewId();
        var post = await fx.Post(author);
        var id = (await fx.Notice(author)).Id;
        await fx.Send(author, "/api/forum/reminders/" + id + "/request-review", new { reason = "context" });
        await fx.Notices.InsertOneAsync(new() { Id = NewId(), RecipientSubId = author, PostId = post, Type = "ReplyToPost" });
        var url = "/api/forum/posts/" + post;
        await fx.Send(author, url, method: HttpMethod.Delete);
        await fx.Send(author, url + "/permanent", method: HttpMethod.Delete);
        Assert.False(await fx.Posts.Find(p => p.Id == post).AnyAsync());
        Assert.False(await fx.Notices.Find(n => n.PostId == post).AnyAsync());
        var request = await fx.Notice(author);
        Assert.Equal("requested", request.Reminder!.Status);
        Assert.DoesNotContain(post, request.ToJson());
        await fx.Send(NewId(), "/api/mod/reminders/" + id + "/uphold", new { expectedStatus = "requested" },
            status: HttpStatusCode.Conflict, role: ForumRoleClaim.Admin);
        await fx.Send(NewId(), "/api/mod/reminders/" + id + "/withdraw", new { expectedStatus = "requested" },
            role: ForumRoleClaim.Moderator, boards: ["general"]);
        await AssertDetached(author, post);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Purging_the_post_or_the_reply_allows_interrupted_decisions_to_finish_without_a_source_link(bool parent)
    {
        var author = NewId();
        var post = await fx.Post(NewId(), "普通正文");
        var response = await fx.Send(author, "/api/forum/posts/" + post + "/replies", new { body = "语气测试" });
        var reply = response.GetProperty("id").GetString()!;
        var id = (await fx.Notice(author)).Id;
        await fx.Validate(ForumMongoSetup.NotificationsCollectionName, new("Type", new BsonDocument("$ne", "DiscussionReminderResult")));
        try
        {
            await fx.Send(NewId(), "/api/mod/reminders/" + id + "/withdraw", new { expectedStatus = "active" }, role: ForumRoleClaim.Admin);
            var past = DateTime.UtcNow.AddYears(-2);
            if (parent)
                await fx.Posts.UpdateOneAsync(p => p.Id == post,
                    Builders<ForumPostRecord>.Update.Set(p => p.State, "deleted").Set(p => p.DeletedAtUtc, past));
            else
                await fx.Replies.UpdateOneAsync(r => r.Id == reply,
                    Builders<ForumReplyRecord>.Update.Set(r => r.State, "deleted").Set(r => r.DeletedAtUtc, past));
            using var cleaner = ActivatorUtilities.CreateInstance<DraftCleanupBackgroundService>(fx.Factory.Services);
            await cleaner.PurgePassAsync(CancellationToken.None);
        }
        finally { await fx.Validate(ForumMongoSetup.NotificationsCollectionName, new()); }
        await fx.Factory.Services.GetRequiredService<DiscussionReminderDelivery>().RunOnceAsync();
        Assert.False(await fx.Replies.Find(r => r.Id == reply).AnyAsync());
        Assert.Equal(!parent, await fx.Posts.Find(p => p.Id == post).AnyAsync());
        await AssertDetached(author, post, reply);
        var audit = fx.Db.GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName);
        Assert.Equal(1, await audit.CountDocumentsAsync(a => a.TargetId == reply));
    }

    private async Task AssertDetached(string author, params string[] ids)
    {
        var saved = await fx.Notices.Find(n => n.RecipientSubId == author).ToListAsync();
        Assert.Equal(2, saved.Count);
        Assert.All(saved, notice =>
        {
            foreach (var id in ids) Assert.DoesNotContain(id, notice.ToJson());
            Assert.Equal("", notice.PostTitle);
            Assert.Equal("", notice.PostId);
        });
        var info = saved.Single(n => n.Type == "DiscussionReminder").Reminder!;
        Assert.Equal("withdrawn", info.Status);
        Assert.False(Assert.Single(info.Decisions).Pending);
        Assert.Null(info.ReplyId);
        var inbox = await fx.Send(author, "/api/forum/notifications?category=system");
        Assert.All(inbox.GetProperty("items").EnumerateArray(), row =>
        {
            Assert.Equal("unavailable", row.GetProperty("linkState").GetString());
            Assert.Equal("withdrawn", row.GetProperty("reminder").GetProperty("status").GetString());
        });
    }
}
