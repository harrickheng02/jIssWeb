using JIssWeb.Accounting.Api.Services;
using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JIssWeb.Accounting.Api.Controllers;

[ApiController]
[Route("api/accounting/skills")]
public class SkillsController : ControllerBase
{
    private readonly ArenaSkillService _skillService;

    public SkillsController(ArenaSkillService skillService)
    {
        _skillService = skillService;
    }

    /// <summary>
    /// 技能目录（公开）。
    /// </summary>
    [HttpGet("catalog")]
    [AllowAnonymous]
    public IActionResult Catalog()
        => Ok(ApiResult<List<SkillCatalogItem>>.Ok(_skillService.Catalog().ToList()));

    [HttpGet("me")]
    [Authorize]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Me()
        => Ok(ApiResult<SkillShopSnapshot>.Ok(
            await _skillService.GetShopAsync(User.GetUserId(), HttpContext.RequestAborted)));

    [HttpGet("orders")]
    [Authorize]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Orders([FromQuery] string? before = null, [FromQuery] int size = 10)
    {
        var page = await _skillService.GetOrdersAsync(User.GetUserId(), before, size, HttpContext.RequestAborted);
        return page is null
            ? BadRequest(ApiResult<object>.Fail("分页参数无效，请重新加载购买记录", "INVALID_PAGINATION"))
            : Ok(ApiResult<SkillOrderPage>.Ok(page));
    }

    [HttpGet("orders/{orderId}")]
    [Authorize]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Order(string orderId)
    {
        var order = await _skillService.GetOrderAsync(User.GetUserId(), orderId, HttpContext.RequestAborted);
        return order is null
            ? NotFound(ApiResult<object>.Fail("暂未查到该订单", "ORDER_NOT_FOUND"))
            : Ok(ApiResult<SkillOrder>.Ok(order));
    }

    /// <summary>
    /// 购买技能（本人）。扣费 + 库存登记；余额不足或 skillId 非法时拒绝。
    /// </summary>
    [HttpPost("purchase")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Authorize]
    public async Task<IActionResult> Purchase([FromBody] SkillPurchaseRequest req)
    {
        var userId = User.GetUserId();
        var result = await _skillService.PurchaseAsync(userId, req.SkillId, HttpContext.RequestAborted, req.OrderId);
        if (!result.Success)
            return Ok(result.Error switch
            {
                "insufficient_balance" => ApiResult<object>.Fail("积分不足", "INSUFFICIENT_BALANCE"),
                "order_pending" => ApiResult<object>.Fail("请核对订单，暂勿重复购买", "ORDER_PENDING"),
                "invalid_order_id" => ApiResult<object>.Fail("订单号无效", "INVALID_ORDER_ID"),
                "order_skill_mismatch" => ApiResult<object>.Fail("订单已有其他技能，请核对购买记录", "ORDER_SKILL_MISMATCH"),
                "invalid_skill" => ApiResult<object>.Fail("该技能不存在", "INVALID_SKILL"),
                _ => ApiResult<object>.Fail("购买失败", "PURCHASE_FAILED"),
            });
        return Ok(ApiResult<object>.Ok(result.Order!));
    }
}

public record SkillPurchaseRequest(string SkillId, string? OrderId = null);
