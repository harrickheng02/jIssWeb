using MongoDB.Bson.Serialization.Attributes;

namespace JIssWeb.Model.Api.Models;

/// <summary>每个用户一份当前申请。Report 按同一个用户与申请编号直接复核有效授权。</summary>
public sealed class ResearchAccessRecord
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Revoked = "revoked";

    [BsonId] public string UserId { get; set; } = "";
    public string RequestId { get; set; } = Guid.NewGuid().ToString("N");
    public string Status { get; set; } = Pending;
    public DateTime RequestedAtUtc { get; set; } = DateTime.UnixEpoch.AddMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    [BsonIgnoreIfNull] public string? ApprovedBy { get; set; }
    [BsonIgnoreIfNull] public DateTime? ApprovedAtUtc { get; set; }
    [BsonIgnoreIfNull] public string? RevokedBy { get; set; }
    [BsonIgnoreIfNull] public DateTime? RevokedAtUtc { get; set; }
}
