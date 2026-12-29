using System.Linq.Expressions;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using MongoDB.Driver;
using MongoDB.Driver.Linq;

namespace JIssWeb.Model.Api.Services;

/// <summary>质询目标只存于任务和通知收件人字段。公开帖子不携带目标信息。</summary>
internal sealed class ArenaInquiryTasks(IMongoDatabase db, ILogger? logger = null)
{
    internal static readonly TimeSpan ResponseWindow = TimeSpan.FromHours(24);
    private readonly IMongoCollection<ArenaInquiryTaskRecord> _tasks =
        db.GetCollection<ArenaInquiryTaskRecord>(ArenaMongoSetup.InquiryTasksCollectionName);

    // 早期的质询只有固定标题，仍须通过任务的帖子和用户双重匹配。
    public static bool MayHaveTask(ForumPostRecord post)
        => post.IsInquiry || post.Title == ArenaSkillEffectsService.InquiryTitle;

    public async Task<MyInquiryStatus?> GetStatusAsync(string postId, string viewer, CancellationToken ct)
        => await _tasks.Find(t => t.InquiryPostId == postId && t.TargetUserId == viewer && !t.AwaitingPublication)
            .Project(t => new MyInquiryStatus(t.RespondByUtc, t.Responded)).FirstOrDefaultAsync(ct);

    public async Task OnPostApprovedAsync(string postId, DateTime? firstPublishedAtUtc, CancellationToken ct)
    {
        if (firstPublishedAtUtc is DateTime start)
        {
            var deadline = start.Add(ResponseWindow);
            // 只有新投稿的待审任务可以开启。复审或补发通知不能改变已生效的截止时间。
            await _tasks.UpdateOneAsync(t => t.InquiryPostId == postId && t.AwaitingPublication,
                Builders<ArenaInquiryTaskRecord>.Update.Set(t => t.RespondByUtc, deadline)
                    .Set(t => t.ReplyCheckPending, true).Unset(t => t.AwaitingPublication), cancellationToken: ct);

            // 公开原帖和开启任务之间可能发生中断。先让新回复可以直接写入，再补认间隙内的公开回复。
            var recipient = await _tasks.Find(t => t.InquiryPostId == postId && !t.Responded &&
                    !t.AwaitingPublication && t.RespondByUtc == deadline)
                .Project(t => t.TargetUserId).FirstOrDefaultAsync(ct);
            if (recipient is not null)
            {
                var replies = db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
                var submitted = await replies.Find(r => r.PostId == postId && r.AuthorSubId == recipient &&
                        r.State == ForumContentStates.Published && r.CreatedAtUtc >= start && r.CreatedAtUtc < deadline)
                    .Project(r => (DateTime?)r.CreatedAtUtc).FirstOrDefaultAsync(ct);
                if (submitted.HasValue) await MarkRespondedAsync(postId, recipient, submitted.Value, ct);
            }
            // 旧任务的通知可能已经送达，仍按首发截止时间补认有效回复。
            await _tasks.UpdateOneAsync(t => t.InquiryPostId == postId && t.RespondByUtc == deadline && t.ReplyCheckPending,
                Builders<ArenaInquiryTaskRecord>.Update.Unset(t => t.ReplyCheckPending), cancellationToken: ct);
        }
        await NotifyAsync(postId, ct);
    }

    public Task NotifyAsync(string postId, CancellationToken ct = default)
        => DeliverAsync(t => t.InquiryPostId == postId, ct);

    public Task RetryPendingAsync(string recipient, CancellationToken ct)
        => DeliverAsync(t => t.TargetUserId == recipient, ct);

    private async Task DeliverAsync(Expression<Func<ArenaInquiryTaskRecord, bool>> scope, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        try
        {
            // 仅在窗口内为已公开的质询补发。每次最多处理一页，隐藏与过期的任务不占名额。
            var posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
            var pending = await (
                from task in _tasks.AsQueryable().Where(scope)
                where task.NotificationPending && !task.AwaitingPublication && !task.ReplyCheckPending
                    && !task.Responded && task.RespondByUtc > now
                join post in posts.AsQueryable() on task.InquiryPostId equals post.Id
                where post.State == ForumContentStates.Published && post.AuthorSubId != task.TargetUserId
                select new { task.Id, task.TargetUserId, task.InquiryPostId, post.AuthorSubId }
            ).Take(50).ToListAsync(ct);

            var notifications = db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);
            foreach (var entry in pending)
            {
                // 同一帖可以有两种复审来源。重试沿用同一编号，不重复提醒或重置已读状态。
                await notifications.UpdateOneAsync(n => n.Id == entry.Id, Builders<InAppNotificationRecord>.Update
                    .SetOnInsert(n => n.RecipientSubId, entry.TargetUserId)
                    .SetOnInsert(n => n.ActorSubId, entry.AuthorSubId)
                    .SetOnInsert(n => n.Type, InAppNotificationTypes.ArenaInquiry)
                    .SetOnInsert(n => n.PostId, entry.InquiryPostId)
                    .SetOnInsert(n => n.PostTitle, ArenaSkillEffectsService.InquiryTitle)
                    .SetOnInsert(n => n.CreatedAtUtc, now),
                    new UpdateOptions { IsUpsert = true }, ct);
                await _tasks.UpdateOneAsync(t => t.Id == entry.Id && t.NotificationPending,
                    Builders<ArenaInquiryTaskRecord>.Update.Unset(t => t.NotificationPending), cancellationToken: ct);
            }
        }
        catch (MongoException ex)
        {
            // 保留待投递标记，收件人下次查询时再补发。异常文本可能带有内部索引键。
            logger?.LogWarning("Inquiry notification delivery deferred ({ErrorType}).", ex.GetType().Name);
        }
    }

    public Task MarkRespondedAsync(string postId, string author, DateTime submittedAtUtc, CancellationToken ct = default)
        => _tasks.UpdateOneAsync(t => t.InquiryPostId == postId && t.TargetUserId == author &&
                !t.AwaitingPublication && !t.Responded && t.RespondByUtc > submittedAtUtc,
            Builders<ArenaInquiryTaskRecord>.Update.Set(t => t.Responded, true), cancellationToken: ct);

    public Task<List<string>> PendingAsync(string user, DateTime now, CancellationToken ct)
        => _tasks.Find(t => t.TargetUserId == user && !t.AwaitingPublication && !t.ReplyCheckPending
                && !t.Responded && t.RespondByUtc > now)
            .SortBy(t => t.RespondByUtc).ThenBy(t => t.Id).Project(t => t.InquiryPostId).ToListAsync(ct);
}
