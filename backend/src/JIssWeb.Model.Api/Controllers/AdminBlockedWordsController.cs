using System.Text.RegularExpressions;
using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Options;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Authorization;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Controllers;

/// <summary>屏蔽词运营注册表管理端（Issue #29）：仅 admin 或 scope 覆盖全部板块的全局 moderator。</summary>
[ApiController]
[Route("api/forum/admin/blocked-words")]
[Authorize]
[RequireForumGlobalModerator]
public sealed class AdminBlockedWordsController : ControllerBase
{
    private const int MaxWordLength = 64;

    private readonly IMongoCollection<ForumBlockedWordRecord> _words;
    private readonly IForumBlockedWordFilter _filter;

    public AdminBlockedWordsController(
        IMongoClient mongoClient,
        IOptions<MongoSettings> mongoOptions,
        IForumBlockedWordFilter filter)
    {
        _words = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName)
            .GetCollection<ForumBlockedWordRecord>(ForumMongoSetup.BlockedWordsCollectionName);
        _filter = filter;
    }

    private string? TryGetSub()
    {
        try { return User.GetUserId(); }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static bool TryNormalizeWord(string? input, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(input))
            return false;
        var trimmed = input.Trim().ToLowerInvariant();
        if (trimmed.Length > MaxWordLength)
            return false;
        normalized = trimmed;
        return true;
    }

    private static ForumBlockedWordDto ToDto(ForumBlockedWordRecord record) => new()
    {
        Id = record.Id,
        Word = record.Word,
        CreatedBy = record.CreatedBy,
        CreatedAtUtc = record.CreatedAtUtc,
        IsEnabled = record.IsEnabled,
        UpdatedBy = record.UpdatedBy,
        UpdatedAtUtc = record.UpdatedAtUtc,
    };

    // GET /api/forum/admin/blocked-words?page=1&pageSize=20&q=&isEnabled=true
    [HttpGet]
    public async Task<ActionResult<ApiResult<PagedBlockedWordsDto>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? q = null,
        [FromQuery] bool? isEnabled = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 1;
        if (pageSize > 50) pageSize = 50;

        var filters = new List<FilterDefinition<ForumBlockedWordRecord>>();
        if (isEnabled.HasValue)
            filters.Add(Builders<ForumBlockedWordRecord>.Filter.Eq(x => x.IsEnabled, isEnabled.Value));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var rx = new BsonRegularExpression(Regex.Escape(q.Trim()), "i");
            filters.Add(Builders<ForumBlockedWordRecord>.Filter.Regex(x => x.Word, rx));
        }
        var filter = filters.Count > 0
            ? Builders<ForumBlockedWordRecord>.Filter.And(filters)
            : Builders<ForumBlockedWordRecord>.Filter.Empty;

        var totalCount = (int)await _words.CountDocumentsAsync(filter);
        var items = await _words.Find(filter)
            .SortByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync();

        return Ok(ApiResult<PagedBlockedWordsDto>.Ok(new PagedBlockedWordsDto
        {
            Items = items.Select(ToDto).ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        }));
    }

    // POST /api/forum/admin/blocked-words
    [HttpPost]
    public async Task<ActionResult<ApiResult<ForumBlockedWordDto>>> Create([FromBody] CreateBlockedWordRequest request)
    {
        var sub = TryGetSub();
        if (sub is null)
            return Unauthorized(ApiResult<ForumBlockedWordDto>.Fail("未授权", "UNAUTHORIZED"));
        if (request is null || !TryNormalizeWord(request.Word, out var normalized))
            return BadRequest(ApiResult<ForumBlockedWordDto>.Fail("屏蔽词不能为空且不超过 64 字符", "INVALID_BLOCKED_WORD"));

        var record = new ForumBlockedWordRecord
        {
            Id = ObjectId.GenerateNewId().ToString(),
            Word = normalized,
            CreatedBy = sub,
            CreatedAtUtc = DateTime.UtcNow,
            IsEnabled = true,
        };
        try
        {
            await _words.InsertOneAsync(record);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return Conflict(ApiResult<ForumBlockedWordDto>.Fail("屏蔽词已存在", "BLOCKED_WORD_CONFLICT"));
        }

        _filter.InvalidateCache();
        return Ok(ApiResult<ForumBlockedWordDto>.Ok(ToDto(record)));
    }

    // PATCH /api/forum/admin/blocked-words/{id}
    [HttpPatch("{id}")]
    public async Task<ActionResult<ApiResult<ForumBlockedWordDto>>> Update(string id, [FromBody] UpdateBlockedWordRequest request)
    {
        var sub = TryGetSub();
        if (sub is null)
            return Unauthorized(ApiResult<ForumBlockedWordDto>.Fail("未授权", "UNAUTHORIZED"));

        var existing = await _words.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (existing is null)
            return NotFound(ApiResult<ForumBlockedWordDto>.Fail("屏蔽词不存在", "BLOCKED_WORD_NOT_FOUND"));
        if (request is null)
            return BadRequest(ApiResult<ForumBlockedWordDto>.Fail("未提供任何修改字段", "NO_FIELDS_TO_UPDATE"));

        var updates = new List<UpdateDefinition<ForumBlockedWordRecord>>();
        if (request.Word is not null)
        {
            if (!TryNormalizeWord(request.Word, out var normalized))
                return BadRequest(ApiResult<ForumBlockedWordDto>.Fail("屏蔽词不能为空且不超过 64 字符", "INVALID_BLOCKED_WORD"));
            updates.Add(Builders<ForumBlockedWordRecord>.Update.Set(x => x.Word, normalized));
        }
        if (request.IsEnabled.HasValue)
            updates.Add(Builders<ForumBlockedWordRecord>.Update.Set(x => x.IsEnabled, request.IsEnabled.Value));
        if (updates.Count == 0)
            return BadRequest(ApiResult<ForumBlockedWordDto>.Fail("未提供任何修改字段", "NO_FIELDS_TO_UPDATE"));

        updates.Add(Builders<ForumBlockedWordRecord>.Update.Set(x => x.UpdatedAtUtc, DateTime.UtcNow));
        updates.Add(Builders<ForumBlockedWordRecord>.Update.Set(x => x.UpdatedBy, sub));
        try
        {
            await _words.UpdateOneAsync(x => x.Id == id, Builders<ForumBlockedWordRecord>.Update.Combine(updates));
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return Conflict(ApiResult<ForumBlockedWordDto>.Fail("屏蔽词已存在", "BLOCKED_WORD_CONFLICT"));
        }

        _filter.InvalidateCache();
        var updated = await _words.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (updated is null)
            return NotFound(ApiResult<ForumBlockedWordDto>.Fail("屏蔽词不存在", "BLOCKED_WORD_NOT_FOUND"));
        return Ok(ApiResult<ForumBlockedWordDto>.Ok(ToDto(updated)));
    }

    // DELETE /api/forum/admin/blocked-words/{id}
    [HttpDelete("{id}")]
    public async Task<ActionResult<ApiResult<object>>> Delete(string id)
    {
        var sub = TryGetSub();
        if (sub is null)
            return Unauthorized(ApiResult<object>.Fail("未授权", "UNAUTHORIZED"));
        var deleted = await _words.DeleteOneAsync(x => x.Id == id);
        if (deleted.DeletedCount == 0)
            return NotFound(ApiResult<object>.Fail("屏蔽词不存在", "BLOCKED_WORD_NOT_FOUND"));
        _filter.InvalidateCache();
        return Ok(ApiResult<object>.Ok(new { deleted = true }));
    }
}

public sealed class ForumBlockedWordDto
{
    public string Id { get; set; } = "";
    public string Word { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public bool IsEnabled { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

public sealed class PagedBlockedWordsDto
{
    public List<ForumBlockedWordDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public sealed class CreateBlockedWordRequest
{
    public string Word { get; set; } = "";
}

public sealed class UpdateBlockedWordRequest
{
    public string? Word { get; set; }
    public bool? IsEnabled { get; set; }
}
