using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

/// <summary>按页核对公开原文。仅匹配判定时的板块、作者、父帖和版本，作者通知不读取正文。</summary>
internal sealed record DiscussionReminderSource(string State, string Title = "", string Body = "")
{
    internal static async Task<Dictionary<string, DiscussionReminderSource>> LoadAsync(
        IMongoCollection<ForumPostRecord> posts, IEnumerable<InAppNotificationRecord> items, bool includeBody, CancellationToken ct)
    {
        var notices = items.Where(n => n.Type == InAppNotificationTypes.DiscussionReminder && n.Reminder != null).ToList();
        if (notices.Count == 0) return new();

        var ids = notices.Select(n => n.PostId).Distinct().ToList();
        var replyIds = notices.Select(n => n.Reminder!.ReplyId).OfType<string>().Distinct().ToList();
        var parents = (await posts.Find(p => ids.Contains(p.Id) && p.State == ForumContentStates.Published)
            .Project(p => new { p.Id, p.Title, p.Board, p.AuthorSubId, Ticket = p.Reminder!.Id, Body = includeBody ? p.Body : "" })
            .ToListAsync(ct)).ToDictionary(p => p.Id, StringComparer.Ordinal);
        var replies = posts.Database.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
        var children = new Dictionary<string, Reply>(StringComparer.Ordinal);
        if (replyIds.Count > 0)
            children = (await replies.Find(r => replyIds.Contains(r.Id) && r.State == ForumContentStates.Published)
                .Project(r => new Reply(r.Id, r.PostId, r.AuthorSubId, r.Reminder!.Id, includeBody ? r.Body : ""))
                .ToListAsync(ct)).ToDictionary(r => r.Id, StringComparer.Ordinal);

        DiscussionReminderSource Resolve(InAppNotificationRecord notice)
        {
            var reminder = notice.Reminder!;
            if (reminder.RemovedTargetType != null || !parents.TryGetValue(notice.PostId, out var post)
                || post.Board != reminder.Board)
                return new("unavailable");
            var author = post.AuthorSubId;
            var ticket = post.Ticket;
            var body = post.Body;
            if (reminder.ReplyId is { } replyId)
            {
                if (!children.TryGetValue(replyId, out var reply) || reply.PostId != notice.PostId)
                    return new("unavailable");
                author = reply.Author;
                ticket = reply.Ticket;
                body = reply.Body;
            }
            if (author != notice.RecipientSubId) return new("unavailable");
            return ticket == notice.Id ? new("current", post.Title, body) : new("changed");
        }
        return notices.ToDictionary(n => n.Id, Resolve, StringComparer.Ordinal);
    }

    private sealed record Reply(string Id, string PostId, string Author, string? Ticket, string Body);
}
