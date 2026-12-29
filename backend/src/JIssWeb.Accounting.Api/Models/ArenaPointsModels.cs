using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace JIssWeb.Accounting.Api.Models;

/// <summary>
/// 每用户积分余额快照（快查）。余额永不为负（下限 0）。
/// </summary>
public class UserPointsLedgerRecord
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string UserId { get; set; } = "";
    public int Balance { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // 与余额在同一条写入中更新。补记流水时不取可能已被购买等操作改变的当前余额。
    [BsonIgnoreIfNull]
    public SettlementSnapshot? LastSettlement { get; set; }

    // 完成后保留版本，防止暂停在核对和扣款之间的旧请求二次扣款。
    [BsonIgnoreIfNull]
    public string? PurchaseVersion { get; set; }
    [BsonIgnoreIfNull]
    public PendingSkillPurchase? PendingPurchase { get; set; }
}

/// <summary>扣款时一并持久化的发货依据。ItemId 只在服务内部使用。</summary>
public sealed class PendingSkillPurchase
{
    // 新订单分配固定编号。BSON 缺失字段时不能用构造器生成的随机值补写旧单。
    [BsonDefaultValue("")]
    public string ItemId { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrderId { get; set; } = "";
    public string SkillId { get; set; } = "";
    public int Price { get; set; }
    public int BalanceAfter { get; set; }
    public DateTime PurchasedAtUtc { get; set; }
    public bool Reserved { get; set; }
}

/// <summary>只保留最近一笔结算的源文档序号和余额，不含内嵌目标的 EventId。</summary>
public sealed class SettlementSnapshot
{
    public string SourceId { get; set; } = "";
    public int Before { get; set; }
    public int After { get; set; }
}

/// <summary>
/// 只追加积分流水。记录类型/金额/发生后余额/时间。
/// 严守隐私红线：SHALL NOT 含 eventId 或 targetUserId（eventId 内嵌 targetUserId）。
/// </summary>
public class UserPointsTransactionRecord
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string TxId { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Type { get; set; } = "";
    public int Delta { get; set; }
    public int BalanceAfter { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// 消费去重集合（内部）。事件唯一。未完成的记录可续跑，缺少 Pending 的旧记录视为已完成。
/// 绝不序列化到 API 响应。
/// </summary>
public class ArenaPointsConsumedEventRecord
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string EventId { get; set; } = "";
    [BsonIgnoreIfDefault]
    public bool Pending { get; set; }
    [BsonIgnoreIfNull]
    public BsonValue? ShieldId { get; set; }
}

/// <summary>
/// 消费游标（单例文档）。保存正向位点、轮转核对位置和正在处理的有序源文档编号。
/// 领取版本固定同一页的处理顺序，唯一回执防止重放。
/// </summary>
public class ArenaPointsConsumerStateRecord
{
    public string Id { get; set; } = "singleton";
    public string LastProcessedId { get; set; } = "";
    [BsonIgnoreIfNull]
    public string? Version { get; set; }
    [BsonIgnoreIfNull]
    public string[]? ActiveIds { get; set; }
    [BsonIgnoreIfNull]
    public string? ReviewBeforeId { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// 月度衰减幂等（按 yyyy-MM 唯一）。
/// </summary>
public class ArenaDecayRunRecord
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string YearMonth { get; set; } = "";
    public DateTime RunAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// AIQI / 净流量周报幂等（按 weekKey 唯一）。
/// </summary>
public class ArenaMetricRunRecord
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string WeekKey { get; set; } = "";
    public DateTime RunAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// AIQI 计算结果（运营仪表盘数据源）。
/// </summary>
public class ArenaAiqiResultRecord
{
    // 只记来源周，不保存个人信息。旧版没有此字段的结果先核验再公开。
    [BsonIgnoreIfNull] public string[]? SourceWeeks { get; set; }
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string WeekKey { get; set; } = "";
    public double Aiqi { get; set; }
    public double DetectionSuccessRate { get; set; }
    public int TotalAccusations { get; set; }
    public int ActiveUsers { get; set; }
    public bool SampleSufficient { get; set; }
    public DateTime ComputedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// 净流量周报结果（运营仪表盘数据源）。
/// </summary>
public class ArenaNetflowResultRecord
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string WeekKey { get; set; } = "";
    public int NetFlow { get; set; }
    public bool InflationAlert { get; set; }
    public bool WarmupPackIssued { get; set; }
    public DateTime ComputedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// 侦探技能库存（一次性消耗品）。每次购买 = 一行；death_shield 核销时 Consumed=true。
/// </summary>
public class UserSkillInventoryRecord
{
    // 新库存用 ObjectId，旧库存保留原生字符串键。
    public BsonValue Id { get; set; } = ObjectId.GenerateNewId();
    public string UserId { get; set; } = "";
    public string SkillId { get; set; } = "";
    public DateTime GrantedAtUtc { get; set; } = DateTime.UtcNow;
    public bool Consumed { get; set; }
    [BsonIgnoreIfNull]
    public string? ShieldReceiptId { get; set; }

    // 预留时 Consumed=true，旧版核销逻辑也不会提前领取。只有正式发放后才写入购买凭证。
    [BsonIgnoreIfDefault]
    public bool GrantPending { get; set; }
    [BsonIgnoreIfNull]
    public string? OrderId { get; set; }
    [BsonIgnoreIfNull]
    public int? PurchasePrice { get; set; }
    [BsonIgnoreIfNull]
    public int? BalanceAfterPurchase { get; set; }
}
