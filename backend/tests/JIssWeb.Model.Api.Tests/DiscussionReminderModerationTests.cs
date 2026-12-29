using System.Net;
using System.Text.Json;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Options;
using JIssWeb.Model.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using static JIssWeb.Model.Api.Tests.DiscussionReminderFixture;

namespace JIssWeb.Model.Api.Tests;

[Collection("DiscussionReminders")]
public class DiscussionReminderModerationTests(DiscussionReminderFixture fx)
{
    private const string Queue = "/api/mod/reminders";
    private const string Mine = "/api/forum/reminders/";
    private const string Inbox = "/api/forum/notifications?category=system";
    private const string Mod = ForumRoleClaim.Moderator;
    private const string Admin = ForumRoleClaim.Admin;
    private IMongoCollection<ForumModerationAuditRecord> Audit =>
        fx.Db.GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName);
    private DiscussionReminderDelivery Recovery => fx.Factory.Services.GetRequiredService<DiscussionReminderDelivery>();

    private async Task<InAppNotificationRecord> Issue(string board = "general", bool request = false)
    {
        var author = NewId();
        await fx.Post(author, "提醒正文", board);
        var notice = await fx.Notice(author);
        if (request)
            await fx.Send(author, Mine + notice.Id + "/request-review", new { reason = "context" });
        return notice;
    }

    private Task<JsonElement> Decide(string id, string action, string expectedStatus, string? actor = null,
        HttpStatusCode status = HttpStatusCode.OK, string[]? boards = null) =>
        fx.Send(actor ?? NewId(), $"{Queue}/{id}/{action}", new { expectedStatus }, status: status,
            role: boards is null ? Admin : Mod, boards: boards);

    private async Task<JsonElement> GetRow(string id, string status = "all")
    {
        var result = await fx.Send(NewId(), Queue + "?pageSize=50&status=" + status, role: Admin);
        return result.GetProperty("items").EnumerateArray().Single(n => n.GetProperty("id").GetString() == id);
    }

    [Fact]
    public async Task Scope_applies_before_count_and_page_and_rejects_ambiguous_titles_and_guessed_ids()
    {
        var actor = NewId();
        var first = await Issue("other", true);
        var second = await Issue("other", true);
        var outside = await Issue("general", true);
        var ambiguous = await Issue("alias1", true);
        await fx.Send("", Queue, status: HttpStatusCode.Unauthorized);
        await fx.Send(actor, Queue, status: HttpStatusCode.Forbidden);
        await fx.Send(actor, Queue + "/" + first.Id + "/withdraw", new { expectedStatus = "requested" }, status: HttpStatusCode.Forbidden);
        foreach (var query in new[] { "status=other", "status=", "status=active&status=requested", "page=0", "pageSize=51", "page=2147483647" })
            await fx.Send(actor, Queue + "?" + query, status: HttpStatusCode.BadRequest, role: Admin);

        var page = await fx.Send(actor, Queue + "?pageSize=1", role: Mod, boards: ["other", "alias1"]);
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        var row = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(second.Id, row.GetProperty("id").GetString());
        Assert.Equal("其他", row.GetProperty("board").GetString());
        Assert.Equal("requested", row.GetProperty("status").GetString());
        Assert.Equal("context", row.GetProperty("reviewReason").GetString());
        Assert.Equal("personal_attack", row.GetProperty("kind").GetString());
        Assert.Equal("提醒正文", row.GetProperty("body").GetString());
        Assert.Equal(0.94, row.GetProperty("confidence").GetDouble());
        Assert.DoesNotContain(second.RecipientSubId, row.GetRawText());
        Assert.DoesNotContain("private-", page.GetRawText());
        var next = await fx.Send(actor, Queue + "?status=all&page=2&pageSize=1", role: Mod, boards: ["other"]);
        Assert.Equal(first.Id, next.GetProperty("items")[0].GetProperty("id").GetString());
        await Decide(outside.Id, "withdraw", "requested", actor, HttpStatusCode.NotFound, ["other"]);
        await Decide(ambiguous.Id, "uphold", "requested", actor, HttpStatusCode.NotFound, ["alias1"]);
        await Decide(ambiguous.Id, "withdraw", "requested", actor, boards: ["alias1", "alias2"]);
        await Decide(second.Id, "withdraw", "requested", actor, boards: ["other"]);
        var left = await fx.Send(actor, Queue, role: Mod, boards: ["other"]);
        Assert.Equal(1, left.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task One_click_withdrawal_closes_feedback_and_cannot_be_used_on_another_notification_type()
    {
        var original = await Issue();
        var author = original.RecipientSubId;
        var id = original.Id;
        await fx.Send(NewId(), Queue + "/" + id + "/withdraw", new { }, status: HttpStatusCode.BadRequest, role: Admin);
        await Decide(id, "uphold", "active", status: HttpStatusCode.BadRequest);
        await Decide(id, "withdraw", "requested", status: HttpStatusCode.Conflict);
        var ok = await Decide(id, "withdraw", "active");
        Assert.Equal("withdrawn", ok.GetProperty("status").GetString());
        await Decide(id, "withdraw", "active", status: HttpStatusCode.Conflict);
        await fx.Send(author, Mine + id + "/feedback", new { value = "helpful" }, status: HttpStatusCode.Conflict);
        await fx.Send(author, Mine + id + "/request-review", new { reason = "disagree" }, status: HttpStatusCode.Conflict);
        var outcome = await fx.Notices.Find(n => n.RecipientSubId == author && n.Type == "DiscussionReminderResult").SingleAsync();
        await Decide(outcome.Id, "withdraw", "active", status: HttpStatusCode.NotFound);
        await fx.Send(author, Mine + outcome.Id + "/feedback", new { value = "helpful" }, status: HttpStatusCode.NotFound);
        Assert.Equal("published", (await fx.Posts.Find(p => p.Id == original.PostId).SingleAsync()).State);
        Assert.DoesNotContain(fx.Sanctions.Invocations, i => i.Method.Name == nameof(IUserSanctionClient.CreateSanctionAsync));
    }

    [Fact]
    public async Task Reply_review_keeps_private_feedback_and_audits_two_decisions_while_result_notices_follow_the_latest_status()
    {
        var op = NewId();
        var author = NewId();
        var postId = await fx.Post(op, "普通正文");
        var reply = await fx.Send(author, $"/api/forum/posts/{postId}/replies", new { body = "语气有些过激" });
        var replyId = reply.GetProperty("id").GetString();
        var id = (await fx.Notice(author)).Id;
        await fx.Send(author, Mine + id + "/feedback", new { value = "unhelpful" });
        await fx.Send(author, Mine + id + "/request-review", new { reason = "quotation" });
        var readAt = (await fx.Notice(author)).ReadAtUtc;
        Assert.Empty(await Audit.Find(a => a.TargetId == replyId).ToListAsync());
        var row = await GetRow(id, "requested");
        Assert.Equal("reply", row.GetProperty("targetType").GetString());
        Assert.Equal(replyId, row.GetProperty("replyId").GetString());
        Assert.Equal("语气有些过激", row.GetProperty("body").GetString());
        Assert.Equal("unhelpful", row.GetProperty("feedback").GetString());
        var first = NewId();
        var second = NewId();
        await Decide(id, "uphold", "requested", first, boards: ["general"]);
        Assert.Equal("upheld", (await GetRow(id, "upheld")).GetProperty("status").GetString());
        await Decide(id, "withdraw", "upheld", second);
        Assert.Equal(readAt, (await fx.Notice(author)).ReadAtUtc);
        var all = await fx.Send(author, Inbox);
        Assert.Equal(2, all.GetProperty("unreadCounts").GetProperty("system").GetInt32());
        Assert.Equal(3, all.GetProperty("totalCount").GetInt32());
        foreach (var secret in new[] { first, second, author, "confidence", "private-", "operatorSub", "auditId", "actorSub" })
            Assert.DoesNotContain(secret, all.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var items = all.GetProperty("items").EnumerateArray().ToArray();
        Assert.All(items, n =>
        {
            Assert.Equal("withdrawn", n.GetProperty("reminder").GetProperty("status").GetString());
            Assert.Equal(replyId, n.GetProperty("replyId").GetString());
        });
        var outcomes = items.Where(n => n.GetProperty("type").GetString() == "DiscussionReminderResult")
            .Select(n => n.GetProperty("reminder").GetProperty("outcome").GetString()).OrderBy(s => s).ToArray();
        Assert.Equal(new[] { "upheld", "withdrawn" }, outcomes);
        Assert.Equal(0, (await fx.Send(op, Inbox)).GetProperty("totalCount").GetInt32());

        for (var page = 1; page <= 3; page++)
        {
            var single = (await fx.Send(author, Inbox + "&pageSize=1&page=" + page)).GetProperty("items")[0];
            Assert.Equal("withdrawn", single.GetProperty("reminder").GetProperty("status").GetString());
            Assert.Equal(replyId, single.GetProperty("replyId").GetString());
        }

        var audit = await Audit.Find(a => a.TargetId == replyId).ToListAsync();
        Assert.Equal(2, audit.Count);
        Assert.Equal(first, audit.Single(a => a.Action == "reminder.uphold").OperatorSub);
        Assert.Equal(second, audit.Single(a => a.Action == "reminder.withdraw").OperatorSub);
        foreach (var entry in audit)
        {
            Assert.Equal("reply", entry.TargetType);
            Assert.Equal(postId, entry.Metadata!["postId"]);
            Assert.Equal("general", entry.Metadata["boardId"]);
            foreach (var secret in new[] { author, "quotation", "unhelpful", "private-", "语气有些过激" })
                Assert.DoesNotContain(secret, entry.ToJson());
        }
        const string feed = "/api/mod/audit/feed?action=reminder.uphold,reminder.withdraw&pageSize=50";
        var permitted = await fx.Send(first, feed, role: Mod, boards: ["general"]);
        var labels = permitted.GetProperty("items").EnumerateArray().Where(x => x.GetProperty("targetId").GetString() == replyId)
            .Select(x => x.GetProperty("actionLabel").GetString()).ToList();
        Assert.Contains("维持交流提醒", labels);
        Assert.Contains("撤销交流提醒", labels);
        var forbidden = await fx.Send(first, feed, role: Mod, boards: ["other"]);
        Assert.DoesNotContain(replyId!, forbidden.GetRawText());
    }

    [Fact]
    public async Task Turning_off_new_classifications_keeps_the_existing_inbox_and_operator_withdrawal_available()
    {
        var original = await Issue();
        var settings = fx.Factory.Services.GetRequiredService<IOptions<ForumContentModerationOptions>>().Value;
        var enabled = settings.RemindersEnabled;
        try
        {
            settings.RemindersEnabled = false;
            var author = original.RecipientSubId;
            var newer = await fx.Post(author, "第二次发布");
            Assert.False(await fx.Notices.Find(n => n.PostId == newer).AnyAsync());
            await fx.Send(author, Mine + original.Id + "/feedback", new { value = "helpful" });
            await fx.Send(author, Mine + original.Id + "/request-review", new { reason = "disagree" });
            await Decide(original.Id, "withdraw", "requested");
            var inbox = await fx.Send(author, Inbox);
            Assert.Equal(2, inbox.GetProperty("totalCount").GetInt32());
            Assert.All(inbox.GetProperty("items").EnumerateArray(), row =>
                Assert.Equal("withdrawn", row.GetProperty("reminder").GetProperty("status").GetString()));
        }
        finally { settings.RemindersEnabled = enabled; }
    }

    [Fact]
    public async Task Opposite_decisions_on_the_same_review_cannot_both_succeed()
    {
        var original = await Issue(request: true);
        var request = new { expectedStatus = "requested" };
        var url = Queue + "/" + original.Id + "/";
        var responses = await Task.WhenAll(fx.Status(NewId(), url + "uphold", request, Admin),
            fx.Status(NewId(), url + "withdraw", request, Admin));
        Assert.Contains(HttpStatusCode.OK, responses);
        Assert.Contains(HttpStatusCode.Conflict, responses);
        var result = await GetRow(original.Id);
        Assert.Equal(responses[0] == HttpStatusCode.OK ? "upheld" : "withdrawn", result.GetProperty("status").GetString());
        Assert.Equal(1, await Audit.CountDocumentsAsync(a => a.TargetId == original.PostId));
        Assert.Equal(1, await fx.Notices.CountDocumentsAsync(n => n.ReminderResult!.ReminderId == original.Id && n.Type == "DiscussionReminderResult"));
    }

    [Theory]
    [InlineData("edited")]
    [InlineData("deleted")]
    [InlineData("pending_review")]
    [InlineData("arena_pending")]
    public async Task An_unavailable_original_cannot_be_upheld_and_private_previews_are_absent_from_the_queue(string state)
    {
        var notice = await Issue(request: true);
        if (state == "edited")
            await fx.Send(notice.RecipientSubId, "/api/forum/posts/" + notice.PostId,
                new { body = "普通正文", title = "新版标题" }, HttpMethod.Put);
        else
            await fx.Posts.UpdateOneAsync(p => p.Id == notice.PostId, Builders<ForumPostRecord>.Update.Set(p => p.State, state));
        if (state == "arena_pending")
        {
            var list = await fx.Send(NewId(), Queue + "?status=all&pageSize=50", role: Admin);
            Assert.DoesNotContain(notice.Id, list.GetRawText());
            await Decide(notice.Id, "uphold", "requested", status: HttpStatusCode.NotFound);
            await Decide(notice.Id, "withdraw", "requested", status: HttpStatusCode.NotFound);
            return;
        }
        var row = await GetRow(notice.Id);
        Assert.Equal(state == "edited" ? "changed" : "unavailable", row.GetProperty("contentState").GetString());
        foreach (var secret in new[] { "新版标题", "普通正文", "提醒正文", notice.PostId })
            Assert.DoesNotContain(secret, row.GetRawText());
        await Decide(notice.Id, "uphold", "requested", status: HttpStatusCode.Conflict);
        await Decide(notice.Id, "withdraw", "requested");
    }

    [Theory]
    [InlineData("audit")]
    [InlineData("notifications")]
    public async Task Interrupted_results_recover_with_the_same_operator_and_timestamp_without_duplicate_or_stale_notices(string failure)
    {
        var original = await Issue(request: true);
        var actor = NewId();
        var collection = failure == "audit" ? ForumMongoSetup.ModerationAuditCollectionName : ForumMongoSetup.NotificationsCollectionName;
        var field = failure == "audit" ? "Action" : "Type";
        var value = failure == "audit" ? "reminder.uphold" : "DiscussionReminderResult";
        await fx.Validate(collection, new(field, new BsonDocument("$ne", value)));
        DateTime decisionTime;
        try
        {
            await Decide(original.Id, "uphold", "requested", actor);
            var current = await GetRow(original.Id);
            decisionTime = current.GetProperty("decidedAtUtc").GetDateTime();
            Assert.Equal("upheld", current.GetProperty("status").GetString());
            // A temporary side-effect failure must not take away the operator's withdrawal right.
            await Decide(original.Id, "withdraw", "upheld");
        }
        finally { await fx.Validate(collection, new()); }

        await Task.WhenAll(Recovery.RunOnceAsync(), Recovery.RunOnceAsync());
        var recovered = await fx.Notice(original.RecipientSubId);
        Assert.Equal(2, recovered.Reminder!.Decisions.Count);
        Assert.All(recovered.Reminder.Decisions, d => Assert.False(d.Pending));
        var audits = await Audit.Find(a => a.TargetId == original.PostId).ToListAsync();
        Assert.Equal(2, audits.Count);
        var first = audits.Single(a => a.Action == "reminder.uphold");
        Assert.Equal(actor, first.OperatorSub);
        Assert.Equal(decisionTime, first.OccurredAtUtc);
        var result = await fx.Notices.Find(n => n.ReminderResult!.ReminderId == original.Id && n.Type == "DiscussionReminderResult").ToListAsync();
        Assert.Equal(2, result.Count);
        Assert.Contains(result, n => n.CreatedAtUtc == decisionTime);
        await fx.Send(original.RecipientSubId, "/api/forum/notifications/read-all", method: HttpMethod.Post);
        await Recovery.RunOnceAsync();
        Assert.Equal(0, (await fx.Send(original.RecipientSubId, Inbox)).GetProperty("unreadCounts").GetProperty("all").GetInt32());
        Assert.Equal(2, await Audit.CountDocumentsAsync(a => a.TargetId == original.PostId));
    }
}
