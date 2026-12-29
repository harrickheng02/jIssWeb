using JIssWeb.Common;
using JIssWeb.Common.Options;
using JIssWeb.Infrastructure;
using JIssWeb.Model.Api.Services;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Controllers;

[ApiController]
[Route("api/forum/announcements")]
public class ForumAnnouncementsController : ControllerBase
{
    private readonly IMongoDatabase _db;
    private readonly IMongoCollection<ForumAnnouncementRecord> _announcements;

    public ForumAnnouncementsController(IMongoClient mongoClient, IOptions<MongoSettings> mongoOptions)
    {
        _db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _announcements = _db.GetCollection<ForumAnnouncementRecord>(ForumMongoSetup.AnnouncementsCollectionName);
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResult<List<ForumAnnouncementItemDto>>>> List([FromQuery] int limit = 5)
    {
        if (limit < 1 || limit > 50)
            return BadRequest(ApiResult<List<ForumAnnouncementItemDto>>.Fail("分页参数无效", "INVALID_PAGINATION"));

        Response.Headers.CacheControl = "public, max-age=60";

        var items = await _announcements.Find(FilterDefinition<ForumAnnouncementRecord>.Empty)
            .SortByDescending(x => x.Pinned)
            .ThenByDescending(x => x.PublishedAtUtc)
            .ThenBy(x => x.Id)
            .Limit(limit)
            .ToListAsync(HttpContext.RequestAborted);

        if ((items.Count < limit || !items[^1].Pinned) && await LatestRecapAsync(HttpContext.RequestAborted) is { } recap)
        {
            items.Add(recap);
            items = items.OrderByDescending(x => x.Pinned).ThenByDescending(x => x.PublishedAtUtc)
                .ThenBy(x => x.Id, StringComparer.Ordinal).Take(limit).ToList();
        }

        var dtos = items.Select(a => new ForumAnnouncementItemDto
        {
            Id = a.Id,
            Title = a.Title,
            Summary = a.Summary,
            LinkUrl = a.LinkUrl,
            PublishedAtUtc = a.PublishedAtUtc,
            Pinned = a.Pinned,
        }).ToList();

        return Ok(ApiResult<List<ForumAnnouncementItemDto>>.Ok(dtos));
    }

    // 这条只读入口不写公告表。旧周补发后仍显示最新归属周，原有置顶与奖章公告不变。
    private async Task<ForumAnnouncementRecord?> LatestRecapAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        using var lookup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lookup.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            var releases = new PublishedArenaWeeks(_db, now.UtcDateTime, ArenaWeekKeys.For(now));
            var issue = await releases.FindAsync(null, lookup.Token);
            if (issue is null) return null;
            return new ForumAnnouncementRecord
            {
                Id = "arena-weekly-" + issue.Week,
                Title = $"图灵场周报 · {issue.Week} 当周",
                Summary = "本期已公布，阅读 AI 自白帖或登录查看自己的战绩。",
                LinkUrl = "/arena/weekly?week=" + issue.Week,
                PublishedAtUtc = issue.PublishedAtUtc,
            };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is MongoException or TimeoutException or OperationCanceledException)
        {
            // 补充的周报查询不可用时，仍返回已读取的论坛公告。
            return null;
        }
    }
}
