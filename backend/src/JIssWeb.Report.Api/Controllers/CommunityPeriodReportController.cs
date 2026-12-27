using System.Globalization;
using JIssWeb.Common;
using JIssWeb.Report.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JIssWeb.Report.Api.Controllers;

[ApiController, Route("api/report/community")]
[Authorize(Policy = AdminPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CommunityPeriodReportController(CommunityPeriodReportService service) : ControllerBase
{
    public const string AdminPolicy = "CommunityPeriodReportAdmin";
    private static readonly string[] UtcFormats =
    {
        "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.f'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.ff'Z'", "yyyy-MM-dd'T'HH:mm:ss.fff'Z'"
    };

    [HttpGet("posts")]
    public async Task<ActionResult<CommunityPostCounts[]>> Get(
        [FromQuery] string? fromUtc, [FromQuery] string? toUtc, CancellationToken ct)
    {
        if (!TryReadUtc(nameof(fromUtc), fromUtc, out var start) ||
            !TryReadUtc(nameof(toUtc), toUtc, out var end) ||
            end <= start || end - start > TimeSpan.FromDays(31))
            return BadRequest(ApiResult.Fail("请提供有效 UTC 起止时间，区间须大于零且不超过 31 天", "INVALID_REPORT_PERIOD"));

        return Ok(await service.CountAsync(start, end, ct));
    }

    private bool TryReadUtc(string key, string? value, out DateTime date)
    {
        date = default;
        return Request.Query[key].Count == 1 &&
            DateTime.TryParseExact(value, UtcFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out date);
    }
}
