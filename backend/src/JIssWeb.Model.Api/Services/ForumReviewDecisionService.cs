using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

internal enum ReviewDecisionResult { Completed, Conflict, TargetUnavailable, TargetBusy }

/// <summary>
/// One queue row owns the decision. Standalone MongoDB cannot atomically update
/// the target, counter, audit and queue, so preserve the original decision on interruption.
/// </summary>
public sealed class ForumReviewDecisionService
{
    private const string SystemActor = "system:ai-moderator";
    private readonly IMongoCollection<ForumModerationQueueRecord> _queue;
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly IMongoCollection<ForumReplyRecord> _replies;
    private readonly IMongoCollection<ForumModerationAuditRecord> _audit;
    private readonly ForumBoardsOptions _boards;
    private readonly IForumNotificationWriter _notificationWriter;
    private readonly ArenaInquiryTasks _inquiries;

    public ForumReviewDecisionService(IMongoClient client, IOptions<MongoSettings> settings, IOptions<ForumBoardsOptions> boards,
        ILogger<ForumReviewDecisionService> logger, IForumNotificationWriter notificationWriter)
    {
        _notificationWriter = notificationWriter;
        _boards = boards.Value;
        var db = client.GetDatabase(settings.Value.DatabaseName);
        _inquiries = new ArenaInquiryTasks(db, logger);
        _queue = db.GetCollection<ForumModerationQueueRecord>(ForumMongoSetup.ModerationQueueCollectionName);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _replies = db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
        _audit = db.GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName);
    }

    internal async Task<ReviewDecisionResult> DecideAsync(
        ForumModerationQueueRecord row, bool approve, string actor, CancellationToken request)
    {
        var now = DateTime.UtcNow;
        var prior = row.InProgress;
        if (row.Status is not (ForumModerationQueueStatuses.Pending or ForumModerationQueueStatuses.Flagged)
            || prior is not null && (prior.Approve != approve || prior.RetryAfterUtc > now))
            return ReviewDecisionResult.Conflict;

        var decision = (prior ?? new ForumReviewDecision
        {
            AuditId = ObjectId.GenerateNewId().ToString(),
            Approve = approve,
            ActorSub = actor,
            DecidedAtUtc = now,
        }) with { RetryAfterUtc = now.AddMinutes(2) };

        // Compare the authorized snapshot as well as its claim. Only the winner may write content.
        var filter = Builders<ForumModerationQueueRecord>.Filter;
        var sameRow = filter.Eq(x => x.Id, row.Id) & filter.Eq(x => x.Status, row.Status)
            & filter.Eq(x => x.BoardId, row.BoardId) & filter.Eq(x => x.TargetType, row.TargetType)
            & filter.Eq(x => x.TargetId, row.TargetId);
        var update = Builders<ForumModerationQueueRecord>.Update;
        var claimed = await _queue.UpdateOneAsync(sameRow & filter.Eq(x => x.InProgress, prior),
            update.Set(x => x.InProgress, decision), cancellationToken: request);
        if (claimed.MatchedCount == 0) return ReviewDecisionResult.Conflict;

        // A browser disconnect must not interrupt an accepted operation. Bound the attempt
        // below its retry deadline. A later caller can finish only the same decision.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = timeout.Token;
        var owned = sameRow & filter.Eq(x => x.InProgress, decision);
        var audited = prior is not null && await _audit.Find(x => x.Id == decision.AuditId).AnyAsync(ct);
        if (!audited)
        {
            if (!await ApplyToContentAsync(row, decision, prior is not null, ct))
            {
                // The target has not been changed. Never publish a deleted post, draft or private reveal.
                await _queue.UpdateOneAsync(owned, update.Unset(x => x.InProgress), cancellationToken: ct);
                if (string.Equals(row.TargetType, "reply", StringComparison.OrdinalIgnoreCase)
                    && await _replies.Find(x => x.Id == row.TargetId && x.PendingReviewCounts != null
                        && x.PendingReviewCounts.Count > 0).AnyAsync(ct))
                    return ReviewDecisionResult.TargetBusy;
                return ReviewDecisionResult.TargetUnavailable;
            }
            await _audit.InsertOneAsync(Audit(row, decision), cancellationToken: ct);
        }

        if (string.Equals(row.TargetType, "reply", StringComparison.OrdinalIgnoreCase))
        {
            if (audited)
                row.PostId = await _replies.Find(x => x.Id == row.TargetId).Project(x => x.PostId)
                    .FirstOrDefaultAsync(ct) ?? row.PostId;
            await ClearReceiptAsync(_posts, row.PostId, decision.AuditId, ct);
            await ClearReceiptAsync(_replies, row.TargetId, decision.AuditId, ct);
        }

        var status = approve ? ForumModerationQueueStatuses.Approved : ForumModerationQueueStatuses.Rejected;
        var completed = await _queue.UpdateOneAsync(owned, update.Set(x => x.Status, status)
            .Set(x => x.HandledBySub, decision.ActorSub).Set(x => x.HandledAtUtc, decision.DecidedAtUtc)
            .Unset(x => x.InProgress), cancellationToken: ct);
        if (completed.MatchedCount == 0) return ReviewDecisionResult.Conflict;
        row.Status = status;
        row.HandledBySub = decision.ActorSub;
        row.HandledAtUtc = decision.DecidedAtUtc;
        row.InProgress = null;
        return ReviewDecisionResult.Completed;
    }

    private async Task<bool> ApplyToContentAsync(
        ForumModerationQueueRecord row, ForumReviewDecision decision, bool resuming, CancellationToken ct)
    {
        var approve = decision.Approve;
        var decided = decision.DecidedAtUtc;
        var repeatDelete = resuming && !approve;
        if (string.Equals(row.TargetType, "post", StringComparison.OrdinalIgnoreCase))
        {
            // A retry may only act on the version that was reviewed. The author
            // may have edited the content and triggered a new moderation verdict.
            var postFilter = Builders<ForumPostRecord>.Filter.Where(x => x.Id == row.TargetId &&
                (x.UpdatedAtUtc == null || x.UpdatedAtUtc <= decided) &&
                (x.State == ForumContentStates.Published || x.State == ForumContentStates.PendingReview ||
                 repeatDelete && x.State == ForumContentStates.Deleted && x.DeletedAtUtc == decided && x.DeletedBySub == SystemActor));
            if (!approve)
            {
                var hide = Builders<ForumPostRecord>.Update.Set(x => x.State, ForumContentStates.Deleted)
                    .Set(x => x.DeletedAtUtc, decided).Set(x => x.DeletedBySub, SystemActor);
                var result = await _posts.UpdateOneAsync(postFilter, hide, cancellationToken: ct);
                return result.MatchedCount != 0;
            }

            var published = await _posts.FindOneAndUpdateAsync(postFilter, PublishPost(),
                new FindOneAndUpdateOptions<ForumPostRecord>
                {
                    ReturnDocument = ReturnDocument.After,
                    Projection = Builders<ForumPostRecord>.Projection.Include(x => x.Title).Include(x => x.IsInquiry)
                        .Include(x => x.InquiryPublishedAtUtc),
                }, ct);
            if (published is null) return false;
            if (ArenaInquiryTasks.MayHaveTask(published))
                await _inquiries.OnPostApprovedAsync(row.TargetId, published.InquiryPublishedAtUtc, ct);
            return true;
        }
        if (!string.Equals(row.TargetType, "reply", StringComparison.OrdinalIgnoreCase)) return false;

        // Bind the obligation to adjust the count to the same atomic write that
        // changes visibility. A retry only has to finish this reply's own delta.
        var key = decision.AuditId;
        var filter = Builders<ForumReplyRecord>.Filter;
        var target = filter.Eq(x => x.Id, row.TargetId);
        var changed = resuming
            ? await _replies.Find(target & filter.AnyEq(x => x.PendingReviewCounts!, key)).FirstOrDefaultAsync(ct)
            : null;
        if (changed is null)
        {
            // Different classifiers can enqueue the same reply. Never allow a
            // second source to reverse visibility before the first delta lands.
            target &= ForumPostFilters.ReplyCountSettled()
                & (filter.Eq(x => x.UpdatedAtUtc, null) | filter.Lte(x => x.UpdatedAtUtc, decided));
            var change = approve
                ? Builders<ForumReplyRecord>.Update.Set(x => x.State, ForumContentStates.Published)
                : Builders<ForumReplyRecord>.Update.Set(x => x.State, ForumContentStates.Deleted)
                    .Set(x => x.DeletedAtUtc, decided).Set(x => x.DeletedBySub, SystemActor);
            var transition = approve ? ForumContentStates.PendingReview : ForumContentStates.Published;
            changed = await _replies.FindOneAndUpdateAsync(target & filter.Eq(x => x.State, transition),
                change.AddToSet(x => x.PendingReviewCounts!, key),
                new FindOneAndUpdateOptions<ForumReplyRecord> { ReturnDocument = ReturnDocument.After }, ct);
            if (changed is null)
            {
                // Approving an already public reply or rejecting a hidden reply has no count effect.
                if (approve)
                    return await _replies.Find(target & filter.Eq(x => x.State, ForumContentStates.Published)).AnyAsync(ct);
                var canReject = filter.Eq(x => x.State, ForumContentStates.PendingReview);
                if (repeatDelete)
                    canReject |= filter.Where(x => x.State == ForumContentStates.Deleted &&
                        x.DeletedAtUtc == decided && x.DeletedBySub == SystemActor);
                var hidden = await _replies.UpdateOneAsync(target & canReject, change, cancellationToken: ct);
                return hidden.MatchedCount != 0;
            }
        }

        row.PostId = changed.PostId;
        await ApplyCountOnceAsync(row.PostId, decision, ct);
        if (approve)
        {
            await _inquiries.MarkRespondedAsync(row.PostId, changed.AuthorSubId, changed.CreatedAtUtc, ct);
            // 使用回复实际所属的公开原帖。先投递再写审计，中断后按同一回复编号重试。
            var parent = await _posts.Find(p => p.Id == changed.PostId && p.State == ForumContentStates.Published)
                .Project<ForumPostRecord>(Builders<ForumPostRecord>.Projection
                    .Include(p => p.AuthorSubId).Include(p => p.Title).Include(p => p.State))
                .FirstOrDefaultAsync(ct);
            if (parent is not null) await _notificationWriter.WriteReplyNotificationAsync(parent, changed, ct);
        }
        return true;
    }

    private static UpdateDefinition<ForumPostRecord> PublishPost()
    {
        // An interrupted decision can resume days later. Record first publication in the
        // same write as visibility, without changing the original decision or post date.
        const string state = nameof(ForumPostRecord.State);
        const string first = nameof(ForumPostRecord.InquiryPublishedAtUtc);
        var pendingInquiry = new BsonDocument("$and", new BsonArray
        {
            new BsonDocument("$eq", new BsonArray { "$" + state, ForumContentStates.PendingReview }),
            new BsonDocument("$eq", new BsonArray { "$" + nameof(ForumPostRecord.IsInquiry), true }),
        });
        PipelineDefinition<ForumPostRecord, ForumPostRecord> pipeline = new[]
        {
            new BsonDocument("$set", new BsonDocument
            {
                { state, ForumContentStates.Published },
                { first, new BsonDocument("$cond", new BsonArray
                    {
                        pendingInquiry, new BsonDocument("$ifNull", new BsonArray { "$" + first, "$$NOW" }), "$" + first,
                    }) },
            }),
        };
        return Builders<ForumPostRecord>.Update.Pipeline(pipeline);
    }

    private async Task ApplyCountOnceAsync(string postId, ForumReviewDecision decision, CancellationToken ct)
    {
        var filter = Builders<ForumPostRecord>.Filter;
        var pending = filter.Eq(x => x.Id, postId) & !filter.AnyEq(x => x.PendingReviewCounts!, decision.AuditId);
        var field = nameof(ForumPostRecord.PendingReviewCounts);
        var count = nameof(ForumPostRecord.CommentCount);
        var current = new BsonDocument("$ifNull", new BsonArray { "$" + count, 0 });
        var delta = new BsonDocument("$add", new BsonArray { current, decision.Approve ? 1 : -1 });
        // $add and the receipt are one write. Unrelated normal replies can still increment the same counter.
        PipelineDefinition<ForumPostRecord, ForumPostRecord> pipeline = new[]
        {
            new BsonDocument("$set", new BsonDocument
            {
                { count, new BsonDocument("$cond", new BsonArray { new BsonDocument("$lt", new BsonArray { delta, 0 }), 0, delta }) },
                { field, new BsonDocument("$setUnion", new BsonArray
                    {
                        new BsonDocument("$ifNull", new BsonArray { "$" + field, new BsonArray() }),
                        new BsonArray { decision.AuditId }
                    }) }
            })
        };
        await _posts.UpdateOneAsync(pending, Builders<ForumPostRecord>.Update.Pipeline(pipeline), cancellationToken: ct);
    }

    private static Task ClearReceiptAsync<T>(IMongoCollection<T> collection, string id, string auditId, CancellationToken ct)
    {
        // Remove this operation only. Omit the field completely after the last writer finishes.
        const string field = nameof(ForumPostRecord.PendingReviewCounts);
        var filter = Builders<T>.Filter.Eq("_id", id) & Builders<T>.Filter.AnyEq(field, auditId);
        var remaining = new BsonDocument("$setDifference", new BsonArray { "$" + field, new BsonArray { auditId } });
        var last = new BsonDocument("$eq", new BsonArray { new BsonDocument("$size", "$" + field), 1 });
        PipelineDefinition<T, T> pipeline = new[]
        {
            new BsonDocument("$set", new BsonDocument(field,
                new BsonDocument("$cond", new BsonArray { last, "$$REMOVE", remaining })))
        };
        return collection.UpdateOneAsync(filter, Builders<T>.Update.Pipeline(pipeline), cancellationToken: ct);
    }

    private void AddBoardMetadata(Dictionary<string, object> meta, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;

        // The queue stores either an id or a title. Only a unique match is safe
        // for audit feed filtering and the deleted-thread board fallback.
        var token = raw.Trim();
        var matches = _boards.Boards.Where(board =>
            string.Equals(board.Id?.Trim(), token, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(board.Title?.Trim(), token, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        if (matches.Length != 1 || string.IsNullOrWhiteSpace(matches[0].Id))
        {
            meta["queueBoard"] = raw;
            return;
        }

        meta["boardId"] = matches[0].Id.Trim();
        if (!string.IsNullOrWhiteSpace(matches[0].Title)) meta["board"] = matches[0].Title.Trim();
    }

    private ForumModerationAuditRecord Audit(ForumModerationQueueRecord row, ForumReviewDecision decision)
    {
        var meta = new Dictionary<string, object> { ["source"] = row.Source, ["status"] = row.Status };
        if (!string.IsNullOrWhiteSpace(row.Verdict)) meta["verdict"] = row.Verdict;
        if (row.Confidence is double confidence) meta["confidence"] = confidence;
        if (!string.IsNullOrWhiteSpace(row.Reason)) meta["reason"] = row.Reason;
        AddBoardMetadata(meta, row.BoardId);
        if (!string.IsNullOrWhiteSpace(row.PostId)) meta["postId"] = row.PostId;
        return new ForumModerationAuditRecord
        {
            Id = decision.AuditId, TargetType = row.TargetType, TargetId = row.TargetId,
            Action = decision.Approve ? ModerationAuditActions.ContentApprove : ModerationAuditActions.ContentReject,
            OperatorSub = decision.ActorSub, OccurredAtUtc = decision.DecidedAtUtc, Metadata = meta,
        };
    }
}
