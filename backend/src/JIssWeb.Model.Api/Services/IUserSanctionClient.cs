namespace JIssWeb.Model.Api.Services;

public sealed class ForumSanctionStatusResult
{
    public bool IsMuted { get; set; }
    public DateTime? MutedUntilUtc { get; set; }
    /// <summary>User.Api 用户记录创建时间；缺失/查询失败时为 null，由新账号信号 fail-open。</summary>
    public DateTime? AccountCreatedAtUtc { get; set; }
    /// <summary>User.Api status 查询失败时为 true；写 Guard 应拒绝操作。</summary>
    public bool QueryUnavailable { get; set; }
}

public interface IUserSanctionClient
{
    Task<ForumSanctionStatusResult> GetForumSanctionStatusAsync(string sub, CancellationToken ct = default);

    Task<UserSanctionCreatedResult?> CreateSanctionAsync(
        string sub,
        string type,
        string reason,
        string operatorSub,
        string? reportId,
        string? durationPreset,
        CancellationToken ct = default);

    Task<bool> RevokeMuteAsync(
        string sub,
        string sanctionId,
        string revokedBySub,
        string revokeReason,
        CancellationToken ct = default);
}

public sealed class UserSanctionCreatedResult
{
    public string SanctionId { get; set; } = "";
    public string Type { get; set; } = "";
    public string? DurationPreset { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
}
