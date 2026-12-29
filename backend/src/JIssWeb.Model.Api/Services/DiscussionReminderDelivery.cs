using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

/// <summary>公开版本自带待投递标记。通知以标记编号去重，重试不改动作者的已读时间或反馈。</summary>
public sealed class DiscussionReminderDelivery
{
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly IMongoCollection<ForumReplyRecord> _replies;
    private readonly IMongoCollection<InAppNotificationRecord> _notices;
    private readonly ILogger<DiscussionReminderDelivery> _logger;

    public DiscussionReminderDelivery(IMongoClient client, IOptions<MongoSettings> options,
        ILogger<DiscussionReminderDelivery> logger)
    {
        var db = client.GetDatabase(options.Value.DatabaseName);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _replies = db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
        _notices = db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);
        _logger = logger;
    }

    internal async Task TryDeliverAsync(DiscussionReminderTicket? ticket, string postId, string? replyId = null,
        CancellationToken ct = default)
    {
        if (ticket is not { Pending: true }) return;
        try
        {
            var post = await _posts.Find(p => p.Id == postId && p.State == ForumContentStates.Published)
                .Project(p => new { p.Board, p.AuthorSubId, p.Reminder }).FirstOrDefaultAsync(ct);
            if (post is null) return;
            var author = post.AuthorSubId;
            if (replyId is null)
            {
                if (post.Reminder?.Id != ticket.Id || !post.Reminder.Pending) return;
            }
            else
            {
                author = await _replies.Find(r => r.Id == replyId && r.PostId == postId
                    && r.State == ForumContentStates.Published && r.Reminder!.Id == ticket.Id && r.Reminder.Pending)
                    .Project(r => r.AuthorSubId).FirstOrDefaultAsync(ct);
            }
            if (string.IsNullOrWhiteSpace(author)) return;

            var notice = new InAppNotificationRecord
            {
                Id = ticket.Id,
                Type = InAppNotificationTypes.DiscussionReminder,
                RecipientSubId = author,
                PostId = postId,
                CreatedAtUtc = ticket.CreatedAtUtc,
                Reminder = new()
                {
                    Kind = ticket.Kind,
                    Confidence = ticket.Confidence,
                    Board = post.Board,
                    ReplyId = replyId,
                },
            };
            var inserted = await InsertOnceAsync(_notices, notice, n => n.Id == ticket.Id && n.Type == notice.Type
                && n.RecipientSubId == author && n.PostId == postId && n.Reminder!.ReplyId == replyId
                && n.Reminder.Kind == ticket.Kind, ct);

            // 永久清理或编辑可能落在选中与插入之间。只确认同作者的同一公开版本。
            UpdateResult? saved = null;
            if (replyId is null)
                saved = await _posts.UpdateOneAsync(p => p.Id == postId && p.Reminder!.Id == ticket.Id &&
                        p.AuthorSubId == author && p.Board == post.Board && p.State == ForumContentStates.Published,
                    Delivered<ForumPostRecord>(), cancellationToken: ct);
            else if (await _posts.Find(p => p.Id == postId && p.Board == post.Board &&
                         p.State == ForumContentStates.Published).AnyAsync(ct))
                saved = await _replies.UpdateOneAsync(r => r.Id == replyId && r.PostId == postId &&
                        r.Reminder!.Id == ticket.Id && r.AuthorSubId == author && r.State == ForumContentStates.Published,
                    Delivered<ForumReplyRecord>(), cancellationToken: ct);
            if (inserted && saved?.MatchedCount != 1)
                await UndoStaleDeliveryAsync(notice, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Driver errors may contain private document values.
            _logger.LogWarning("Discussion reminder delivery deferred ({ErrorType})", ex.GetType().Name);
        }
    }

    private async Task UndoStaleDeliveryAsync(InAppNotificationRecord notice, CancellationToken ct)
    {
        var f = Builders<InAppNotificationRecord>.Filter;
        var mine = f.Where(n => n.Id == notice.Id && n.Type == notice.Type && n.PostId == notice.PostId
            && n.RecipientSubId == notice.RecipientSubId && n.Reminder!.ReplyId == notice.Reminder!.ReplyId);
        var untouched = mine & f.Where(n => n.ReadAtUtc == null && n.Reminder!.Feedback == null
            && n.Reminder.Status == DiscussionReminderStatuses.Active && n.Reminder.RequestedAtUtc == null)
            & f.Size(n => n.Reminder!.Decisions, 0);
        if ((await _notices.DeleteOneAsync(untouched, ct)).DeletedCount == 0)
            // 若作者已读、反馈或申请复核，按永久清理的规则保留处理记录，移除失效关联。
            await ForumNotificationWriter.DetachRemindersAsync(_notices, mine, ct);
    }

    // Once the private record is durable, content only needs the version ID and acknowledgement.
    private static UpdateDefinition<T> Delivered<T>() => Builders<T>.Update
        .Set("Reminder.Pending", false)
        .Unset("Reminder.Kind")
        .Unset("Reminder.Confidence")
        .Unset("Reminder.CreatedAtUtc");

    internal async Task TryDeliverDecisionAsync(InAppNotificationRecord notice, DiscussionReminderDecision decision,
        CancellationToken ct = default)
    {
        if (!decision.Pending || notice.Reminder is not { } reminder) return;
        try
        {
            var audit = _notices.Database.GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName);
            var detached = reminder.RemovedTargetType != null;
            var meta = new Dictionary<string, object> { ["board"] = reminder.Board };
            if (!detached) meta["postId"] = notice.PostId;
            if (decision.BoardId != null) meta["boardId"] = decision.BoardId;
            var entry = new ForumModerationAuditRecord
            {
                Id = decision.Id,
                TargetType = detached ? "reminder" : reminder.ReplyId is null ? "post" : "reply",
                TargetId = detached ? notice.Id : reminder.ReplyId ?? notice.PostId,
                Action = decision.Outcome == DiscussionReminderStatuses.Upheld
                    ? ModerationAuditActions.ReminderUphold : ModerationAuditActions.ReminderWithdraw,
                OperatorSub = decision.ActorSub,
                OccurredAtUtc = decision.DecidedAtUtc,
                Metadata = meta,
            };
            // A previously saved audit may still identify the original thread after source erasure.
            await InsertOnceAsync(audit, entry, a => a.Id == entry.Id && a.Action == entry.Action
                && a.OperatorSub == entry.OperatorSub && a.OccurredAtUtc == entry.OccurredAtUtc, ct);

            var result = new InAppNotificationRecord
            {
                Id = decision.ResultId,
                RecipientSubId = notice.RecipientSubId,
                Type = InAppNotificationTypes.DiscussionReminderResult,
                ReminderResult = new(notice.Id, decision.Outcome),
                CreatedAtUtc = decision.DecidedAtUtc,
            };
            await InsertOnceAsync(_notices, result, n => n.Id == result.Id && n.Type == result.Type
                && n.RecipientSubId == result.RecipientSubId && n.ReminderResult!.ReminderId == notice.Id
                && n.ReminderResult.Outcome == decision.Outcome, ct);

            var f = Builders<InAppNotificationRecord>.Filter;
            await _notices.UpdateOneAsync(f.Eq(n => n.Id, notice.Id)
                    & f.ElemMatch(n => n.Reminder!.Decisions, d => d.Id == decision.Id && d.Pending),
                Builders<InAppNotificationRecord>.Update.Set("Reminder.Decisions.$.Pending", false), cancellationToken: ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning("Discussion reminder decision delivery deferred ({ErrorType})", ex.GetType().Name);
        }
    }

    private static async Task<bool> InsertOnceAsync<T>(IMongoCollection<T> collection, T value,
        System.Linq.Expressions.Expression<Func<T, bool>> sameRecord, CancellationToken ct)
    {
        try
        {
            await collection.InsertOneAsync(value, cancellationToken: ct);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Only acknowledge a duplicate from the same decision. Never replace a read receipt.
            if (!await collection.Find(sameRecord).AnyAsync(ct)) throw;
            return false;
        }
    }

    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        using var posts = await _posts.Find(p => p.Reminder!.Pending && p.State == ForumContentStates.Published)
            .Project(p => new { p.Id, p.Reminder }).ToCursorAsync(ct);
        while (await posts.MoveNextAsync(ct))
            foreach (var post in posts.Current)
                await TryDeliverAsync(post.Reminder, post.Id, ct: ct);

        using var replies = await _replies.Find(r => r.Reminder!.Pending && r.State == ForumContentStates.Published)
            .Project(r => new { r.Id, r.PostId, r.Reminder }).ToCursorAsync(ct);
        while (await replies.MoveNextAsync(ct))
            foreach (var reply in replies.Current)
                await TryDeliverAsync(reply.Reminder, reply.PostId, reply.Id, ct);

        var f = Builders<InAppNotificationRecord>.Filter;
        using var results = await _notices.Find(f.Eq(n => n.Type, InAppNotificationTypes.DiscussionReminder)
            & f.Eq("Reminder.Decisions.Pending", true)).ToCursorAsync(ct);
        while (await results.MoveNextAsync(ct))
            foreach (var notice in results.Current)
                foreach (var decision in notice.Reminder!.Decisions.Where(d => d.Pending))
                    await TryDeliverDecisionAsync(notice, decision, ct);
    }
}

internal sealed class DiscussionReminderDeliveryWorker(DiscussionReminderDelivery delivery,
    ILogger<DiscussionReminderDeliveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await delivery.RunOnceAsync(stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Discussion reminder recovery deferred ({ErrorType})", ex.GetType().Name);
            }
        }
    }
}
