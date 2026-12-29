using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace JIssWeb.Model.Api.Models;

/// <summary>
/// 周揭露批次。weekKey 唯一，状态 settling → settled → revealing → completed（D5 分阶段幂等）。
/// completed 和 PublishedAtUtc 确认结算。投递完成后才写入 DeliveredAtUtc 供账务使用。
/// </summary>
public class ArenaRevealJobRecord
{
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string WeekKey { get; set; } = "";
    public string State { get; set; } = ArenaRevealJobState.Settling;
    public DateTime? PublishedAtUtc { get; set; }
    // 仅在自白、淘汰与通知全部放行后和移除临时名单一起持久化。
    [BsonIgnoreIfNull] public DateTime? DeliveredAtUtc { get; set; }
    public int ProcessedCount { get; set; }
    /// <summary>本批次生成的「自白帖」Id 列表；completed 门禁后据此由 arena_pending 翻 published。</summary>
    public List<string> ConfessionPostIds { get; set; } = new();
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // 只在领取与投递期间存在。重启可重新领取，过期执行者不能提交结果。
    [BsonIgnoreIfNull] public string? RunId { get; set; }
    [BsonIgnoreIfNull] public DateTime? LeaseUntilUtc { get; set; }
    [BsonIgnoreIfNull] public List<ArenaRevealDelivery>? Deliveries { get; set; }
}

/// <summary>完成投递前暂存原指认人、实际分值和预留帖子编号。永不用于外部响应。</summary>
public sealed class ArenaRevealDelivery
{
    public string TargetUserId { get; set; } = "";
    public string? PostId { get; set; }
    public int Delta { get; set; }
    [BsonIgnoreIfDefault] public bool AwardHunterBadge { get; set; }
    public List<ArenaRevealRecipient> Recipients { get; set; } = [];
    // 仅用于旧版已发布批次的补投，不能据此重新结算指认或授予徽章。
    [BsonIgnoreIfNull] public List<string>? LegacyRecipients { get; set; }
}

public sealed class ArenaRevealRecipient
{
    public string AccuserId { get; set; } = "";
    public string AccusationId { get; set; } = "";
}
