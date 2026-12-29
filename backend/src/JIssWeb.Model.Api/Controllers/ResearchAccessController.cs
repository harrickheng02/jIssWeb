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
using MongoDB.Driver;
using static JIssWeb.Model.Api.Models.ResearchAccessRecord;

namespace JIssWeb.Model.Api.Controllers;

[ApiController, Authorize(Policy = AccountTypeClaim.HumanPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ResearchAccessController(IMongoClient client, IOptions<MongoSettings> mongo) : ControllerBase
{
    private readonly IMongoCollection<ResearchAccessRecord> _requests = client.GetDatabase(mongo.Value.DatabaseName)
        .GetCollection<ResearchAccessRecord>(ArenaMongoSetup.ResearchAccessCollectionName);

    [HttpGet("api/forum/research-access/me")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var sub = User.GetUserId();
        return Summary(await _requests.Find(r => r.UserId == sub).FirstOrDefaultAsync(ct));
    }

    [HttpPost("api/forum/research-access/request")]
    public async Task<IActionResult> Apply(CancellationToken ct)
    {
        var sub = User.GetUserId();
        var current = await _requests.Find(r => r.UserId == sub).FirstOrDefaultAsync(ct);
        if (current is { Status: not Revoked }) return Summary(current);

        var fresh = new ResearchAccessRecord { UserId = sub };
        if (current is null)
        {
            try
            {
                await _requests.InsertOneAsync(fresh, cancellationToken: ct);
                return Summary(fresh);
            }
            catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                // 来自另一个标签页的首次申请已写入，复用其申请编号。
            }
        }
        else
        {
            var replaced = await _requests.ReplaceOneAsync(r => r.UserId == sub && r.Status == Revoked
                && r.RequestId == current.RequestId, fresh, cancellationToken: ct);
            if (replaced.MatchedCount == 1) return Summary(fresh);
        }
        return await Me(ct);
    }

    [RequireForumAdmin, HttpGet("api/forum/admin/research-access")]
    public async Task<IActionResult> List([FromServices] ForumAuthorDisplayResolver names,
        [FromQuery] string status = Pending, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? requestId = null, CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 50 || ((long)page - 1) * pageSize > int.MaxValue)
            return BadRequest(ApiResult.Fail("分页参数无效", "INVALID_PAGINATION"));
        var query = Request.Query[nameof(status)];
        if (query.Count > 1 || query.Count == 1 && string.IsNullOrWhiteSpace(query[0])
            || status is not (Pending or Approved or Revoked))
            return BadRequest(ApiResult.Fail("申请状态无效", "INVALID_STATUS"));

        var filter = Builders<ResearchAccessRecord>.Filter.Eq(r => r.Status, status);
        if (Request.Query.TryGetValue(nameof(requestId), out var ids))
        {
            if (ids.Count != 1 || requestId is not { Length: 32 } || !Guid.TryParseExact(requestId, "N", out var id))
                return BadRequest(ApiResult.Fail("请提供完整的 32 位申请编号", "INVALID_REQUEST_ID"));
            var reference = id.ToString("N");
            filter &= Builders<ResearchAccessRecord>.Filter.Eq(r => r.RequestId, reference);
        }
        var totalCount = await _requests.CountDocumentsAsync(filter, cancellationToken: ct);
        var rows = await _requests.Find(filter).SortByDescending(r => r.RequestedAtUtc).ThenByDescending(r => r.RequestId)
            .Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(ct);
        var displayNames = await names.ResolveAsync(rows.Select(r => r.UserId), ct);
        var items = rows.Select(r => new
        {
            r.RequestId, r.Status, r.RequestedAtUtc, DecidedAtUtc = r.RevokedAtUtc ?? r.ApprovedAtUtc,
            DisplayName = displayNames[r.UserId],
        });
        return Ok(ApiResult.Ok(new { items, page, pageSize, totalCount }));
    }

    [RequireForumAdmin, HttpPost("api/forum/admin/research-access/{requestId}/approve")]
    public Task<IActionResult> Approve(string requestId, Decision input, CancellationToken ct)
        => DecideAsync(requestId, input.ExpectedStatus, Approved, ct);

    [RequireForumAdmin, HttpPost("api/forum/admin/research-access/{requestId}/revoke")]
    public Task<IActionResult> Revoke(string requestId, Decision input, CancellationToken ct)
        => DecideAsync(requestId, input.ExpectedStatus, Revoked, ct);

    private async Task<IActionResult> DecideAsync(string id, string? expected, string next, CancellationToken ct)
    {
        if (expected is not (Pending or Approved) || next == Approved && expected != Pending)
            return BadRequest(ApiResult.Fail("请核对申请状态", "INVALID_STATUS"));

        var actor = User.GetUserId();
        var now = DateTime.UtcNow;
        var change = Builders<ResearchAccessRecord>.Update.Set(r => r.Status, next);
        change = next == Approved
            ? change.Set(r => r.ApprovedAtUtc, now).Set(r => r.ApprovedBy, actor)
            : change.Set(r => r.RevokedAtUtc, now).Set(r => r.RevokedBy, actor);
        var result = await _requests.UpdateOneAsync(r => r.RequestId == id && r.Status == expected, change, cancellationToken: ct);
        if (result.ModifiedCount == 0)
            return Conflict(ApiResult.Fail("申请状态已变化，请刷新后核对", "RESEARCH_ACCESS_CHANGED"));
        return Ok(ApiResult.Ok(new { requestId = id, status = next }));
    }

    private OkObjectResult Summary(ResearchAccessRecord? r) => Ok(ApiResult.Ok(new
    {
        Status = r?.Status ?? "none", RequestId = r?.RequestId, RequestedAtUtc = r?.RequestedAtUtc, DecidedAtUtc = r?.RevokedAtUtc ?? r?.ApprovedAtUtc,
    }));

    public sealed record Decision(string? ExpectedStatus);
}
