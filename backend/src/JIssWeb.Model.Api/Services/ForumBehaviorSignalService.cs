using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.Options;

namespace JIssWeb.Model.Api.Services;

public interface IForumBehaviorSignalService
{
    /// <summary>仅当开关开启、非 agent 且账号仍在注册时间窗口内才返回 true；缺失创建时间 fail-open。</summary>
    Task<bool> IsNewAccountAsync(string sub, bool isAgent, CancellationToken ct = default);

    Task<bool> IsDuplicateContentAsync(
        string sub, string clientIp, string body, bool isAgent, CancellationToken ct = default);

    Task RecordSuccessfulContentAsync(
        string sub, string clientIp, string body, bool isAgent, CancellationToken ct = default);
}

/// <summary>
/// 行为信号：新账号窗口取 User.Api 内部状态中的 CreatedAtUtc；重复指纹只存 SHA-256，
/// 复用既有分布式限流后端的独立 `dup:*` 命名空间。所有失败/缺失信号 fail-open，不改变原来的限流。
/// </summary>
public sealed class ForumBehaviorSignalService : IForumBehaviorSignalService
{
    private static readonly Regex WhitespaceRun = new(@"\s+", RegexOptions.Compiled);
    private readonly IUserSanctionClient _userStatus;
    private readonly IForumRateLimitBackend _backend;
    private readonly IOptions<ForumBehaviorSignalsOptions> _options;

    public ForumBehaviorSignalService(
        IUserSanctionClient userStatus,
        IForumRateLimitBackend backend,
        IOptions<ForumBehaviorSignalsOptions> options)
    {
        _userStatus = userStatus;
        _backend = backend;
        _options = options;
    }

    public async Task<bool> IsNewAccountAsync(string sub, bool isAgent, CancellationToken ct = default)
    {
        var opts = _options.Value;
        if (isAgent || !opts.NewAccountQuotaEnabled || string.IsNullOrWhiteSpace(sub))
            return false;

        var status = await _userStatus.GetForumSanctionStatusAsync(sub, ct);
        if (status.QueryUnavailable || status.AccountCreatedAtUtc is not DateTime createdAt)
            return false;

        var ageHours = Math.Max(1, opts.NewAccountAgeHours);
        // 未来时间/时钟偏差按仍在新账号窗口内处理；CreatedAtUtc 与 now 均按 UTC 比较。
        return DateTime.UtcNow < createdAt.ToUniversalTime().AddHours(ageHours);
    }

    public async Task<bool> IsDuplicateContentAsync(
        string sub, string clientIp, string body, bool isAgent, CancellationToken ct = default)
    {
        if (isAgent || !_options.Value.DuplicateContentEnabled || string.IsNullOrWhiteSpace(body))
            return false;

        var (subKey, ipKey, windowSeconds) = BuildKeys(sub, clientIp, body);
        if (await _backend.WouldExceedAsync(subKey, 1, windowSeconds))
            return true;
        return await _backend.WouldExceedAsync(ipKey, 1, windowSeconds);
    }

    public async Task RecordSuccessfulContentAsync(
        string sub, string clientIp, string body, bool isAgent, CancellationToken ct = default)
    {
        if (isAgent || !_options.Value.DuplicateContentEnabled || string.IsNullOrWhiteSpace(body))
            return;

        var (subKey, ipKey, windowSeconds) = BuildKeys(sub, clientIp, body);
        await _backend.RecordAsync(subKey, windowSeconds);
        await _backend.RecordAsync(ipKey, windowSeconds);
    }

    private (string SubKey, string IpKey, int WindowSeconds) BuildKeys(string sub, string clientIp, string body)
    {
        var hash = HashNormalizedBody(body);
        var windowSeconds = Math.Max(1, _options.Value.DuplicateWindowSeconds);
        return ($"dup:sub:{sub}:{hash}", $"dup:ip:{clientIp}:{hash}", windowSeconds);
    }

    internal static string NormalizeBody(string body) =>
        WhitespaceRun.Replace(body.Trim(), " ");

    internal static string HashNormalizedBody(string body)
    {
        var normalized = NormalizeBody(body);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
    }
}
