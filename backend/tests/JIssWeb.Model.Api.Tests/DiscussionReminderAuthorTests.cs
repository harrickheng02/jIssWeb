using System.Net;
using System.Text.Json;
using JIssWeb.Model.Api.Models;
using MongoDB.Driver;
using static JIssWeb.Model.Api.Tests.DiscussionReminderFixture;

namespace JIssWeb.Model.Api.Tests;

[Collection("DiscussionReminders")]
public class DiscussionReminderAuthorTests(DiscussionReminderFixture fx)
{
    private const string Inbox = "/api/forum/notifications";
    private const string Actions = "/api/forum/reminders/";
    private async Task<JsonElement> First(string sub) =>
        (await fx.Send(sub, Inbox + "?category=system")).GetProperty("items")[0];

    [Fact]
    public async Task Only_the_writer_sees_the_system_notice_and_current_reply_link_without_model_or_account_data()
    {
        var op = NewId();
        var author = NewId();
        var post = await fx.Post(op, "普通正文");
        var reply = await fx.Send(author, $"/api/forum/posts/{post}/replies", new { body = "语气很急" });
        var system = await fx.Send(author, Inbox + "?category=system&unreadOnly=true");
        var row = Assert.Single(system.GetProperty("items").EnumerateArray());
        Assert.Equal("DiscussionReminder", row.GetProperty("type").GetString());
        Assert.Equal("系统", row.GetProperty("actorDisplayName").GetString());
        Assert.Equal("", row.GetProperty("actorId").GetString());
        Assert.Equal("主题", row.GetProperty("postTitle").GetString());
        Assert.Equal(post, row.GetProperty("postId").GetString());
        Assert.Equal(reply.GetProperty("id").GetString(), row.GetProperty("replyId").GetString());
        var info = row.GetProperty("reminder");
        Assert.Equal("heated_language", info.GetProperty("kind").GetString());
        Assert.Equal("active", info.GetProperty("status").GetString());
        Assert.Equal("current", info.GetProperty("contentState").GetString());
        Assert.Equal(1, system.GetProperty("unreadCounts").GetProperty("system").GetInt32());
        foreach (var secret in new[] { op, author, "private-", "语气很急", "confidence", "profile", "actorSub" })
            Assert.DoesNotContain(secret, row.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, (await fx.Send(op, Inbox + "?category=system")).GetProperty("totalCount").GetInt32());
        Assert.Equal(0, (await fx.Send(author, Inbox + "?category=replies")).GetProperty("totalCount").GetInt32());

        var id = row.GetProperty("id").GetString();
        await fx.Send(author, Inbox + "/" + id + "/read", method: HttpMethod.Post);
        var readAt = (await fx.Notice(author)).ReadAtUtc;
        Assert.NotNull(readAt);
        var viewed = (await First(author)).GetProperty("reminder");
        Assert.False(viewed.TryGetProperty("feedback", out var feedback) && feedback.ValueKind == JsonValueKind.String);
        var url = Actions + id;
        var accepted = await fx.Send(author, url + "/feedback", new { value = "unhelpful" });
        Assert.Equal("unhelpful", accepted.GetProperty("feedback").GetString());
        var requested = await fx.Send(author, url + "/request-review", new { reason = "quotation" });
        Assert.Equal("requested", requested.GetProperty("status").GetString());
        var original = await fx.Notice(author);
        await fx.Send(author, url + "/feedback", new { value = "unhelpful" });
        await fx.Send(author, url + "/request-review", new { reason = "quotation" });
        var inbox = (await First(author)).GetProperty("reminder");
        Assert.Equal("quotation", inbox.GetProperty("reviewReason").GetString());
        Assert.Equal("unhelpful", inbox.GetProperty("feedback").GetString());
        Assert.True(inbox.GetProperty("requestedAtUtc").GetDateTime() >= inbox.GetProperty("feedbackAtUtc").GetDateTime());
        Assert.Equal(readAt, (await fx.Notice(author)).ReadAtUtc);
        Assert.Equal(original.Reminder!.RequestedAtUtc, (await fx.Notice(author)).Reminder!.RequestedAtUtc);
        Assert.Equal(original.Reminder.FeedbackAtUtc, (await fx.Notice(author)).Reminder!.FeedbackAtUtc);
    }

    [Fact]
    public async Task Non_owners_non_reminders_and_unreleased_notices_are_concealed_and_invalid_values_are_rejected()
    {
        var author = NewId();
        await fx.Post(author);
        var notice = await fx.Notice(author);
        var url = Actions + notice.Id;
        var stranger = NewId();
        var input = new { value = "helpful" };
        await fx.Send("", url + "/feedback", input, status: HttpStatusCode.Unauthorized);
        await fx.Send(stranger, url + "/feedback", input, status: HttpStatusCode.NotFound);
        await fx.Send(stranger, url + "/request-review", new { reason = "context" }, status: HttpStatusCode.NotFound);
        foreach (var value in new string?[] { null, "", "Helpful", "helpful ", "model-verdict" })
        {
            await fx.Send(author, url + "/feedback", new { value }, status: HttpStatusCode.BadRequest);
            await fx.Send(author, url + "/request-review", new { reason = value }, status: HttpStatusCode.BadRequest);
        }
        var clean = await fx.Notice(author);
        Assert.Null(clean.ReadAtUtc);
        Assert.Null(clean.Reminder!.Feedback);
        Assert.Equal("active", clean.Reminder.Status);
        await fx.Notices.UpdateOneAsync(n => n.Id == notice.Id, Builders<InAppNotificationRecord>.Update.Set(n => n.BatchId, "unreleased"));
        await fx.Send(author, url + "/feedback", input, status: HttpStatusCode.NotFound);
        await fx.Notices.UpdateOneAsync(n => n.Id == notice.Id, Builders<InAppNotificationRecord>.Update
            .Unset(n => n.BatchId).Set(n => n.Type, InAppNotificationTypes.ForumWarning));
        await fx.Send(author, url + "/request-review", new { reason = "context" }, status: HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("feedback", "helpful", "unhelpful")]
    [InlineData("request-review", "context", "disagree")]
    public async Task Concurrent_different_reactions_are_not_overwritten_and_only_the_related_notice_is_read(
        string action, string first, string second)
    {
        var author = NewId();
        await fx.Post(author);
        var id = (await fx.Notice(author)).Id;
        var url = Actions + id + "/" + action;
        await fx.Notices.InsertOneAsync(new() { Id = NewId(), RecipientSubId = author, Type = "ForumWarning" });
        var responses = await Task.WhenAll(new[] { first, second }.Select(value =>
            fx.Status(author, url, action == "feedback" ? (object)new { value } : new { reason = value })));
        Assert.Contains(HttpStatusCode.OK, responses);
        Assert.Contains(HttpStatusCode.Conflict, responses);
        var record = await fx.Notice(author);
        Assert.NotNull(record.ReadAtUtc);
        var counts = await fx.Send(author, Inbox + "/unread-count");
        Assert.Equal(1, counts.GetProperty("count").GetInt32());
        var winner = responses[0] == HttpStatusCode.OK ? first : second;
        Assert.Equal(winner, action == "feedback" ? record.Reminder!.Feedback : record.Reminder!.ReviewReason);
        if (action == "request-review")
            await fx.Send(author, Actions + id + "/feedback", new { value = "helpful" }, status: HttpStatusCode.Conflict);
    }

    [Theory]
    [InlineData("edited")]
    [InlineData("pending_review")]
    [InlineData("deleted")]
    [InlineData("arena_pending")]
    public async Task Edited_or_hidden_text_is_not_displayed_as_evidence_and_the_author_can_still_appeal(string state)
    {
        var author = NewId();
        var post = await fx.Post(author);
        var id = (await fx.Notice(author)).Id;
        if (state == "edited")
            await fx.Send(author, "/api/forum/posts/" + post, new { title = "新标题", body = "普通正文" }, HttpMethod.Put);
        else
            await fx.Posts.UpdateOneAsync(p => p.Id == post, Builders<ForumPostRecord>.Update.Set(p => p.State, state));
        var item = await First(author);
        Assert.Equal(state == "edited" ? "changed" : "unavailable", item.GetProperty("reminder").GetProperty("contentState").GetString());
        Assert.Equal("unavailable", item.GetProperty("linkState").GetString());
        Assert.Equal("", item.GetProperty("postTitle").GetString());
        Assert.DoesNotContain("新标题", item.GetRawText());
        await fx.Send(author, Actions + id + "/request-review", new { reason = "disagree" });
        Assert.Equal("requested", (await First(author)).GetProperty("reminder").GetProperty("status").GetString());
    }
}
