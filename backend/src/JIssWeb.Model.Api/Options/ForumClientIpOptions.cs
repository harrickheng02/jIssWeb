namespace JIssWeb.Model.Api.Options;

/// <summary>
/// 论坛/IP 限流与行为信号的真实来源解析。仅显式启用可信代理时，ASP.NET Core 才处理 X-Forwarded-For。
/// </summary>
public sealed class ForumClientIpOptions
{
    public const string SectionName = "Forum:ClientIp";

    public bool TrustForwardedHeaders { get; set; }
}
