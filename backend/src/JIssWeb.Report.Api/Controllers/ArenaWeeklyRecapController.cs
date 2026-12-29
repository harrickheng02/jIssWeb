using System.Globalization;
using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Security;
using JIssWeb.Infrastructure;
using JIssWeb.Report.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JIssWeb.Report.Api.Controllers;

[ApiController, Route("api/report/arena/weekly")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ArenaWeeklyRecapController(ArenaWeeklyRecapService service) : ControllerBase
{
    [AllowAnonymous, HttpGet]
    public async Task<ActionResult<ApiResult<WeeklyRecap>>> Get(CancellationToken ct)
    {
        var query = Request.Query;
        var page = 1;
        string? week = null;
        if (query.Count != 0)
        {
            week = ReadWeek();
            if (week is null || query.Count > 2) return InvalidQuery();
            if (query.Count == 2)
            {
                var value = query["page"];
                if (value.Count != 1 || !int.TryParse(value[0], NumberStyles.None, CultureInfo.InvariantCulture, out page)
                    || page < 1 || page > int.MaxValue / ArenaWeeklyRecapService.PageSize
                    || page.ToString(CultureInfo.InvariantCulture) != value[0]) return InvalidQuery();
            }
        }
        var result = await service.PublicAsync(week, page, ct);
        return result is null ? Unavailable() : Ok(ApiResult<WeeklyRecap>.Ok(result));
    }

    [Authorize(Policy = AccountTypeClaim.HumanPolicy), HttpGet("me")]
    public async Task<ActionResult<ApiResult<MyWeeklyResults>>> Me(CancellationToken ct)
    {
        if (Request.Query.Count != 1 || ReadWeek() is not { } week) return InvalidQuery();
        var result = await service.MineAsync(week, User.GetUserId(), ct);
        return result is null ? Unavailable() : Ok(ApiResult<MyWeeklyResults>.Ok(result));
    }

    private string? ReadWeek()
    {
        var value = Request.Query["week"];
        return value.Count == 1 && PublishedArenaWeeks.IsMonday(value[0]) ? value[0] : null;
    }

    private BadRequestObjectResult InvalidQuery() => BadRequest(ApiResult.Fail("请核对周一日期和查询参数", "INVALID_WEEK_QUERY"));
    private NotFoundObjectResult Unavailable() => NotFound(ApiResult.Fail("该期战报暂不可用", "WEEK_NOT_AVAILABLE"));
}
