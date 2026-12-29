using System.Text.Json.Serialization;
using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/forum/me/reports")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class MyForumReportsController(IMongoClient mongo, IOptions<MongoSettings> settings) : ControllerBase
{
    private readonly ReporterHistory _history = new(mongo.GetDatabase(settings.Value.DatabaseName));

    [HttpGet]
    public async Task<ActionResult<ApiResult<MyReportPage>>> List([FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, [FromQuery] string status = "all", CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 50 || ((long)page - 1) * pageSize > int.MaxValue ||
            Ambiguous(nameof(page)) || Ambiguous(nameof(pageSize)))
            return BadRequest(ApiResult<MyReportPage>.Fail("分页参数无效", "INVALID_PAGINATION"));
        if (Ambiguous(nameof(status)) || !ReporterHistory.IsStage(status))
            return BadRequest(ApiResult<MyReportPage>.Fail("举报状态无效", "INVALID_STATUS"));

        string sub;
        try { sub = User.GetUserId(); }
        catch (UnauthorizedAccessException) { return Unauthorized(ApiResult<MyReportPage>.Fail("未授权", "UNAUTHORIZED")); }

        var (rows, counts) = await _history.ListAsync(sub, status, page, pageSize, ct);
        var items = rows.Select(Map).ToList();
        return Ok(ApiResult<MyReportPage>.Ok(new MyReportPage(items, counts[status], page, pageSize, counts)));
    }

    [HttpGet("{reportId}")]
    public async Task<ActionResult<ApiResult<MyReportItem>>> Detail(string reportId, CancellationToken ct)
    {
        string sub;
        try { sub = User.GetUserId(); }
        catch (UnauthorizedAccessException) { return Unauthorized(ApiResult<MyReportItem>.Fail("未授权", "UNAUTHORIZED")); }

        var row = await _history.FindAsync(sub, reportId, ct, includeReason: true);
        if (row is null)
            return NotFound(ApiResult<MyReportItem>.Fail("举报记录不可用", "REPORT_NOT_FOUND"));

        return Ok(ApiResult<MyReportItem>.Ok(Map(row)));
    }

    private bool Ambiguous(string name) => Request.Query.TryGetValue(name, out var values)
        && (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]));

    private static MyReportItem Map(ReporterHistory.Entry entry)
    {
        var (row, link) = entry;
        var status = ForumReportStatuses.Canonical(row.Status);
        var pending = status == ForumReportStatuses.Pending;
        if (pending && row.AcknowledgedAtUtc.HasValue) status = "processing";
        return new MyReportItem(row.Id, row.TargetType, status, row.CreatedAtUtc, row.AcknowledgedAtUtc,
            pending ? null : row.HandledAtUtc, link?.PostId, link?.Title,
            link is not null && row.TargetType == "reply" ? row.TargetId : null, row.Reason);
    }
}

public sealed record MyReportPage(List<MyReportItem> Items, int TotalCount, int Page, int PageSize,
    Dictionary<string, int> Counts);

public sealed record MyReportItem(string Id, string TargetType, string Status, DateTime CreatedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? AcknowledgedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? HandledAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PostId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PostTitle,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReplyId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason);
