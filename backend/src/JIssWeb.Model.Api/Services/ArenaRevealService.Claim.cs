using JIssWeb.Model.Api.Models;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

public sealed partial class ArenaRevealService
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(15);

    private static FilterDefinition<ArenaRevealJobRecord> Recoverable(DateTime now)
    {
        var f = Builders<ArenaRevealJobRecord>.Filter;
        var unfinished = f.In(x => x.State, new[]
        {
            ArenaRevealJobState.Settling, ArenaRevealJobState.Settled, ArenaRevealJobState.Revealing,
        }) & f.Eq(x => x.PublishedAtUtc, null);
        var pendingDelivery = f.Eq(x => x.State, ArenaRevealJobState.Completed)
            & f.Ne(x => x.Deliveries, null) & f.Lte(x => x.PublishedAtUtc, now);
        // 兼容尚无租期的旧任务，给仍在运行的旧实例留出完成时间。
        var expired = f.Lte(x => x.LeaseUntilUtc, now)
            | (f.Eq(x => x.LeaseUntilUtc, null) & f.Lte(x => x.UpdatedAtUtc, now - LeaseDuration));
        return (unfinished | pendingDelivery) & expired;
    }

    public async Task<IReadOnlyList<string>> PendingWeeksAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var last = ArenaRevealSchedule.DueWeeks(now, _options.RevealHourLocal, _options.TimeZoneId, 1)[0];
        var due = Builders<ArenaRevealJobRecord>.Filter.Lte(x => x.WeekKey, last);
        var pending = await _jobs.Find(Recoverable(now.UtcDateTime) & due).SortBy(x => x.UpdatedAtUtc).Limit(12)
            .Project(x => x.WeekKey).ToListAsync(ct);
        await VerifyLegacyDeliveriesAsync(due, now.UtcDateTime, pending, ct);
        return pending;
    }

    // 旧版先写 completed 再放行通知和自白。仅由 Model 核对旧批次，账务不读取论坛隐私数据。
    private async Task VerifyLegacyDeliveriesAsync(FilterDefinition<ArenaRevealJobRecord> due, DateTime now,
        List<string> pending, CancellationToken ct)
    {
        var f = Builders<ArenaRevealJobRecord>.Filter;
        var legacy = due & f.Eq(j => j.State, ArenaRevealJobState.Completed) & f.Lte(j => j.PublishedAtUtc, now)
            & f.Lte(j => j.UpdatedAtUtc, now - LeaseDuration) & f.Eq(j => j.RunId, null)
            & f.Exists(j => j.Deliveries, false) & f.Exists(j => j.DeliveredAtUtc, false);
        using var cursor = await _jobs.Find(legacy, new FindOptions { BatchSize = 64 })
            .SortBy(j => j.UpdatedAtUtc)
            .Project(j => new { j.Id, j.WeekKey, j.ConfessionPostIds, j.UpdatedAtUtc }).ToCursorAsync(ct);
        while (await cursor.MoveNextAsync(ct))
        {
            var rows = cursor.Current.ToList();
            if (rows.Count == 0) continue;
            var ids = rows.Select(j => j.Id).ToArray();
            var postIds = rows.SelectMany(j => j.ConfessionPostIds).ToArray();
            var waiting = (await _notifications.Find(n => ids.Contains(n.BatchId) && n.ReleasedAtUtc == null)
                .Project(n => n.BatchId).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
            var hidden = (await _posts.Find(p => postIds.Contains(p.Id) && p.State == ForumContentStates.ArenaPending)
                .Project(p => p.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
            var confirmed = new List<WriteModel<ArenaRevealJobRecord>>();
            foreach (var row in rows)
            {
                if (waiting.Contains(row.Id))
                {
                    if (pending.Count < 12) pending.Add(row.WeekKey);
                    continue;
                }
                if (row.ConfessionPostIds.Any(hidden.Contains)) continue;
                confirmed.Add(new UpdateOneModel<ArenaRevealJobRecord>(
                    legacy & f.Eq(j => j.Id, row.Id) & f.Eq(j => j.UpdatedAtUtc, row.UpdatedAtUtc),
                    Builders<ArenaRevealJobRecord>.Update.Set(j => j.DeliveredAtUtc, now)));
            }
            if (confirmed.Count > 0) await _jobs.BulkWriteAsync(confirmed, cancellationToken: ct);
        }
    }

    public async Task<ClaimOutcome> TryClaimWeekAsync(string weekKey, CancellationToken cancellationToken = default) =>
        await AcquireAsync(weekKey, cancellationToken) is null ? ClaimOutcome.NotOwned : ClaimOutcome.Owned;

    private async Task<ArenaRevealJobRecord?> AcquireAsync(string weekKey, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var job = new ArenaRevealJobRecord
        {
            WeekKey = weekKey, RunId = Guid.NewGuid().ToString("N"), LeaseUntilUtc = now + LeaseDuration,
            CreatedAtUtc = now, UpdatedAtUtc = now,
        };
        try
        {
            await _jobs.InsertOneAsync(job, cancellationToken: ct);
            return job;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000)
        {
            var claimed = await _jobs.FindOneAndUpdateAsync(
                Builders<ArenaRevealJobRecord>.Filter.Eq(j => j.WeekKey, weekKey) & Recoverable(now),
                Builders<ArenaRevealJobRecord>.Update.Set(j => j.RunId, job.RunId)
                    .Set(j => j.LeaseUntilUtc, job.LeaseUntilUtc).Set(j => j.UpdatedAtUtc, now),
                new FindOneAndUpdateOptions<ArenaRevealJobRecord> { ReturnDocument = ReturnDocument.After }, ct);
            return claimed ?? await ClaimLegacyDeliveryAsync(job, now, ct);
        }
    }

    // 旧版本的 completed 没有待投递标记。只有旧批次仍留有可完整核对的未释放通知才接管。
    private async Task<ArenaRevealJobRecord?> ClaimLegacyDeliveryAsync(
        ArenaRevealJobRecord owner, DateTime now, CancellationToken ct)
    {
        var cutoff = now - LeaseDuration;
        var original = await _jobs.Find(j => j.WeekKey == owner.WeekKey && j.State == ArenaRevealJobState.Completed
                && j.PublishedAtUtc <= now && j.UpdatedAtUtc <= cutoff && j.Deliveries == null && j.DeliveredAtUtc == null && j.RunId == null)
            .FirstOrDefaultAsync(ct);
        if (original is null || original.ConfessionPostIds.Count == 0) return null;

        var pending = await _notifications.Find(n => n.BatchId == original.Id && n.ReleasedAtUtc == null)
            .Project(n => new { n.EventId, n.Type, n.PostId, n.RecipientSubId }).ToListAsync(ct);
        if (pending.Count == 0) return null;
        var authors = await _posts.Find(p => original.ConfessionPostIds.Contains(p.Id) &&
                (p.State == ForumContentStates.ArenaPending || p.State == ForumContentStates.Published))
            .Project(p => new { p.Id, p.AuthorSubId, p.State }).ToListAsync(ct);
        // 未关联任何原始回执的私有自白不能随同其余回执一起标记完成。
        var linked = pending.Select(n => n.PostId).ToHashSet(StringComparer.Ordinal);
        if (authors.Any(p => p.State == ForumContentStates.ArenaPending && !linked.Contains(p.Id))) return null;
        var targets = authors.ToDictionary(p => p.Id, p => p.AuthorSubId);
        var hits = await _events.Find(e => e.WeekId == owner.WeekKey && e.Type == ArenaPointsEventType.Hit)
            .Project(e => new { e.EventId, e.UserId, e.TargetUserId }).ToListAsync(ct);
        var evidence = hits.Select(h => (h.EventId, h.UserId, h.TargetUserId)).ToHashSet();
        foreach (var notice in pending)
        {
            if (notice.Type != InAppNotificationTypes.ArenaRevealHit || notice.EventId is null
                || !targets.TryGetValue(notice.PostId, out var target)
                || !evidence.Contains((notice.EventId, notice.RecipientSubId, target))
                || notice.EventId != ArenaEventId.Derive(owner.WeekKey, notice.RecipientSubId, target, ArenaPointsEventType.Hit)) return null;
        }

        // 原流程已完成对指认、徽章和身份的写入。只保留能关联待投递回执的自白帖。
        var work = pending.GroupBy(n => n.PostId).Select(group => new ArenaRevealDelivery
        {
            PostId = group.Key, TargetUserId = targets[group.Key],
            LegacyRecipients = group.Select(n => n.RecipientSubId).ToList(),
        }).ToList();
        return await _jobs.FindOneAndUpdateAsync(j => j.Id == original.Id && j.State == ArenaRevealJobState.Completed
                && j.UpdatedAtUtc == original.UpdatedAtUtc && j.Deliveries == null && j.DeliveredAtUtc == null && j.RunId == null,
            Builders<ArenaRevealJobRecord>.Update.Set(j => j.RunId, owner.RunId).Set(j => j.LeaseUntilUtc, owner.LeaseUntilUtc)
                .Set(j => j.UpdatedAtUtc, now).Set(j => j.Deliveries, work),
            new FindOneAndUpdateOptions<ArenaRevealJobRecord> { ReturnDocument = ReturnDocument.After }, ct);
    }

    private async Task SaveAsync(ArenaRevealJobRecord job, UpdateDefinition<ArenaRevealJobRecord> change,
        CancellationToken ct, bool finish = false)
    {
        var now = DateTime.UtcNow;
        var update = change.Set(j => j.UpdatedAtUtc, now);
        if (!finish) update = update.Set(j => j.LeaseUntilUtc, now + LeaseDuration);
        var result = await _jobs.UpdateOneAsync(j => j.Id == job.Id && j.RunId == job.RunId &&
            j.State == job.State && j.LeaseUntilUtc > now, update, cancellationToken: ct);
        if (result.MatchedCount == 0) throw new InvalidOperationException("Reveal claim expired.");
        job.UpdatedAtUtc = now;
    }

    private async Task RenewAsync(ArenaRevealJobRecord job, CancellationToken ct)
    {
        if (DateTime.UtcNow - job.UpdatedAtUtc >= LeaseDuration / 3)
            await SaveAsync(job, Builders<ArenaRevealJobRecord>.Update.Set(j => j.RunId, job.RunId), ct);
    }

    private async Task RelinquishAsync(ArenaRevealJobRecord job, CancellationToken ct)
    {
        try
        {
            var now = DateTime.UtcNow;
            await _jobs.UpdateOneAsync(j => j.Id == job.Id && j.RunId == job.RunId,
                Builders<ArenaRevealJobRecord>.Update.Unset(j => j.RunId).Set(j => j.LeaseUntilUtc, now)
                    .Set(j => j.UpdatedAtUtc, now), cancellationToken: ct);
        }
        catch (MongoException ex)
        {
            // 无法主动交还时，由下一轮在原租期届满后接手。
            _logger.LogWarning("Arena reveal claim retained until expiry ({ErrorType}).", ex.GetType().Name);
        }
    }
}
