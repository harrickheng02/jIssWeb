using JIssWeb.Model.Api.Models;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Mongo;

/// <summary>
/// Only the reveal job publishes a private confession. Use the indexed state to
/// exclude its references before counting, paging or exporting older records.
/// Missing ordinary posts keep their existing history and moderation behavior.
/// </summary>
internal sealed class UnreleasedForumContent
{
    private readonly List<string> _posts;
    private readonly List<string> _replies;
    private readonly List<string> _targets;

    private UnreleasedForumContent(List<string> posts, List<string> replies)
    {
        _posts = posts;
        _replies = replies;
        _targets = [.. posts, .. replies];
    }

    internal static Task<List<string>> PostIdsAsync(IMongoCollection<ForumPostRecord> posts, CancellationToken ct)
        => posts.Find(x => x.State == ForumContentStates.ArenaPending).Project(x => x.Id).ToListAsync(ct);

    internal static async Task<UnreleasedForumContent> LoadAsync(IMongoCollection<ForumPostRecord> posts, CancellationToken ct)
    {
        var ids = await PostIdsAsync(posts, ct);
        if (ids.Count == 0) return new(ids, ids);

        // Some old rows lack a parent post ID. Match the reply itself, too.
        var replies = posts.Database.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
        var replyIds = await replies.Find(Builders<ForumReplyRecord>.Filter.In(x => x.PostId, ids))
            .Project(x => x.Id).ToListAsync(ct);
        return new(ids, replyIds);
    }

    // A single operation should only read the referenced IDs, regardless
    // of the size of the current reveal batch.
    internal static async Task<bool> IsPrivateAsync(IMongoCollection<ForumPostRecord> posts,
        string? postId, string? targetType, string? targetId, CancellationToken ct)
    {
        var parents = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(postId)) parents.Add(postId);
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            if (string.Equals(targetType, "reply", StringComparison.OrdinalIgnoreCase))
            {
                var replies = posts.Database.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
                var parent = await replies.Find(x => x.Id == targetId).Project(x => x.PostId).FirstOrDefaultAsync(ct);
                if (!string.IsNullOrWhiteSpace(parent)) parents.Add(parent);
            }
            else parents.Add(targetId);
        }
        if (parents.Count == 0) return false;
        var f = Builders<ForumPostRecord>.Filter;
        return await posts.Find(f.In(x => x.Id, parents) & f.Eq(x => x.State, ForumContentStates.ArenaPending)).AnyAsync(ct);
    }

    internal static async Task<ForumReportRecord?> FindReportAsync(
        IMongoCollection<ForumReportRecord> reports, string id, CancellationToken ct)
    {
        var report = await reports.Find(x => x.Id == id).FirstOrDefaultAsync(ct);
        if (report is null) return null;
        var posts = reports.Database.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        return await IsPrivateAsync(posts, report.PostId, report.TargetType, report.TargetId, ct) ? null : report;
    }

    internal FilterDefinition<ForumModerationQueueRecord> Reviewable()
    {
        var f = Builders<ForumModerationQueueRecord>.Filter;
        return _posts.Count == 0 ? f.Empty : f.Nin(x => x.PostId, _posts) & f.Nin(x => x.TargetId, _targets);
    }

    internal FilterDefinition<InAppNotificationRecord> Reminders()
    {
        var f = Builders<InAppNotificationRecord>.Filter;
        return _posts.Count == 0 ? f.Empty : f.Nin(x => x.PostId, _posts) & f.Nin(x => x.Reminder!.ReplyId, _replies);
    }

    internal FilterDefinition<ForumReportRecord> Reports()
    {
        var f = Builders<ForumReportRecord>.Filter;
        if (_posts.Count == 0) return f.Empty;
        // Post and reply IDs are unique within their own collections. Unknown types must pass both checks.
        return f.Nin(x => x.PostId, _posts)
            & (f.Eq(x => x.TargetType, "reply") | f.Nin(x => x.TargetId, _posts))
            & (f.Eq(x => x.TargetType, "post") | f.Nin(x => x.TargetId, _replies));
    }

    internal FilterDefinition<ForumModerationAuditRecord> Audit()
    {
        var f = Builders<ForumModerationAuditRecord>.Filter;
        return _posts.Count == 0 ? f.Empty : f.Nin("Metadata.postId", _posts) & f.Nin(x => x.TargetId, _targets);
    }
}
