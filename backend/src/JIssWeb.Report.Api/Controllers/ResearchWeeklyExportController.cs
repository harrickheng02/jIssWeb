using System.Globalization;
using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Security;
using JIssWeb.Report.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JIssWeb.Report.Api.Controllers;

[ApiController, Route("api/report/research")]
[Authorize(Policy = AccountTypeClaim.HumanPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ResearchWeeklyExportController(ResearchWeeklyExportService service, TimeProvider clock) : ControllerBase
{
    [HttpGet("weekly.csv")]
    public async Task<IActionResult> Download(CancellationToken ct)
    {
        var sub = User.GetUserId();
        var now = clock.GetUtcNow();
        var grant = await service.ApprovalAsync(sub, now.UtcDateTime, ct);
        if (grant is null) return Forbid();

        var monday = DateOnly.ParseExact(ArenaDashboardSchedule.For(now), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var from = monday.AddDays(-12 * 7);
        var to = monday.AddDays(-7);
        if (Request.Query.Count != 0 &&
            (Request.Query.Count != 2 || !TryMonday("from", out from) || !TryMonday("to", out to)
             || from > to || to >= monday || to.DayNumber - from.DayNumber > 51 * 7))
            return BadRequest(ApiResult.Fail("请提供起止周的周一日期，可选 1 至 52 个已结束的自然周", "INVALID_WEEK_RANGE"));

        var file = await service.ExportAsync(from, to, now.UtcDateTime, ct);
        // 输出前再次核对同一份申请，避免较慢的查询在撤权或重新申请后继续交付。
        if (await service.ApprovalAsync(sub, clock.GetUtcNow().UtcDateTime, ct) != grant) return Forbid();

        Response.Headers.XContentTypeOptions = "nosniff";
        return File(file, "text/csv; charset=utf-8", FormattableString.Invariant($"arena-weekly-{from:yyyyMMdd}-{to:yyyyMMdd}.csv"));
    }

    private bool TryMonday(string key, out DateOnly day)
    {
        day = default;
        var values = Request.Query[key];
        return values.Count == 1 && DateOnly.TryParseExact(values[0], "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out day) && day.DayOfWeek == DayOfWeek.Monday;
    }
}
