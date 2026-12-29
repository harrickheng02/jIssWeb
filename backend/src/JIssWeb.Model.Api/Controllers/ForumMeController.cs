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
[Route("api/forum/me")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ForumMeController : ControllerBase
{
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly IMongoCollection<ForumReplyRecord> _replies;
    private readonly ForumAuthorDisplayResolver _authorNames;
    private readonly ForumEngagementService _engagement;

    public ForumMeController(
        IMongoClient mongoClient,
        IOptions<MongoSettings> mongoOptions,
        ForumAuthorDisplayResolver authorNames,
        ForumEngagementService engagement)
    {
        var db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _replies = db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
        _authorNames = authorNames;
        _engagement = engagement;
    }

    private static bool ValidPage(int page, int pageSize) =>
        page >= 1 && pageSize is >= 1 and <= 50 && ((long)page - 1) * pageSize <= int.MaxValue;

    private string[]? AuthorStates(string state)
    {
        // 缺省参数才取全部。拒绝模型绑定可能忽略的空值或重复值。
        var supplied = Request.Query[nameof(state)];
        if (supplied.Count > 1 || supplied.Count == 1 && string.IsNullOrWhiteSpace(supplied[0])) return null;
        return state switch
        {
            "all" => [ForumContentStates.Published, ForumContentStates.PendingReview],
            ForumContentStates.Published or ForumContentStates.PendingReview => [state],
            _ => null,
        };
    }

    [HttpGet("posts")]
    public async Task<ActionResult<ApiResult<PagedPostsDto>>> MyPosts(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string state = "all")
    {
        if (!ValidPage(page, pageSize))
            return BadRequest(ApiResult<PagedPostsDto>.Fail("分页参数无效", "INVALID_PAGINATION"));

        var states = AuthorStates(state);
        if (states is null)
            return BadRequest(ApiResult<PagedPostsDto>.Fail("内容状态无效", "INVALID_CONTENT_STATE"));

        string sub;
        try
        {
            sub = User.GetUserId();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized(ApiResult<PagedPostsDto>.Fail("未授权", "UNAUTHORIZED"));
        }

        // AI 版主阶段一：作者自己的待审内容在「我的帖子」里可见（带 pendingReview 标记）。
        var ct = HttpContext.RequestAborted;
        var filter = Builders<ForumPostRecord>.Filter.And(
            Builders<ForumPostRecord>.Filter.In(x => x.State, states),
            Builders<ForumPostRecord>.Filter.Eq(x => x.AuthorSubId, sub));
        var total = await _posts.CountDocumentsAsync(filter, cancellationToken: ct);
        var items = await _posts.Find(filter)
            .SortByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .Project<ForumPostRecord>(Builders<ForumPostRecord>.Projection.Exclude(p => p.Body))
            .ToListAsync(ct);

        var names = await _authorNames.ResolveAsync(items.Select(x => x.AuthorSubId));
        var dtos = items.Select(p => ForumDtoMapping.ToListItem(p, names)).ToList();
        if (dtos.Count > 0)
        {
            var ids = dtos.Select(x => x.Id).ToList();
            var (liked, fav) = await _engagement.GetEngagementSetsAsync(ids, sub);
            foreach (var d in dtos)
            {
                d.LikedByMe = liked.Contains(d.Id);
                d.FavoritedByMe = fav.Contains(d.Id);
            }
        }

        return Ok(ApiResult<PagedPostsDto>.Ok(new PagedPostsDto
        {
            Items = dtos,
            TotalCount = (int)total,
            Page = page,
            PageSize = pageSize,
        }));
    }

    [HttpGet("replies")]
    public async Task<ActionResult<ApiResult<PagedRepliesDto>>> MyReplies(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string state = "all")
    {
        if (!ValidPage(page, pageSize))
            return BadRequest(ApiResult<PagedRepliesDto>.Fail("分页参数无效", "INVALID_PAGINATION"));

        var states = AuthorStates(state);
        if (states is null)
            return BadRequest(ApiResult<PagedRepliesDto>.Fail("内容状态无效", "INVALID_CONTENT_STATE"));

        string sub;
        try
        {
            sub = User.GetUserId();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized(ApiResult<PagedRepliesDto>.Fail("未授权", "UNAUTHORIZED"));
        }

        // AI 版主阶段一：作者自己的待审回复在「我的回复」里可见（带 pendingReview 标记）。
        var ct = HttpContext.RequestAborted;
        var filter = Builders<ForumReplyRecord>.Filter.And(
            Builders<ForumReplyRecord>.Filter.In(x => x.State, states),
            Builders<ForumReplyRecord>.Filter.Eq(x => x.AuthorSubId, sub));
        var unreleased = await UnreleasedForumContent.PostIdsAsync(_posts, ct);
        if (unreleased.Count > 0)
            filter &= Builders<ForumReplyRecord>.Filter.Nin(x => x.PostId, unreleased);
        var total = await _replies.CountDocumentsAsync(filter, cancellationToken: ct);
        var items = await _replies.Find(filter)
            .SortByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(ct);

        var names = await _authorNames.ResolveAsync(items.Select(x => x.AuthorSubId));
        var dtos = items.Select(r => ForumDtoMapping.ToReplyDto(r, names)).ToList();
        if (dtos.Count > 0)
        {
            // 个人中心只提供公开或本人待审帖的标题，不因治理角色扩大显示范围。
            var ids = items.Select(r => r.PostId).Distinct().ToList();
            var posts = await _posts.Find(p => ids.Contains(p.Id) && (p.State == ForumContentStates.Published ||
                    p.State == ForumContentStates.PendingReview && p.AuthorSubId == sub))
                .Project(p => new { p.Id, p.Title }).ToListAsync(ct);
            var titles = posts.ToDictionary(p => p.Id, p => p.Title, StringComparer.Ordinal);
            foreach (var reply in dtos)
            {
                reply.PostAvailable = titles.TryGetValue(reply.PostId, out var title);
                reply.PostTitle = title;
            }
        }

        return Ok(ApiResult<PagedRepliesDto>.Ok(new PagedRepliesDto
        {
            Items = dtos,
            TotalCount = (int)total,
            Page = page,
            PageSize = pageSize,
        }));
    }

    [HttpGet("drafts")]
    public async Task<ActionResult<ApiResult<PagedPostsDto>>> MyDrafts(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        if (!ValidPage(page, pageSize))
            return BadRequest(ApiResult<PagedPostsDto>.Fail("分页参数无效", "INVALID_PAGINATION"));

        string sub;
        try { sub = User.GetUserId(); }
        catch (UnauthorizedAccessException)
        { return Unauthorized(ApiResult<PagedPostsDto>.Fail("未授权", "UNAUTHORIZED")); }

        var filter = Builders<ForumPostRecord>.Filter.And(
            Builders<ForumPostRecord>.Filter.Eq(x => x.State, "draft"),
            Builders<ForumPostRecord>.Filter.Eq(x => x.AuthorSubId, sub));

        var total = await _posts.CountDocumentsAsync(filter);
        var items = await _posts.Find(filter)
            .SortByDescending(x => x.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync();

        var names = await _authorNames.ResolveAsync(items.Select(x => x.AuthorSubId));
        var dtos = items.Select(p => ForumDtoMapping.ToListItem(p, names)).ToList();

        return Ok(ApiResult<PagedPostsDto>.Ok(new PagedPostsDto
        {
            Items = dtos,
            TotalCount = (int)total,
            Page = page,
            PageSize = pageSize,
        }));
    }

    [HttpGet("favorites")]
    public async Task<ActionResult<ApiResult<PagedPostsDto>>> MyFavorites(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        if (!ValidPage(page, pageSize))
            return BadRequest(ApiResult<PagedPostsDto>.Fail("分页参数无效", "INVALID_PAGINATION"));

        string sub;
        try
        {
            sub = User.GetUserId();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized(ApiResult<PagedPostsDto>.Fail("未授权", "UNAUTHORIZED"));
        }

        var ct = HttpContext.RequestAborted;
        var (items, totalCount) = await _engagement.ListFavoritePostsAsync(sub, page, pageSize, ct);
        var names = await _authorNames.ResolveAsync(items.Select(x => x.Post.AuthorSubId));
        var dtos = new List<PostListItemDto>(items.Count);
        if (items.Count > 0)
        {
            var liked = await _engagement.GetLikedAsync(items.Select(x => x.Post.Id).ToList(), sub, ct);
            foreach (var saved in items)
            {
                var dto = ForumDtoMapping.ToListItem(saved.Post, names);
                dto.LikedByMe = liked.Contains(dto.Id);
                dto.FavoritedByMe = true;
                dto.FavoritedAtUtc = saved.FavoritedAtUtc;
                dtos.Add(dto);
            }
        }

        return Ok(ApiResult<PagedPostsDto>.Ok(new PagedPostsDto
        {
            Items = dtos,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        }));
    }
}

public class PagedRepliesDto
{
    public List<ReplyDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}
