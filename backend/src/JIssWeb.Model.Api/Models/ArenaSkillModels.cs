using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace JIssWeb.Model.Api.Models;

/// <summary>
/// 技能库存记录（与 Accounting.Api 共享同一 Mongo 库中的 user_skill_inventory 集合）。
/// Model.Api 仅读取并核销，绝不直接写库存的「购买/扣费」逻辑（那属 Accounting.Api）。
/// 字段与 JIssWeb.Accounting.Api.Models.UserSkillInventoryRecord 对齐。
/// </summary>
[BsonIgnoreExtraElements]
public class SkillInventoryRecord
{
    // 账务服务写入 ObjectId。保留旧库存的字符串主键类型以便按原键回退。
    public BsonValue Id { get; set; } = ObjectId.GenerateNewId();
    public string UserId { get; set; } = "";
    public string SkillId { get; set; } = "";
    public DateTime GrantedAtUtc { get; set; } = DateTime.UtcNow;
    public bool Consumed { get; set; }
}

/// <summary>
/// 公开质询任务（内部集合 arena_inquiry_tasks）。记录目标、对应质询帖与 24h 回应窗口，
/// 由调度器优先处理有效任务。待投递标记仅在通知已写入后清除。
/// 目标仅用于内部调度及站内通知收件人字段，不进入外部响应。
/// </summary>
public class ArenaInquiryTaskRecord
{
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string TargetUserId { get; set; } = "";
    public string InquiryPostId { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime RespondByUtc { get; set; }
    // 仅首次投稿即待审的质询延后计时。旧任务和已经公开的质询不重新计时。
    [BsonIgnoreIfDefault]
    public bool AwaitingPublication { get; set; }
    // 开启任务与补认公开间隙内的回复属于同一次审批，轮询不能在这段时间先发提醒。
    [BsonIgnoreIfDefault]
    public bool ReplyCheckPending { get; set; }
    public bool Responded { get; set; }
    [BsonIgnoreIfDefault]
    public bool NotificationPending { get; set; }
}

/// <summary>
/// 词云项：词 + 频次。响应中不含任何 targetUserId / eventId。
/// </summary>
public sealed class WordCloudItem(string Word, int Count)
{
    public string Word { get; } = Word;
    public int Count { get; } = Count;
}

public sealed class PublicInquiryRequest
{
    public string? TargetUserId { get; set; }
    public string? Question { get; set; }
}

public sealed record BehaviorScanRequest(string? TargetUserId);
public sealed record PublicInquiryResponse(string PostId, string State);

public sealed record MyInquiryStatus(DateTime RespondByUtc, bool Responded);

public sealed record MyInquiryItem(string PostId, string Question, DateTime RespondByUtc, string Status);
public sealed record MyInquiryPage(IReadOnlyList<MyInquiryItem> Items, string? NextCursor, DateTime AsOfUtc);
