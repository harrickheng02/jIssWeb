using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace JIssWeb.Model.Api.Models;

/// <summary>与已发布文字一并写入的私有标记。编辑更改文字后替换，投递后仅保留本版关联。</summary>
public sealed class DiscussionReminderTicket
{
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string Kind { get; set; } = "";
    public double Confidence { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public bool Pending { get; set; } = true;
}

public static class DiscussionReminderStatuses
{
    public const string Active = "active";
    public const string Requested = "requested";
    public const string Upheld = "upheld";
    public const string Withdrawn = "withdrawn";
}

/// <summary>仅存于作者的原始通知。ReplyId 不参与普通回复通知的唯一索引。</summary>
public sealed class DiscussionReminderRecord
{
    public string Kind { get; set; } = "";
    public double Confidence { get; set; }
    public string Board { get; set; } = "";
    [BsonIgnoreIfNull] public string? ReplyId { get; set; }
    [BsonIgnoreIfNull] public string? RemovedTargetType { get; set; }
    public string Status { get; set; } = DiscussionReminderStatuses.Active;
    [BsonIgnoreIfNull] public string? Feedback { get; set; }
    [BsonIgnoreIfNull] public DateTime? FeedbackAtUtc { get; set; }
    [BsonIgnoreIfNull] public string? ReviewReason { get; set; }
    [BsonIgnoreIfNull] public DateTime? RequestedAtUtc { get; set; }
    public List<DiscussionReminderDecision> Decisions { get; set; } = [];
}

/// <summary>至多一次维持和一次撤销。两次操作各自投递，不因前一次中断而阻止撤销。</summary>
public sealed class DiscussionReminderDecision
{
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string ResultId { get; set; } = ObjectId.GenerateNewId().ToString();
    public string Outcome { get; set; } = "";
    public string ActorSub { get; set; } = "";
    [BsonIgnoreIfNull] public string? BoardId { get; set; }
    public DateTime DecidedAtUtc { get; set; } = DateTime.UtcNow;
    public bool Pending { get; set; } = true;
}

public sealed record DiscussionReminderResult(string ReminderId, string Outcome);
