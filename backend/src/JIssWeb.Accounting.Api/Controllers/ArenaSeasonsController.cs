using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Services;
using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JIssWeb.Accounting.Api.Controllers;

[ApiController]
[Route("api/accounting/points/seasons")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ArenaSeasonsController(ArenaSeasonService service) : ControllerBase
{
    /// <summary>月赛季与季度结算单。榜单只含同分人数，个人数据仅限本次登录主体。</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] string? period, CancellationToken ct)
    {
        var caller = User.GetUserId();
        if (Request.Query.Count > 0 && (Request.Query.Count != 1 || Request.Query["period"].Count != 1 || period is null))
            return InvalidPeriod();

        var statement = await service.ReadAsync(caller, period, ct);
        if (statement is null) return InvalidPeriod();
        return Ok(ApiResult<ArenaSeasonStatement>.Ok(statement));
    }

    private BadRequestObjectResult InvalidPeriod() =>
        BadRequest(ApiResult.Fail("请选择已经开始的月份或季度", "INVALID_SEASON"));
}
