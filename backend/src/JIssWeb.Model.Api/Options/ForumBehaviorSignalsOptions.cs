namespace JIssWeb.Model.Api.Options;

/// <summary>
/// Issue #28 change-D：新账号严格配额与重复正文降速。两个开关独立，默认关闭。
/// </summary>
public sealed class ForumBehaviorSignalsOptions
{
    public const string SectionName = "Forum:BehaviorSignals";

    public bool NewAccountQuotaEnabled { get; set; }
    public int NewAccountAgeHours { get; set; } = 24;
    public int NewAccountMaxPosts { get; set; } = 3;
    public int NewAccountMaxReplies { get; set; } = 10;

    public bool DuplicateContentEnabled { get; set; }
    public int DuplicateWindowSeconds { get; set; } = 600;
}
