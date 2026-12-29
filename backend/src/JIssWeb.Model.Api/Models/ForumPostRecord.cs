using MongoDB.Bson.Serialization.Attributes;
using System.Text.Json.Serialization;

namespace JIssWeb.Model.Api.Models;

public class ForumPostRecord
{
    // BSON dates have millisecond precision. A second edit in the same
    // millisecond must still invalidate an older writer's snapshot.
    internal static DateTime NextEditTime(DateTime? previous)
    {
        var now = DateTime.UtcNow;
        return previous.HasValue && previous.Value.AddMilliseconds(1) > now
            ? previous.Value.AddMilliseconds(1)
            : now;
    }

    internal static string MakeExcerpt(string body, int maxLen = 200)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        var t = body.Trim().Replace('\r', ' ').Replace('\n', ' ');
        while (t.Contains("  ", StringComparison.Ordinal))
            t = t.Replace("  ", " ", StringComparison.Ordinal);
        if (t.Length <= maxLen) return t;
        return t[..maxLen] + "…";
    }

    public string Id { get; set; } = "";
    [BsonIgnoreIfNull, JsonIgnore]
    public DiscussionReminderTicket? Reminder { get; set; }
    // Only present between an atomic moderation write and its audit. Never sent to clients.
    [BsonIgnoreIfNull, JsonIgnore]
    public List<string>? PendingReviewCounts { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Excerpt { get; set; } = "";
    public string AuthorSubId { get; set; } = "";
    [BsonIgnoreIfDefault, JsonIgnore]
    public bool IsInquiry { get; set; }
    [BsonIgnoreIfNull, JsonIgnore]
    public DateTime? InquiryPublishedAtUtc { get; set; }
    public string Board { get; set; } = "综合";
    public List<string> Tags { get; set; } = new();
    public bool IsSticky { get; set; }
    public DateTime? StickyAtUtc { get; set; }
    public string? StickyBySub { get; set; }
    /// <summary>When true, new replies are rejected (moderation lock).</summary>
    public bool RepliesLocked { get; set; }
    public DateTime? RepliesLockedAtUtc { get; set; }
    public string? RepliesLockedBySub { get; set; }
    /// <summary>When true, the post has been marked as a featured/精华 post by a moderator.</summary>
    public bool IsFeatured { get; set; }
    public DateTime? FeaturedAtUtc { get; set; }
    public string? FeaturedBySub { get; set; }
    // Only the latest in-flight recount of each kind can publish a new total.
    [BsonIgnoreIfNull, JsonIgnore]
    public string? PendingLikeCount { get; set; }
    [BsonIgnoreIfNull, JsonIgnore]
    public string? PendingFavoriteCount { get; set; }
    public int LikeCount { get; set; }
    public int FavoriteCount { get; set; }
    public int CommentCount { get; set; }
    public int ViewCount { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string State { get; set; } = "published";  // published | draft | deleted | pending_review
    /// <summary>AI 版主阶段一：命中的判定类别（spam / sexual / political / other）。</summary>
    public string? ModerationFlag { get; set; }
    /// <summary>AI 版主阶段一：判定置信度（0–1）。</summary>
    public double? ModerationConfidence { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public string? DeletedBySub { get; set; }
}
