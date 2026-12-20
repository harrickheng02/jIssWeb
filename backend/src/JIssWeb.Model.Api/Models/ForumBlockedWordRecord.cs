using MongoDB.Bson.Serialization.Attributes;

namespace JIssWeb.Model.Api.Models;

/// <summary>论坛屏蔽词运营注册表（Issue #29）；运行词表由 enabled 记录投影而来。</summary>
[BsonIgnoreExtraElements]
public sealed class ForumBlockedWordRecord
{
    public string Id { get; set; } = "";

    [BsonElement("word")]
    public string Word { get; set; } = "";

    [BsonElement("createdBy")]
    public string CreatedBy { get; set; } = "";

    [BsonElement("createdAtUtc")]
    public DateTime CreatedAtUtc { get; set; }

    [BsonElement("isEnabled")]
    public bool IsEnabled { get; set; } = true;

    [BsonElement("updatedAtUtc")]
    [BsonIgnoreIfNull]
    public DateTime? UpdatedAtUtc { get; set; }

    [BsonElement("updatedBy")]
    [BsonIgnoreIfNull]
    public string? UpdatedBy { get; set; }
}
