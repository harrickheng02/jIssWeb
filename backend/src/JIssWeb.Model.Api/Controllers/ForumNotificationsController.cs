using System.Text.Json.Serialization;
using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Controllers;

[ApiController]
[Route("api/forum/notifications")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ForumNotificationsController : ControllerBase
{
    private readonly ReporterHistory _history;
    private readonly IMongoCollection<InAppNotificationRecord> _notifications;
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly IMongoCollection<ForumReplyRecord> _replies;
    private readonly ForumAuthorDisplayResolver _authorNames;
    private readonly IMongoCollection<ArenaPointsEventRecord> _events;
    private readonly ArenaInquiryTasks _inquiries;

    /// <summary>D6 门禁：未发布批次（BatchId 非空且 ReleasedAtUtc 未置位）的通知对读取路径不可见。</summary>
    private static readonly FilterDefinition<InAppNotificationRecord> ReleasedGateFilter =
        Builders<InAppNotificationRecord>.Filter.Or(
            Builders<InAppNotificationRecord>.Filter.Eq(x => x.BatchId, null),
            Builders<InAppNotificationRecord>.Filter.Ne(x => x.ReleasedAtUtc, null));

    private static readonly FilterDefinitionBuilder<InAppNotificationRecord> Filter =
        Builders<InAppNotificationRecord>.Filter;
    private static readonly FilterDefinition<InAppNotificationRecord> Unread = Filter.Eq(n => n.ReadAtUtc, null);

    // 仅将事件类型映射到固定的界面分类。举报、警告和历史系统事件统一归入系统。
    private static readonly Dictionary<string, string> CategoryTypes = new(StringComparer.Ordinal)
    {
        ["replies"] = InAppNotificationTypes.ReplyToPost,
        ["inquiries"] = InAppNotificationTypes.ArenaInquiry,
        ["rewards"] = InAppNotificationTypes.ArenaRevealHit,
    };

    private static FilterDefinition<InAppNotificationRecord> VisibleTo(string recipient) =>
        Filter.Eq(n => n.RecipientSubId, recipient) & ReleasedGateFilter;

    private static FilterDefinition<InAppNotificationRecord>? ForCategory(string category) =>
        category == "system" ? Filter.Nin(n => n.Type, CategoryTypes.Values) :
        CategoryTypes.TryGetValue(category, out var type) ? Filter.Eq(n => n.Type, type) : null;

    private async Task<Dictionary<string, int>> CountUnreadAsync(
        FilterDefinition<InAppNotificationRecord> visible, CancellationToken ct)
    {
        // 与列表、页头和批量操作使用同一个放行范围。只聚合本人未读记录，不按分类分次请求。
        var totals = await _notifications.Aggregate().Match(visible & Unread)
            .Group(n => n.Type, group => new { Type = group.Key, Count = group.Count() })
            .ToListAsync(ct);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["all"] = totals.Sum(e => e.Count) };
        foreach (var (category, type) in CategoryTypes)
            counts[category] = totals.FirstOrDefault(e => e.Type == type)?.Count ?? 0;
        counts["system"] = totals.Where(e => !CategoryTypes.ContainsValue(e.Type)).Sum(e => e.Count);
        return counts;
    }

    public ForumNotificationsController(
        IMongoClient mongoClient,
        IOptions<MongoSettings> mongoOptions,
        ForumAuthorDisplayResolver authorNames, ILogger<ForumNotificationsController> logger)
    {
        var db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _history = new ReporterHistory(db);
        _notifications = db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _replies = db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
        _authorNames = authorNames;
        _inquiries = new ArenaInquiryTasks(db, logger);
        _events = db.GetCollection<ArenaPointsEventRecord>(ArenaMongoSetup.PointsEventsCollectionName);
    }

    [HttpGet]
    [Authorize]
    public async Task<ActionResult<ApiResult<PagedNotificationsDto>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] bool unreadOnly = false,
        [FromQuery] string category = "all")
    {
        var sub = TryGetSub();
        if (sub is null)
            return Unauthorized(ApiResult<PagedNotificationsDto>.Fail("未授权", "UNAUTHORIZED"));

        if (page < 1 || pageSize is < 1 or > 50 || ((long)page - 1) * pageSize > int.MaxValue)
            return BadRequest(ApiResult<PagedNotificationsDto>.Fail("分页参数无效", "INVALID_PAGINATION"));
        // MVC 默认把显式空值替换为默认值，多个值则只取首个。仅省略参数可使用默认分类。
        var categories = Request.Query[nameof(category)];
        var selected = category == "all" ? Filter.Empty : ForCategory(category);
        if (selected is null || categories.Count > 1 || categories.Count == 1 && string.IsNullOrWhiteSpace(categories[0]))
            return BadRequest(ApiResult<PagedNotificationsDto>.Fail("通知分类无效", "INVALID_NOTIFICATION_CATEGORY"));

        var ct = HttpContext.RequestAborted;
        await _inquiries.RetryPendingAsync(sub, ct);
        var visible = VisibleTo(sub);
        var counts = await CountUnreadAsync(visible, ct);
        var filter = visible & selected;
        var total = unreadOnly ? counts[category] : await _notifications.CountDocumentsAsync(filter, cancellationToken: ct);
        if (unreadOnly) filter &= Unread;
        var items = await _notifications.Find(filter)
            .SortByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(ct);

        // 仅读取当前页已释放且收件人相符的命中奖励。历史通知的操作人可能是被揭露者。
        var keys = items.Where(n => n.Type == InAppNotificationTypes.ArenaRevealHit && n.EventId != null)
            .Select(n => n.EventId!).ToList();
        var rewards = new Dictionary<string, int>(StringComparer.Ordinal);
        if (keys.Count > 0)
        {
            var events = await _events.Find(e => keys.Contains(e.EventId) && e.UserId == sub &&
                    e.Type == ArenaPointsEventType.Hit && e.Delta > 0)
                .Project(e => new { e.EventId, e.Delta }).ToListAsync(HttpContext.RequestAborted);
            foreach (var entry in events) rewards[entry.EventId] = entry.Delta;
        }
        var actorNames = await _authorNames.ResolveAsync(items.Where(n => !IsSystem(n)).Select(n => n.ActorSubId));
        var reportIds = items.Where(IsReportNotice).Select(n => n.ReportId!).Distinct().ToList();
        var available = await _history.VisibleIdsAsync(sub, reportIds, ct);
        var reminders = await LoadRemindersAsync(sub, items, ct);
        var dtos = items.Select(n => MapDto(n, actorNames, rewards, available, reminders.GetValueOrDefault(n.Id))).ToList();
        await CheckLinksAsync(dtos, ct);
        return Ok(ApiResult<PagedNotificationsDto>.Ok(new PagedNotificationsDto
        {
            Items = dtos,
            TotalCount = (int)total,
            UnreadCounts = counts,
            Page = page,
            PageSize = pageSize,
        }));
    }

    private sealed record ReminderLink(DiscussionReminderDto Info, string Title, string PostId, string? ReplyId);

    private async Task<Dictionary<string, ReminderLink>> LoadRemindersAsync(
        string sub, List<InAppNotificationRecord> page, CancellationToken ct)
    {
        // A result remembers the historical action. The current state always comes from
        // the writer's original notice, even when a later withdrawal is on another page.
        var originals = page.Where(n => n.Type == InAppNotificationTypes.DiscussionReminder && n.Reminder != null)
            .ToDictionary(n => n.Id, StringComparer.Ordinal);
        var results = page.Where(n => n.Type == InAppNotificationTypes.DiscussionReminderResult && n.ReminderResult != null)
            .ToArray();
        var missing = results.Select(n => n.ReminderResult!.ReminderId).Except(originals.Keys).ToList();
        if (missing.Count > 0)
        {
            var extra = await _notifications.Find(n => n.RecipientSubId == sub && n.BatchId == null &&
                n.Type == InAppNotificationTypes.DiscussionReminder && n.Reminder != null && missing.Contains(n.Id))
                .ToListAsync(ct);
            foreach (var n in extra) originals[n.Id] = n;
        }

        var sources = await DiscussionReminderSource.LoadAsync(_posts, originals.Values, includeBody: false, ct);
        var links = new Dictionary<string, ReminderLink>(StringComparer.Ordinal);
        foreach (var n in originals.Values.Concat(results))
        {
            var key = n.ReminderResult?.ReminderId ?? n.Id;
            if (!originals.TryGetValue(key, out var original)) continue;
            var source = sources[key];
            links[n.Id] = new(DiscussionReminderDto.From(original.Reminder!, source.State, n.ReminderResult?.Outcome),
                source.Title, original.PostId, original.Reminder!.ReplyId);
        }
        return links;
    }

    private async Task CheckLinksAsync(List<NotificationDto> items, CancellationToken ct)
    {
        // 历史举报快照可能写入过未公开的修改稿。只从当前公开帖子取举报标题，其余类型保留原快照。
        var linked = items.Where(n => n.Type != InAppNotificationTypes.ForumWarning && n.Reminder == null).ToList();
        if (linked.Count == 0) return;
        var postIds = linked.Select(n => n.PostId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        var posts = await _posts.Find(p => postIds.Contains(p.Id) && p.State == ForumContentStates.Published)
            .Project(p => new { p.Id, p.Title }).ToListAsync(ct);
        var visible = posts.ToDictionary(p => p.Id, p => p.Title, StringComparer.Ordinal);
        foreach (var n in linked)
        {
            if (!visible.TryGetValue(n.PostId, out var title)) n.LinkState = "unavailable";
            if (n.Type is InAppNotificationTypes.ReportAcknowledged or InAppNotificationTypes.ReportResolved)
                n.PostTitle = title ?? "";
        }

        var replies = linked.Where(n => n.LinkState is null && !string.IsNullOrWhiteSpace(n.ReplyId)).ToList();
        if (replies.Count == 0) return;
        var ids = replies.Select(n => n.ReplyId!).ToList();
        var children = await _replies.Find(r => ids.Contains(r.Id) && r.State == ForumContentStates.Published)
            .Project(r => new { r.Id, r.PostId }).ToListAsync(ct);
        var parents = children.ToDictionary(r => r.Id, r => r.PostId, StringComparer.Ordinal);
        foreach (var n in replies)
            if (!parents.TryGetValue(n.ReplyId!, out var parent) || parent != n.PostId) n.LinkState = "postOnly";
    }

    [HttpGet("unread-count")]
    [Authorize]
    public async Task<ActionResult<ApiResult<UnreadCountDto>>> UnreadCount()
    {
        var sub = TryGetSub();
        if (sub is null)
            return Unauthorized(ApiResult<UnreadCountDto>.Fail("未授权", "UNAUTHORIZED"));

        await _inquiries.RetryPendingAsync(sub, HttpContext.RequestAborted);
        var count = await _notifications.CountDocumentsAsync(VisibleTo(sub) & Unread,
            cancellationToken: HttpContext.RequestAborted);
        return Ok(ApiResult<UnreadCountDto>.Ok(new UnreadCountDto { Count = (int)count }));
    }

    [HttpPost("{id}/read")]
    [Authorize]
    public async Task<ActionResult<ApiResult<object>>> MarkRead(string id)
    {
        var sub = TryGetSub();
        if (sub is null)
            return Unauthorized(ApiResult<object>.Fail("未授权", "UNAUTHORIZED"));

        var now = DateTime.UtcNow;
        var ownedByCaller = VisibleTo(sub) & Filter.Eq(n => n.Id, id);
        var unreadOwnedByCaller = ownedByCaller & Unread;

        var update = Builders<InAppNotificationRecord>.Update.Set(x => x.ReadAtUtc, now);
        var result = await _notifications.UpdateOneAsync(unreadOwnedByCaller, update);
        if (result.MatchedCount == 0)
        {
            var exists = await _notifications.Find(ownedByCaller).Project(x => x.Id).FirstOrDefaultAsync();
            if (exists is null)
                return NotFound(ApiResult<object>.Fail("未找到", "NOT_FOUND"));
        }

        return Ok(ApiResult<object>.Ok(new { }));
    }

    [HttpPost("read-all")]
    [Authorize]
    public Task<ActionResult<ApiResult<object>>> MarkAllRead() => MarkMatchingReadAsync(Filter.Empty);

    // 独立路由防止旧版服务忽略分类条件后误执行全部已读。
    [HttpPost("categories/{category}/read")]
    [Authorize]
    public async Task<ActionResult<ApiResult<object>>> MarkCategoryRead(string category)
    {
        var selected = ForCategory(category);
        if (selected is null)
            return BadRequest(ApiResult<object>.Fail("通知分类无效", "INVALID_NOTIFICATION_CATEGORY"));
        return await MarkMatchingReadAsync(selected);
    }

    private async Task<ActionResult<ApiResult<object>>> MarkMatchingReadAsync(FilterDefinition<InAppNotificationRecord> selected)
    {
        var sub = TryGetSub();
        if (sub is null)
            return Unauthorized(ApiResult<object>.Fail("未授权", "UNAUTHORIZED"));

        await _notifications.UpdateManyAsync(VisibleTo(sub) & selected & Unread,
            Builders<InAppNotificationRecord>.Update.Set(n => n.ReadAtUtc, DateTime.UtcNow),
            cancellationToken: HttpContext.RequestAborted);
        return Ok(ApiResult<object>.Ok(new { }));
    }

    private string? TryGetSub()
    {
        try
        {
            return User.GetUserId();
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsSystem(InAppNotificationRecord n) =>
        n.Type is not (InAppNotificationTypes.ReplyToPost or InAppNotificationTypes.ArenaInquiry);

    private static bool IsReportNotice(InAppNotificationRecord n) =>
        n.Type is InAppNotificationTypes.ReportResolved or InAppNotificationTypes.ReportAcknowledged
        && !string.IsNullOrWhiteSpace(n.ReportId);

    private static NotificationDto MapDto(InAppNotificationRecord n, IReadOnlyDictionary<string, string> names,
        IReadOnlyDictionary<string, int> rewards, IReadOnlySet<string> availableReports, ReminderLink? reminder)
    {
        var missing = n.Type is InAppNotificationTypes.DiscussionReminder or InAppNotificationTypes.DiscussionReminderResult
            && reminder?.Info.ContentState != "current";
        var system = IsSystem(n);
        var actorKey = system ? "" : n.ActorSubId ?? "";
        var actorDisplayName = system ? "系统" :
            names.TryGetValue(actorKey, out var name) ? name : ForumDisplayName.ForSub(actorKey);
        return new NotificationDto
        {
            Id = n.Id,
            Type = n.Type,
            PostId = missing ? "" : reminder?.PostId ?? n.PostId,
            ReplyId = missing ? null : reminder is not null ? reminder.ReplyId : n.ReplyId,
            Reminder = reminder?.Info,
            LinkState = missing ? "unavailable" : null,
            ReportId = IsReportNotice(n) && availableReports.Contains(n.ReportId!) ? n.ReportId : null,
            ActorId = actorKey,
            ActorDisplayName = actorDisplayName,
            PostTitle = missing ? "" : reminder?.Title ?? n.PostTitle,
            PointsAwarded = n.Type == InAppNotificationTypes.ArenaRevealHit && n.EventId != null &&
                rewards.TryGetValue(n.EventId, out var amount) ? amount : null,
            Read = n.ReadAtUtc.HasValue,
            CreatedAtUtc = n.CreatedAtUtc,
        };
    }
}

public class PagedNotificationsDto
{
    public List<NotificationDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public Dictionary<string, int> UnreadCounts { get; set; } = new();
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class NotificationDto
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string PostId { get; set; } = "";
    public string? ReplyId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReportId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DiscussionReminderDto? Reminder { get; set; }
    public string ActorId { get; set; } = "";
    public string ActorDisplayName { get; set; } = "";
    public string PostTitle { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PointsAwarded { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LinkState { get; set; }
    public bool Read { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public class UnreadCountDto
{
    public int Count { get; set; }
}
