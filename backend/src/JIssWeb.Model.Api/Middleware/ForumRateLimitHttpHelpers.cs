using JIssWeb.Common.Security;

namespace JIssWeb.Model.Api.Middleware;

internal static class ForumRateLimitHttpHelpers
{
    internal static bool IsAgentAccount(HttpContext context) =>
        string.Equals(
            context.User.FindFirst(AccountTypeClaim.Name)?.Value,
            AccountTypeClaim.Agent,
            StringComparison.OrdinalIgnoreCase);

    internal static string GetClientIp(HttpContext context)
    {
        // 只读连接对端地址。仅当显式启用 Forum:ClientIp:TrustForwardedHeaders 时，
        // ForwardedHeaders 中间件才会按 ForwardLimit=1 把可信代理追加的最右一跳规范化到 RemoteIpAddress；
        // 绝不直接读取客户端可预置的 X-Forwarded-For 第一段。
        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    internal static string? TryGetAuthenticatedSub(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true)
            return null;
        try
        {
            return context.User.FindFirst("sub")?.Value?.Trim();
        }
        catch
        {
            return null;
        }
    }
}
