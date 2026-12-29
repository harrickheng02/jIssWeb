using System.Text.Json.Serialization;
using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Controllers;

[ApiController, Authorize, Route("api/forum/reminders")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ForumRemindersController(IMongoClient client, IOptions<MongoSettings> options) : ControllerBase
{
    private readonly IMongoCollection<InAppNotificationRecord> _notices = client.GetDatabase(options.Value.DatabaseName)
        .GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);

    [HttpPost("{id}/feedback")]
    public Task<ActionResult<ApiResult<DiscussionReminderDto>>> Feedback(string id, ReminderFeedback input, CancellationToken ct)
        => ReactAsync(id, input.Value, review: false, ct);

    [HttpPost("{id}/request-review")]
    public Task<ActionResult<ApiResult<DiscussionReminderDto>>> RequestReview(string id, ReminderReviewRequest input, CancellationToken ct)
        => ReactAsync(id, input.Reason, review: true, ct);

    private async Task<ActionResult<ApiResult<DiscussionReminderDto>>> ReactAsync(
        string id, string? choice, bool review, CancellationToken ct)
    {
        string sub;
        try { sub = User.GetUserId(); }
        catch (UnauthorizedAccessException) { return Unauthorized(ApiResult<DiscussionReminderDto>.Fail("未授权", "UNAUTHORIZED")); }
        if (review ? choice is not ("context" or "quotation" or "disagree") : choice is not ("helpful" or "unhelpful"))
            return BadRequest(ApiResult<DiscussionReminderDto>.Fail("请选择有效的选项", "INVALID_INPUT"));

        var f = Builders<InAppNotificationRecord>.Filter;
        var owned = f.Where(n => n.Id == id && n.RecipientSubId == sub && n.BatchId == null
            && n.Type == InAppNotificationTypes.DiscussionReminder && n.Reminder != null);
        var open = owned & f.Eq(n => n.Reminder!.Status, DiscussionReminderStatuses.Active);
        if (!review) open &= f.Eq(n => n.Reminder!.Feedback, null);

        // 同一原子更新保留首次已读时间，避免与“全部已读”互相覆盖。
        var now = DateTime.UtcNow;
        var fields = new BsonDocument("ReadAtUtc", new BsonDocument("$ifNull", new BsonArray { "$ReadAtUtc", now }));
        if (review)
        {
            fields.Add("Reminder.Status", DiscussionReminderStatuses.Requested);
            fields.Add("Reminder.ReviewReason", choice);
            fields.Add("Reminder.RequestedAtUtc", now);
        }
        else
        {
            fields.Add("Reminder.Feedback", choice);
            fields.Add("Reminder.FeedbackAtUtc", now);
        }
        var update = Builders<InAppNotificationRecord>.Update.Pipeline(new[] { new BsonDocument("$set", fields) });
        var row = await _notices.FindOneAndUpdateAsync(open, update,
            new FindOneAndUpdateOptions<InAppNotificationRecord> { ReturnDocument = ReturnDocument.After }, ct);
        if (row is null)
        {
            row = await _notices.Find(owned).FirstOrDefaultAsync(ct);
            if (row?.Reminder is null) return NotFound(ApiResult<DiscussionReminderDto>.Fail("未找到", "NOT_FOUND"));
            if ((review ? row.Reminder.ReviewReason : row.Reminder.Feedback) != choice)
                return Conflict(ApiResult<DiscussionReminderDto>.Fail("提醒状态已变化，请刷新后核对", "REMINDER_CHANGED"));
        }
        return Ok(ApiResult<DiscussionReminderDto>.Ok(DiscussionReminderDto.From(row.Reminder!)));
    }
}

public sealed record ReminderFeedback(string? Value);
public sealed record ReminderReviewRequest(string? Reason);

public sealed record DiscussionReminderDto(string Kind, string Status, string? Feedback, DateTime? FeedbackAtUtc,
    string? ReviewReason, DateTime? RequestedAtUtc,
    DateTime? DecidedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContentState,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Outcome)
{
    internal static DiscussionReminderDto From(DiscussionReminderRecord reminder, string? contentState = null, string? outcome = null) =>
        new(reminder.Kind, reminder.Status, reminder.Feedback, reminder.FeedbackAtUtc,
            reminder.ReviewReason, reminder.RequestedAtUtc, reminder.Decisions.LastOrDefault()?.DecidedAtUtc,
            contentState, outcome);
}
