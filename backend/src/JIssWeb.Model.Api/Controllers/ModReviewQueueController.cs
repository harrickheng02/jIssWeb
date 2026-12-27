using System.Text.RegularExpressions;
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
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Controllers;

/// <summary>
/// AI 版主阶段一：复审队列。运营者在这里对 AI 判定结果做最终处置——
/// approve 恢复公开、reject 删除；两者都写审计。入队本身不写审计（AI 量大，会淹没版主时间线）。
/// </summary>
[ApiController]
[Route("api/mod/review-queue")]
public class ModReviewQueueController : ControllerBase
{
    private readonly IMongoCollection<ForumModerationQueueRecord> _queue;
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly IMongoCollection<ForumReplyRecord> _replies;
    private readonly ForumReviewDecisionService _decisions;
    private readonly ForumModerationAccessService _access;
    private readonly IOptions<ForumBoardsOptions> _boards;

    public ModReviewQueueController(
        IMongoClient mongoClient,
        IOptions<MongoSettings> mongoOptions,
        IOptions<ForumBoardsOptions> boardOptions,
        ForumModerationAccessService access,
        ForumReviewDecisionService decisions)
    {
        var db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _queue = db.GetCollection<ForumModerationQueueRecord>(ForumMongoSetup.ModerationQueueCollectionName);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _replies = db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
        _decisions = decisions;
        _access = access;
        _boards = boardOptions;
    }

    [HttpGet]
    [Authorize]
    [RequireForumModerator]
    public async Task<ActionResult<ApiResult<PagedReviewQueueDto>>> List(
        [FromQuery] string? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize < 1 || pageSize > 50 || ((long)page - 1) * pageSize > int.MaxValue)
            return BadRequest(ApiResult<PagedReviewQueueDto>.Fail("分页参数无效", "INVALID_PAGINATION"));

        var sub = TryGetSub();
        if (sub is null) return Unauthorized(ApiResult<PagedReviewQueueDto>.Fail("未授权", "UNAUTHORIZED"));

        var filter = ExcludeLegacyConfessions();
        var normalizedStatus = (status ?? "").Trim();
        if (normalizedStatus.Length > 0)
        {
            if (!IsKnownStatus(normalizedStatus))
                return BadRequest(ApiResult<PagedReviewQueueDto>.Fail("状态无效", "INVALID_STATUS"));
            filter &= Builders<ForumModerationQueueRecord>.Filter.Eq(x => x.Status, normalizedStatus);
        }

        var boardFilter = QueueBoardFilter(sub);
        if (boardFilter is null)
            return StatusCode(StatusCodes.Status403Forbidden, ApiResult<PagedReviewQueueDto>.Fail("无权访问", "FORBIDDEN"));
        filter &= boardFilter;
        filter &= (await UnreleasedForumContent.LoadAsync(_posts, ct)).Reviewable();

        var total = await _queue.CountDocumentsAsync(filter, cancellationToken: ct);
        var rows = await _queue.Find(filter)
            .SortByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(ct);

        var dtos = await ToDtosAsync(rows, ct);
        return Ok(ApiResult<PagedReviewQueueDto>.Ok(new PagedReviewQueueDto
        {
            Items = dtos,
            TotalCount = (int)total,
            Page = page,
            PageSize = pageSize,
        }));
    }

    [HttpPost("{id}/approve")]
    [Authorize]
    [RequireForumModerator]
    public Task<ActionResult<ApiResult<ReviewQueueItemDto>>> Approve(string id, CancellationToken ct = default)
        => DecideAsync(id, approve: true, ct);

    [HttpPost("{id}/reject")]
    [Authorize]
    [RequireForumModerator]
    public Task<ActionResult<ApiResult<ReviewQueueItemDto>>> Reject(string id, CancellationToken ct = default)
        => DecideAsync(id, approve: false, ct);

    private async Task<ActionResult<ApiResult<ReviewQueueItemDto>>> DecideAsync(string id, bool approve, CancellationToken ct)
    {
        var sub = TryGetSub();
        if (sub is null) return Unauthorized(ApiResult<ReviewQueueItemDto>.Fail("未授权", "UNAUTHORIZED"));

        if (!ObjectId.TryParse(id, out _))
            return NotFound(ApiResult<ReviewQueueItemDto>.Fail("队列项不存在", "NOT_FOUND"));
        var byId = Builders<ForumModerationQueueRecord>.Filter.Eq(x => x.Id, id) & ExcludeLegacyConfessions();
        var boardFilter = QueueBoardFilter(sub);
        var row = boardFilter is null ? null : await _queue.Find(byId & boardFilter).FirstOrDefaultAsync(ct);
        if (row is null)
        {
            if (User.GetForumPrincipalRole() == ForumPrincipalRole.Moderator && await _queue.Find(byId).AnyAsync(ct))
                return StatusCode(StatusCodes.Status403Forbidden, ApiResult<ReviewQueueItemDto>.Fail("无权处置该内容", "FORBIDDEN"));
            return NotFound(ApiResult<ReviewQueueItemDto>.Fail("队列项不存在", "NOT_FOUND"));
        }

        if (await UnreleasedForumContent.IsPrivateAsync(_posts, row.PostId, row.TargetType, row.TargetId, ct))
            return Conflict(ApiResult<ReviewQueueItemDto>.Fail("目标内容不可处置", "TARGET_UNAVAILABLE"));

        var result = await _decisions.DecideAsync(row, approve, sub, ct);
        if (result == ReviewDecisionResult.Conflict)
            return Conflict(ApiResult<ReviewQueueItemDto>.Fail("该项已处置或正在处置", "ALREADY_HANDLED"));
        if (result == ReviewDecisionResult.TargetBusy)
            return Conflict(ApiResult<ReviewQueueItemDto>.Fail("同一内容的另一项复审尚未完成，请稍后重试", "TARGET_BUSY"));
        if (result == ReviewDecisionResult.TargetUnavailable)
            return Conflict(ApiResult<ReviewQueueItemDto>.Fail("目标内容已变更或不可处置，请刷新后核对", "TARGET_UNAVAILABLE"));

        var dtos = await ToDtosAsync(new[] { row }, ct);
        return Ok(ApiResult<ReviewQueueItemDto>.Ok(dtos[0]));
    }

    // Older reveal jobs classified a temporary ID before a real post existed.
    // Require the exact old combination, not just a similar-looking prefix.
    private static FilterDefinition<ForumModerationQueueRecord> ExcludeLegacyConfessions()
    {
        var f = Builders<ForumModerationQueueRecord>.Filter;
        return !f.Where(x => x.TargetType == "post" && x.BoardId == "综合"
            && x.AuthorSubId != "" && x.TargetId == x.PostId && x.TargetId == "confession-" + x.AuthorSubId);
    }

    private FilterDefinition<ForumModerationQueueRecord>? QueueBoardFilter(string sub)
    {
        var builder = Builders<ForumModerationQueueRecord>.Filter;
        if (User.GetForumPrincipalRole() == ForumPrincipalRole.Admin) return builder.Empty;

        var scope = _access.GetModeratorBoardIdScope(User, sub);
        if (scope is null || scope.Count == 0) return null;

        // 老记录混存板块 ID、标题。只要任一匹配板块不在范围内，就不能按另一种解释放行。
        var allowed = scope.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var board in _boards.Value.Boards)
        {
            var id = board.Id?.Trim();
            var tokens = scope.Contains(id, StringComparer.OrdinalIgnoreCase) ? allowed : excluded;
            if (!string.IsNullOrEmpty(id)) tokens.Add(id);
            if (!string.IsNullOrWhiteSpace(board.Title)) tokens.Add(board.Title.Trim());
        }

        static IEnumerable<StringOrRegularExpression> Matches(IEnumerable<string> tokens) =>
            tokens.Select(token => new StringOrRegularExpression(
                new BsonRegularExpression($@"\A\s*{Regex.Escape(token)}\s*\z", "i")));

        return builder.StringIn(x => x.BoardId, Matches(allowed))
            & builder.StringNin(x => x.BoardId, Matches(excluded));
    }

    private async Task<List<ReviewQueueItemDto>> ToDtosAsync(IReadOnlyList<ForumModerationQueueRecord> rows, CancellationToken ct)
    {
        var postIds = rows.Where(x => string.Equals(x.TargetType, "post", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.TargetId).Distinct().ToList();
        var replyIds = rows.Where(x => string.Equals(x.TargetType, "reply", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.TargetId).Distinct().ToList();

        var posts = postIds.Count == 0
            ? new Dictionary<string, ForumPostRecord>()
            : (await _posts.Find(Builders<ForumPostRecord>.Filter.In(x => x.Id, postIds)).ToListAsync(ct))
                .ToDictionary(x => x.Id, x => x);
        var replies = replyIds.Count == 0
            ? new Dictionary<string, ForumReplyRecord>()
            : (await _replies.Find(Builders<ForumReplyRecord>.Filter.In(x => x.Id, replyIds)).ToListAsync(ct))
                .ToDictionary(x => x.Id, x => x);

        return rows.Select(row =>
        {
            var dto = new ReviewQueueItemDto
            {
                Id = row.Id,
                TargetType = row.TargetType,
                TargetId = row.TargetId,
                PostId = row.PostId,
                BoardId = row.BoardId,
                AuthorSubId = row.AuthorSubId,
                Source = row.Source,
                Status = row.Status,
                PendingDecision = row.InProgress is null ? null : row.InProgress.Approve ? "approve" : "reject",
                RetryAfterUtc = row.InProgress?.RetryAfterUtc,
                Verdict = row.Verdict,
                Confidence = row.Confidence,
                Reason = row.Reason,
                CreatedAtUtc = row.CreatedAtUtc,
                HandledBySub = row.HandledBySub,
                HandledAtUtc = row.HandledAtUtc,
            };
            if (string.Equals(row.TargetType, "post", StringComparison.OrdinalIgnoreCase)
                && posts.TryGetValue(row.TargetId, out var post))
            {
                dto.Title = post.Title;
                dto.ContentExcerpt = Excerpt(post.Body);
                dto.ContentState = post.State;
            }
            else if (replies.TryGetValue(row.TargetId, out var reply))
            {
                dto.ContentExcerpt = Excerpt(reply.Body);
                dto.ContentState = reply.State;
            }
            return dto;
        }).ToList();
    }

    private static string Excerpt(string? body)
    {
        var text = (body ?? "").Trim().Replace("\r", " ").Replace("\n", " ");
        return text.Length <= 200 ? text : text[..200];
    }

    private static bool IsKnownStatus(string status) =>
        status is ForumModerationQueueStatuses.Pending
            or ForumModerationQueueStatuses.Flagged
            or ForumModerationQueueStatuses.Approved
            or ForumModerationQueueStatuses.Rejected;

    private string? TryGetSub()
    {
        try { return User.GetUserId(); }
        catch (UnauthorizedAccessException) { return null; }
    }
}

public class PagedReviewQueueDto
{
    public List<ReviewQueueItemDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class ReviewQueueItemDto
{
    public string Id { get; set; } = "";
    public string TargetType { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string PostId { get; set; } = "";
    public string BoardId { get; set; } = "";
    public string AuthorSubId { get; set; } = "";
    public string Source { get; set; } = "";
    public string Status { get; set; } = "";
    public string? Verdict { get; set; }
    public double? Confidence { get; set; }
    public string? Reason { get; set; }
    public string? Title { get; set; }
    public string? ContentExcerpt { get; set; }
    public string? ContentState { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string? PendingDecision { get; set; }
    public DateTime? RetryAfterUtc { get; set; }
    public string? HandledBySub { get; set; }
    public DateTime? HandledAtUtc { get; set; }
}
