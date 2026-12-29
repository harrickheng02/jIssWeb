using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Options;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Authorization;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Options;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using static JIssWeb.Model.Api.Models.DiscussionReminderStatuses;

namespace JIssWeb.Model.Api.Controllers;

[ApiController, Authorize, RequireForumModerator, Route("api/mod/reminders")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ModRemindersController : ControllerBase
{
    private readonly IMongoCollection<InAppNotificationRecord> _notices;
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly ForumBoardsOptions _boards;
    private readonly ForumModerationAccessService _access;
    private readonly DiscussionReminderDelivery _delivery;
    private static readonly FilterDefinitionBuilder<InAppNotificationRecord> Filter = Builders<InAppNotificationRecord>.Filter;

    public ModRemindersController(IMongoClient client, IOptions<MongoSettings> options,
        IOptions<ForumBoardsOptions> boards, ForumModerationAccessService access, DiscussionReminderDelivery delivery)
    {
        var db = client.GetDatabase(options.Value.DatabaseName);
        _notices = db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _boards = boards.Value;
        _access = access;
        _delivery = delivery;
    }

    private FilterDefinition<InAppNotificationRecord>? Scope(string sub)
    {
        var filter = Filter.Where(n => n.Type == InAppNotificationTypes.DiscussionReminder
            && n.BatchId == null && n.Reminder != null);
        if (User.GetForumPrincipalRole() == ForumPrincipalRole.Admin) return filter;
        var ids = _access.GetModeratorBoardIdScope(User, sub);
        if (ids is null) return null;
        // The immutable label is a title. All boards sharing it must be in scope.
        var allowed = _boards.Boards.Where(b => !string.IsNullOrWhiteSpace(b.Title))
            .GroupBy(b => b.Title.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.All(b => ids.Contains(b.Id?.Trim(), StringComparer.OrdinalIgnoreCase)))
            .SelectMany(group => group.Select(b => b.Title)).Distinct().ToArray();
        return filter & Filter.In(n => n.Reminder!.Board, allowed);
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string status = Requested, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 50 || ((long)page - 1) * pageSize > int.MaxValue)
            return BadRequest(ApiResult.Fail("分页参数无效", "INVALID_PAGINATION"));
        var values = Request.Query[nameof(status)];
        if (values.Count > 1 || values.Count == 1 && string.IsNullOrWhiteSpace(values[0])
            || status is not (Active or Requested or Upheld or Withdrawn or "all"))
            return BadRequest(ApiResult.Fail("状态无效", "INVALID_STATUS"));

        var sub = TryGetSub();
        if (sub is null) return Unauthorized(ApiResult.Fail("未授权", "UNAUTHORIZED"));
        var filter = Scope(sub);
        if (filter is null) return StatusCode(403, ApiResult.Fail("无权访问", "FORBIDDEN"));
        filter &= (await UnreleasedForumContent.LoadAsync(_posts, ct)).Reminders();
        if (status != "all") filter &= Filter.Eq(n => n.Reminder!.Status, status);
        var total = await _notices.CountDocumentsAsync(filter, cancellationToken: ct);
        var notices = await _notices.Find(filter).SortByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id)
            .Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(ct);
        var sources = await DiscussionReminderSource.LoadAsync(_posts, notices, includeBody: true, ct);
        var items = notices.Select(n =>
        {
            var reminder = n.Reminder!;
            var source = sources[n.Id];
            var current = source.State == "current";
            return new
            {
                n.Id, n.CreatedAtUtc, reminder.Board, reminder.Status, reminder.Kind, reminder.Confidence,
                reminder.Feedback, reminder.FeedbackAtUtc, reminder.ReviewReason, reminder.RequestedAtUtc,
                DecidedAtUtc = reminder.Decisions.LastOrDefault()?.DecidedAtUtc,
                TargetType = reminder.RemovedTargetType ?? (reminder.ReplyId is null ? "post" : "reply"),
                PostId = current ? n.PostId : null, ReplyId = current ? reminder.ReplyId : null,
                ContentState = source.State, source.Title, source.Body,
            };
        }).ToArray();
        return Ok(ApiResult<object>.Ok(new { items, totalCount = total, page, pageSize }));
    }

    [HttpPost("{id}/uphold")]
    public Task<IActionResult> Uphold(string id, ReminderDecisionRequest input, CancellationToken ct)
        => DecideAsync(id, input.ExpectedStatus, Upheld, ct);

    [HttpPost("{id}/withdraw")]
    public Task<IActionResult> Withdraw(string id, ReminderDecisionRequest input, CancellationToken ct)
        => DecideAsync(id, input.ExpectedStatus, Withdrawn, ct);

    private async Task<IActionResult> DecideAsync(string id, string? expected, string outcome, CancellationToken ct)
    {
        var sub = TryGetSub();
        if (sub is null) return Unauthorized(ApiResult.Fail("未授权", "UNAUTHORIZED"));
        if (expected is not (Active or Requested or Upheld) || outcome == Upheld && expected != Requested)
            return BadRequest(ApiResult.Fail("请核对提醒状态", "INVALID_STATUS"));
        var filter = Scope(sub);
        if (filter is null) return StatusCode(403, ApiResult.Fail("无权访问", "FORBIDDEN"));
        filter &= Filter.Eq(n => n.Id, id);
        var original = await _notices.Find(filter).FirstOrDefaultAsync(ct);
        if (original?.Reminder is not { } reminder ||
            await UnreleasedForumContent.IsPrivateAsync(_posts, original.PostId, "reply", reminder.ReplyId, ct))
            return NotFound(ApiResult.Fail("未找到", "NOT_FOUND"));
        if (reminder.Status != expected) return Changed();
        if (outcome == Upheld)
        {
            var sources = await DiscussionReminderSource.LoadAsync(_posts, [original], includeBody: false, ct);
            if (sources[id].State != "current")
                return Conflict(ApiResult.Fail("原文已变更或不可见，请重新核对", "TARGET_UNAVAILABLE"));
        }

        // The status and durable delivery records are written together. A second operator
        // acting on the preceding state cannot accidentally withdraw a fresh decision.
        var decision = new DiscussionReminderDecision
        {
            ActorSub = sub,
            Outcome = outcome,
            BoardId = ForumBoardIdLookup.ResolveBoardIdFromTitle(_boards, reminder.Board),
        };
        var sameSource = Filter.Eq(n => n.PostId, original.PostId) & Filter.Eq(n => n.Reminder!.ReplyId, reminder.ReplyId);
        var updated = await _notices.FindOneAndUpdateAsync(filter & sameSource & Filter.Eq(n => n.Reminder!.Status, expected),
            Builders<InAppNotificationRecord>.Update.Set(n => n.Reminder!.Status, outcome)
                .Push(n => n.Reminder!.Decisions, decision),
            new FindOneAndUpdateOptions<InAppNotificationRecord> { ReturnDocument = ReturnDocument.After }, ct);
        if (updated is null) return Changed();

        await _delivery.TryDeliverDecisionAsync(updated, decision, ct);
        return Ok(ApiResult<object>.Ok(new { id, status = outcome }));
    }

    private ConflictObjectResult Changed() => Conflict(ApiResult.Fail("提醒状态已变化，请刷新后核对", "REMINDER_CHANGED"));

    private string? TryGetSub()
    {
        try { return User.GetUserId(); }
        catch (UnauthorizedAccessException) { return null; }
    }
}

public sealed record ReminderDecisionRequest(string? ExpectedStatus);
