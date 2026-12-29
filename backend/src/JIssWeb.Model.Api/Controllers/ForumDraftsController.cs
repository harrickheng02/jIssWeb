using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Authorization;
using JIssWeb.Model.Api.Middleware;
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

[ApiController]
[Route("api/forum/posts/drafts")]
[Authorize]
public class ForumDraftsController : ControllerBase
{
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly IMongoCollection<ForumTagRecord> _tags;
    private readonly IOptions<ForumBoardsOptions> _boardOptions;
    private readonly ForumAuthorDisplayResolver _authorNames;
    private readonly IForumBlockedWordFilter _blockedWords;
    private readonly IForumPostRateLimitService _postRateLimit;
    private readonly IForumBehaviorSignalService _behaviorSignals;
    private readonly ILogger<ForumDraftsController> _logger;
    private readonly DiscussionReminderDelivery _reminders;
    private readonly IContentModerationGate _moderation;

    public ForumDraftsController(
        IMongoClient mongoClient,
        IOptions<MongoSettings> mongoOptions,
        IOptions<ForumBoardsOptions> boardOptions,
        ForumAuthorDisplayResolver authorNames,
        IForumBlockedWordFilter blockedWords,
        IForumPostRateLimitService postRateLimit,
        IForumBehaviorSignalService behaviorSignals,
        ILogger<ForumDraftsController> logger,
        DiscussionReminderDelivery reminders,
        IContentModerationGate moderation)
    {
        var db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _tags = db.GetCollection<ForumTagRecord>(ForumMongoSetup.TagsCollectionName);
        _boardOptions = boardOptions;
        _authorNames = authorNames;
        _blockedWords = blockedWords;
        _postRateLimit = postRateLimit;
        _behaviorSignals = behaviorSignals;
        _logger = logger;
        _reminders = reminders;
        _moderation = moderation;
    }

    // POST api/forum/posts/drafts
    [HttpPost]
    [BlockForumMuted]
    public async Task<ActionResult<ApiResult<PublishDraftResultDto>>> CreateDraft([FromBody] CreateDraftRequest request)
    {
        var sub = GetSub();
        if (sub is null) return Unauthorized(ApiResult<PublishDraftResultDto>.Fail("未授权", "UNAUTHORIZED"));

        var title = request.Title?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(title))
            return BadRequest(ApiResult<PublishDraftResultDto>.Fail("标题不能为空", "INVALID_INPUT"));

        // Tags normalization (optional)
        var tagsResult = NormalizeTags(request.Tags);
        if (tagsResult.Error is not null)
            return BadRequest(ApiResult<PublishDraftResultDto>.Fail(tagsResult.Error, tagsResult.Code));

        var now = DateTime.UtcNow;
        var doc = new ForumPostRecord
        {
            Id = ObjectId.GenerateNewId().ToString(),
            Title = title,
            Body = request.Body?.Trim() ?? "",
            Excerpt = MakeExcerpt(request.Body?.Trim() ?? ""),
            AuthorSubId = sub,
            Board = ResolveBoard(request.BoardId) ?? DefaultBoard(),
            Tags = tagsResult.Tags ?? new List<string>(),
            State = "draft",
            CreatedAtUtc = now,
        };
        await _posts.InsertOneAsync(doc);
        return Ok(ApiResult<PublishDraftResultDto>.Ok(new PublishDraftResultDto { Id = doc.Id, State = "draft" }));
    }

    // Publish, edit and delete must agree on the same draft seen before validation.
    private static FilterDefinition<ForumPostRecord> OriginalDraft(ForumPostRecord draft) =>
        Builders<ForumPostRecord>.Filter.Where(x => x.Id == draft.Id && x.AuthorSubId == draft.AuthorSubId
            && x.State == ForumContentStates.Draft && x.UpdatedAtUtc == draft.UpdatedAtUtc
            && x.Board == draft.Board && x.Title == draft.Title && x.Body == draft.Body);

    // PUT api/forum/posts/drafts/{draftId}
    [HttpPut("{draftId}")]
    [BlockForumMuted]
    public async Task<ActionResult<ApiResult<PostDetailDto>>> UpdateDraft(string draftId, [FromBody] CreateDraftRequest request)
    {
        var sub = GetSub();
        if (sub is null) return Unauthorized(ApiResult<PostDetailDto>.Fail("未授权", "UNAUTHORIZED"));

        var draft = await _posts.Find(x => x.Id == draftId && x.State == "draft").FirstOrDefaultAsync();
        if (draft is null) return NotFound(ApiResult<PostDetailDto>.Fail("未找到", "NOT_FOUND"));
        if (!string.Equals(draft.AuthorSubId, sub, StringComparison.Ordinal))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResult<PostDetailDto>.Fail("无权操作", "FORBIDDEN"));

        var tagsResult = NormalizeTags(request.Tags);
        if (tagsResult.Error is not null)
            return BadRequest(ApiResult<PostDetailDto>.Fail(tagsResult.Error, tagsResult.Code));

        if (request.Title is not null && string.IsNullOrWhiteSpace(request.Title.Trim()))
            return BadRequest(ApiResult<PostDetailDto>.Fail("标题不能为空", "INVALID_INPUT"));

        var update = Builders<ForumPostRecord>.Update.Set(x => x.UpdatedAtUtc, ForumPostRecord.NextEditTime(draft.UpdatedAtUtc));
        if (request.Title is not null) update = update.Set(x => x.Title, request.Title.Trim());
        if (request.Body is not null)
        {
            var trimmed = request.Body.Trim();
            update = update.Set(x => x.Body, trimmed).Set(x => x.Excerpt, MakeExcerpt(trimmed));
        }
        if (request.BoardId is not null)
        {
            var resolved = ResolveBoard(request.BoardId);
            if (resolved is not null) update = update.Set(x => x.Board, resolved);
        }
        if (tagsResult.Tags is not null) update = update.Set(x => x.Tags, tagsResult.Tags);
        var updated = await _posts.FindOneAndUpdateAsync(OriginalDraft(draft), update,
            new FindOneAndUpdateOptions<ForumPostRecord> { ReturnDocument = ReturnDocument.After });
        if (updated is null)
            return Conflict(ApiResult<PostDetailDto>.Fail("草稿已变更，请刷新后核对", "CONTENT_CHANGED"));
        var names = await _authorNames.ResolveAsync(new[] { updated.AuthorSubId });
        return Ok(ApiResult<PostDetailDto>.Ok(ForumDtoMapping.MapDetail(updated, names)));
    }

    // DELETE api/forum/posts/drafts/{draftId}
    [HttpDelete("{draftId}")]
    public async Task<ActionResult<ApiResult<object>>> DeleteDraft(string draftId)
    {
        var sub = GetSub();
        if (sub is null) return Unauthorized(ApiResult<object>.Fail("未授权", "UNAUTHORIZED"));

        var draft = await _posts.Find(x => x.Id == draftId && x.State == "draft").FirstOrDefaultAsync();
        if (draft is null) return NotFound(ApiResult<object>.Fail("未找到", "NOT_FOUND"));
        if (!string.Equals(draft.AuthorSubId, sub, StringComparison.Ordinal))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResult<object>.Fail("无权操作", "FORBIDDEN"));

        if ((await _posts.DeleteOneAsync(OriginalDraft(draft))).DeletedCount == 0)
            return Conflict(ApiResult<object>.Fail("草稿已变更，请刷新后核对", "CONTENT_CHANGED"));
        return Ok(ApiResult<object>.Ok(new object()));
    }

    // POST api/forum/posts/drafts/{draftId}/publish
    [HttpPost("{draftId}/publish")]
    [BlockForumMuted]
    public async Task<ActionResult<ApiResult<PublishDraftResultDto>>> PublishDraft(string draftId)
    {
        var sub = GetSub();
        if (sub is null) return Unauthorized(ApiResult<PublishDraftResultDto>.Fail("未授权", "UNAUTHORIZED"));

        var draft = await _posts.Find(x => x.Id == draftId && x.State == "draft").FirstOrDefaultAsync();
        if (draft is null) return NotFound(ApiResult<PublishDraftResultDto>.Fail("未找到", "NOT_FOUND"));
        if (!string.Equals(draft.AuthorSubId, sub, StringComparison.Ordinal))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResult<PublishDraftResultDto>.Fail("无权操作", "FORBIDDEN"));

        if (string.IsNullOrWhiteSpace(draft.Title))
            return BadRequest(ApiResult<PublishDraftResultDto>.Fail("标题不能为空", "INVALID_INPUT"));
        if (string.IsNullOrWhiteSpace(draft.Body))
            return BadRequest(ApiResult<PublishDraftResultDto>.Fail("正文不能为空", "INVALID_INPUT"));

        var isAgent = IsAgentAccount();

        // Validate board
        var boardTitle = ResolveBoard(null, draft.Board);
        if (boardTitle is null)
            return BadRequest(ApiResult<PublishDraftResultDto>.Fail("无效的板块", "INVALID_BOARD_ID"));

        // Blocked word check — publish always rejects regardless of Handling (no local-only semantic for publish)
        if (!isAgent && _blockedWords.Evaluate(draft.Title, draft.Body) != BlockedWordEvaluation.Pass)
            return BadRequest(ApiResult<PublishDraftResultDto>.Fail("内容含有违禁词汇", "BLOCKED_CONTENT"));

        // Rate limit check — shares post create quota；新账号只收紧 sub 上限。
        var clientIp = GetClientIp();
        var isNewAccount = await _behaviorSignals.IsNewAccountAsync(sub, isAgent);
        if (await _postRateLimit.IsPostCreateRateLimitedAsync(sub, clientIp, isAgent, isNewAccount))
            return StatusCode(StatusCodes.Status429TooManyRequests,
                ApiResult<PublishDraftResultDto>.Fail("发帖过于频繁，请稍后再试", "RATE_LIMITED"));
        if (!isAgent && await _behaviorSignals.IsDuplicateContentAsync(sub, clientIp, draft.Body, isAgent))
            return StatusCode(StatusCodes.Status429TooManyRequests,
                ApiResult<PublishDraftResultDto>.Fail("请勿重复提交相同内容", "DUPLICATE_CONTENT_REJECTED"));

        // AI 版主阶段一：草稿发布等同于首次公开，判定在限流之后、落库之前。
        var prepared = await _moderation.PrepareEditAsync(new ModerationRequest(
            "post", draft.Id, draft.Id, boardTitle, sub, draft.Title, draft.Body));
        var moderation = prepared.Decision;
        var publishUpdate = Builders<ForumPostRecord>.Update
            .Set(x => x.State, moderation.State)
            .Set(x => x.Board, boardTitle);
        if (moderation.Verdict is not null)
            publishUpdate = publishUpdate
                .Set(x => x.ModerationFlag, moderation.Verdict.Verdict)
                .Set(x => x.ModerationConfidence, moderation.Verdict.Confidence);
        if (moderation.Reminder is not null)
            publishUpdate = publishUpdate.Set(x => x.Reminder, moderation.Reminder);
        if ((await _posts.UpdateOneAsync(OriginalDraft(draft), publishUpdate)).MatchedCount == 0)
            return Conflict(ApiResult<PublishDraftResultDto>.Fail("草稿已变更，请刷新后核对", "CONTENT_CHANGED"));

        // A losing publish must not enqueue the draft. Keep fail-open limited to this exact version.
        if (!await prepared.TryEnqueueAsync(_logger) && moderation.Reminder is null)
        {
            var restored = await _posts.UpdateOneAsync(x => x.Id == draftId && x.AuthorSubId == sub
                && x.State == moderation.State && x.UpdatedAtUtc == draft.UpdatedAtUtc,
                Builders<ForumPostRecord>.Update.Set(x => x.State, ForumContentStates.Published)
                    .Set(x => x.ModerationFlag, draft.ModerationFlag)
                    .Set(x => x.ModerationConfidence, draft.ModerationConfidence));
            if (restored.MatchedCount == 0)
                return Conflict(ApiResult<PublishDraftResultDto>.Fail("帖子已变更，请刷新后核对", "CONTENT_CHANGED"));
            moderation = ModerationDecision.Pass;
        }
        await _reminders.TryDeliverAsync(moderation.Reminder, draftId);

        // Tags UseCount +1 for published tags in registry
        if (draft.Tags?.Count > 0)
            await _tags.UpdateManyAsync(
                Builders<ForumTagRecord>.Filter.In(x => x.Name, draft.Tags),
                Builders<ForumTagRecord>.Update.Inc(x => x.UseCount, 1));

        await _postRateLimit.RecordSuccessfulPostCreateAsync(sub, clientIp, isAgent);
        await _behaviorSignals.RecordSuccessfulContentAsync(sub, clientIp, draft.Body, isAgent);

        return Ok(ApiResult<PublishDraftResultDto>.Ok(new PublishDraftResultDto { Id = draftId, State = moderation.State }));
    }

    private string? GetSub()
    {
        try { return User.GetUserId(); }
        catch (UnauthorizedAccessException) { return null; }
    }

    private string GetClientIp() => ForumRateLimitHttpHelpers.GetClientIp(HttpContext);

    private bool IsAgentAccount() => ForumRateLimitHttpHelpers.IsAgentAccount(HttpContext);

    private string? ResolveBoard(string? boardId, string? fallbackTitle = null)
    {
        if (!string.IsNullOrWhiteSpace(boardId))
        {
            var b = _boardOptions.Value.Boards.FirstOrDefault(x =>
                string.Equals(x.Id, boardId, StringComparison.OrdinalIgnoreCase));
            return b?.Title;
        }
        if (!string.IsNullOrWhiteSpace(fallbackTitle))
        {
            var b = _boardOptions.Value.Boards.FirstOrDefault(x =>
                string.Equals(x.Title, fallbackTitle, StringComparison.OrdinalIgnoreCase));
            return b?.Title;
        }
        return null;
    }

    private string DefaultBoard()
    {
        var g = _boardOptions.Value.Boards.FirstOrDefault(x =>
            x.Id.Equals("general", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(g?.Title)) return g.Title.Trim();
        var first = _boardOptions.Value.Boards.FirstOrDefault();
        return string.IsNullOrWhiteSpace(first?.Title) ? "综合" : first.Title.Trim();
    }

    private static string MakeExcerpt(string body, int maxLen = 200)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        var t = body.Trim().Replace('\r', ' ').Replace('\n', ' ');
        while (t.Contains("  ")) t = t.Replace("  ", " ");
        return t.Length <= maxLen ? t : t[..maxLen] + "…";
    }

    private static (List<string>? Tags, string? Error, string? Code) NormalizeTags(List<string>? tags)
    {
        if (tags is null || tags.Count == 0) return (null, null, null);
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in tags)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var t = raw.Trim();
            if (t.Length > 32) return (null, "单个标签过长", "INVALID_TAGS");
            if (!seen.Add(t)) continue;
            if (list.Count >= 10) return (null, "标签数量过多", "INVALID_TAGS");
            list.Add(t);
        }
        return (list, null, null);
    }
}

public class CreateDraftRequest
{
    public string? Title { get; set; }
    public string? Body { get; set; }
    public string? BoardId { get; set; }
    public List<string>? Tags { get; set; }
}

public class PublishDraftResultDto
{
    public string Id { get; set; } = "";
    public string State { get; set; } = "published";
}
