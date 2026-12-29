using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Model.Api.Authorization;
using JIssWeb.Model.Api.Middleware;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JIssWeb.Model.Api.Controllers;

/// <summary>
/// 图灵场技能「效果」端点（论坛域，#35）。购买/扣费在 Accounting.Api。
/// 行为扫描与公开质询都要求调用者持有对应未核销技能，否则 403（SKILL_NOT_OWNED）。
/// 响应严守隐私红线：行为扫描只返回词云（无 targetUserId）；公开质询只返回生成的帖子编号与状态。
/// </summary>
[ApiController]
[Route("api/arena/skills")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ArenaSkillsController(
    ArenaSkillEffectsService skills,
    IForumBlockedWordFilter blockedWords,
    IForumPostRateLimitService limits,
    IForumBehaviorSignalService signals) : ControllerBase
{
    private ObjectResult NotOwned(string name) => StatusCode(StatusCodes.Status403Forbidden,
        ApiResult<object>.Fail($"未持有{name}技能", "SKILL_NOT_OWNED"));

    // 新客户端用请求体提交，避免用户标识出现在 URL，兼容原先的 GET 入口。
    [HttpPost("behavior-scan")]
    public Task<IActionResult> Scan([FromBody] BehaviorScanRequest request)
        => BehaviorScan(request.TargetUserId);

    [HttpGet("behavior-scan")]
    public async Task<IActionResult> BehaviorScan([FromQuery] string? targetUserId)
    {
        var caller = User.GetUserId();
        var target = targetUserId?.Trim();
        if (string.IsNullOrWhiteSpace(target) || target == caller)
            return BadRequest(ApiResult<object>.Fail("无效的目标用户", "INVALID_TARGET"));

        const string skill = DetectiveSkillCatalog.BehaviorScan;
        var ct = HttpContext.RequestAborted;
        if (!await skills.HasUnconsumedSkillAsync(caller, skill, ct)) return NotOwned("行为扫描");
        var cloud = await skills.BehaviorScanAsync(target, ct);
        // 查询失败不扣次数，只有真正领取到一份库存的请求可以拿到结果。
        if (await skills.ConsumeSkillAsync(caller, skill, ct) is null) return NotOwned("行为扫描");
        return Ok(ApiResult<List<WordCloudItem>>.Ok(cloud));
    }

    [HttpGet("inquiries")]
    public async Task<IActionResult> Inquiries(
        [FromQuery] string scope = "active", [FromQuery] string? after = null, [FromQuery] int size = 10)
    {
        var page = await skills.ReceivedInquiriesAsync(User.GetUserId(), scope, after, size, HttpContext.RequestAborted);
        return page is null
            ? BadRequest(ApiResult<MyInquiryPage>.Fail("分类或分页参数无效，请重新加载质询。", "INVALID_INQUIRY_PAGE"))
            : Ok(ApiResult<MyInquiryPage>.Ok(page));
    }

    [HttpPost("public-inquiry")]
    [BlockForumMuted]
    public async Task<IActionResult> PublicInquiry([FromBody] PublicInquiryRequest req)
    {
        var caller = User.GetUserId();
        var target = req.TargetUserId?.Trim();
        var question = req.Question?.Trim();
        if (string.IsNullOrWhiteSpace(target) || target == caller)
            return BadRequest(ApiResult<object>.Fail("无效的目标用户", "INVALID_TARGET"));
        if (string.IsNullOrWhiteSpace(question))
            return BadRequest(ApiResult<object>.Fail("质询内容不能为空", "INVALID_INPUT"));

        if (!await skills.HasUnconsumedSkillAsync(caller, DetectiveSkillCatalog.PublicInquiry, HttpContext.RequestAborted))
            return NotOwned("公开质询");
        // 公开质询无法仅保存在本机。被拦截时不创建任务，也不消耗库存。
        if (!ForumRateLimitHttpHelpers.IsAgentAccount(HttpContext)
            && blockedWords.Evaluate(ArenaSkillEffectsService.InquiryTitle, question) != BlockedWordEvaluation.Pass)
            return BadRequest(ApiResult<object>.Fail("请修改质询内容后再发布", "BLOCKED_CONTENT"));
        var submission = new ForumPostSubmission(HttpContext, caller, question, limits, signals);
        if (await submission.CheckAsync() is { } error)
            return StatusCode(StatusCodes.Status429TooManyRequests, ApiResult<object>.Fail(error.Message, error.Code));

        var post = await skills.PublicInquiryAsync(caller, target, question, HttpContext.RequestAborted);
        if (post is null) return NotOwned("公开质询");
        await submission.RecordAsync();
        return Ok(ApiResult<PublicInquiryResponse>.Ok(post));
    }
}
