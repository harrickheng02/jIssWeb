using JIssWeb.Model.Api.Middleware;

namespace JIssWeb.Model.Api.Services;

/// <summary>普通发帖和公开质询使用同一组发帖额度和正文查重规则。仅在入库后记账。</summary>
internal sealed class ForumPostSubmission(
    HttpContext context, string authorId, string body,
    IForumPostRateLimitService limits, IForumBehaviorSignalService signals)
{
    private readonly string _ip = ForumRateLimitHttpHelpers.GetClientIp(context);
    private readonly bool _agent = ForumRateLimitHttpHelpers.IsAgentAccount(context);

    internal async Task<(string Message, string Code)?> CheckAsync()
    {
        var isNew = await signals.IsNewAccountAsync(authorId, _agent);
        if (await limits.IsPostCreateRateLimitedAsync(authorId, _ip, _agent, isNew))
            return ("请求过于频繁", "RATE_LIMITED");
        if (!_agent && await signals.IsDuplicateContentAsync(authorId, _ip, body, _agent))
            return ("请勿重复提交相同内容", "DUPLICATE_CONTENT_REJECTED");
        return null;
    }

    internal async Task RecordAsync()
    {
        await limits.RecordSuccessfulPostCreateAsync(authorId, _ip, _agent);
        await signals.RecordSuccessfulContentAsync(authorId, _ip, body.Trim(), _agent);
    }
}
