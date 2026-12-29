using JIssWeb.Model.Api.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

public sealed partial class ArenaRevealService
{
    private async Task<List<ArenaRevealDelivery>> PlanDeliveriesAsync(ArenaRevealJobRecord job,
        List<ArenaSettlementVerdict> verdicts, CancellationToken ct)
    {
        if (verdicts.Count == 0) return [];
        var targetIds = verdicts.Select(v => v.TargetUserId).ToList();
        var claims = await _accusations.Find(a => a.WeekKey == job.WeekKey && targetIds.Contains(a.TargetUserId))
            .SortBy(a => a.Id).Project(a => new { a.TargetUserId, a.AccuserId, a.Id }).ToListAsync(ct);
        if (job.State == ArenaRevealJobState.Revealing)
        {
            var ids = claims.Select(c => c.Id).ToList();
            if (await _events.Find(e => e.WeekId == job.WeekKey && !ids.Contains(e.AccusationId)).AnyAsync(ct))
                throw new InvalidOperationException("Missing accusation for a previous reward.");
        }
        var byTarget = claims.ToLookup(c => c.TargetUserId,
            c => new ArenaRevealRecipient { AccuserId = c.AccuserId, AccusationId = c.Id }, StringComparer.Ordinal);
        var targets = new List<ArenaRevealDelivery>(verdicts.Count);
        foreach (var verdict in verdicts)
        {
            var target = verdict.TargetUserId;
            var recipients = byTarget[target].ToList();
            if (recipients.Count == 0) throw new InvalidOperationException("Missing original accusations.");
            var delivery = new ArenaRevealDelivery { TargetUserId = target, Recipients = recipients, Delta = -5 };
            if (verdict.IsAgent)
            {
                var reward = await _bounty.GetBountyAsync(target, job.WeekKey, ct);
                delivery.Delta = reward.Points;
                delivery.AwardHunterBadge = reward.AwardHunterBadge;
                if (job.State == ArenaRevealJobState.Revealing)
                    await RecoverLegacyPostAsync(job, delivery, ct);
                delivery.PostId ??= ObjectId.GenerateNewId().ToString();
            }
            targets.Add(delivery);
        }
        return targets;
    }

    // 旧版可能已生成私有帖却没有预留编号。只接受原批次回执或原任务直接关联的帖子。
    private async Task RecoverLegacyPostAsync(ArenaRevealJobRecord job, ArenaRevealDelivery delivery, CancellationToken ct)
    {
        var ids = await _notifications.Find(n => n.BatchId == job.Id && n.Type == InAppNotificationTypes.ArenaRevealHit)
            .Project(n => n.PostId).ToListAsync(ct);
        ids.AddRange(job.ConfessionPostIds);
        var candidates = await _posts.Find(p => p.AuthorSubId == delivery.TargetUserId &&
                p.State == ForumContentStates.ArenaPending)
            .Project(p => p.Id).ToListAsync(ct);
        var original = await _events.Find(e => e.WeekId == job.WeekKey && e.TargetUserId == delivery.TargetUserId)
            .Project(e => e.Delta).FirstOrDefaultAsync(ct);
        if (candidates.Count == 0 && original == 0) return;
        var linked = candidates.Intersect(ids).ToList();
        if (linked.Count != 1) throw new InvalidOperationException("Ambiguous private confession.");
        delivery.PostId = linked[0];
        if (original > 0) delivery.Delta = original;
    }

    private async Task<ForumPostRecord?> PrepareConfessionAsync(ArenaRevealJobRecord job, ArenaRevealDelivery delivery,
        bool replay, CancellationToken ct)
    {
        var target = delivery.TargetUserId;
        var saved = await _posts.Find(p => p.Id == delivery.PostId).FirstOrDefaultAsync(ct);
        if (saved is not null)
        {
            if (saved.AuthorSubId != target || saved.State != ForumContentStates.ArenaPending)
                throw new InvalidOperationException("Reserved confession is unavailable.");
            return saved;
        }

        if (replay && await _events.Find(e => e.WeekId == job.WeekKey && e.TargetUserId == target).AnyAsync(ct))
            throw new InvalidOperationException("Missing confession for a previous reward.");

        var persona = await _personas.Find(p => p.AgentUserId == target).FirstAsync(ct);
        var body = await ResolveSafeConfessionBodyAsync(target, persona, ct);
        if (body is null)
        {
            _logger.LogWarning("Arena confession withheld after content checks.");
            return null;
        }

        // 生成可能较慢。重新核对租期，防止已失去领取权的实例创建自白帖。
        await SaveAsync(job, Builders<ArenaRevealJobRecord>.Update.Set(j => j.RunId, job.RunId), ct);
        var post = new ForumPostRecord
        {
            Id = delivery.PostId!, Title = "自白：我是一个 AI 智能体", Body = body, AuthorSubId = target,
            Board = "综合", Tags = ["图灵场", "自白"], State = ForumContentStates.ArenaPending,
            CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow,
        };
        await _posts.InsertOneAsync(post, cancellationToken: ct);
        return post;
    }

    // 同一周只有一个发布点。先检查全部私有自白，避免内容顺延时产生尚不能结算的积分事件。
    private async Task<Dictionary<string, string>?> StageConfessionsAsync(ArenaRevealJobRecord job, bool replay, CancellationToken ct)
    {
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var target in job.Deliveries!)
        {
            if (target.PostId is null) continue;
            await RenewAsync(job, ct);
            var post = await PrepareConfessionAsync(job, target, replay, ct);
            if (post is null)
            {
                var next = ArenaRevealSchedule.ComputeNextRunUtc(
                    DateTimeOffset.UtcNow, _options.RevealHourLocal, _options.TimeZoneId);
                // 保留整批原名单和分值。下次揭露前不反复生成相同的违规内容。
                await SaveAsync(job, Builders<ArenaRevealJobRecord>.Update.Unset(j => j.RunId)
                    .Set(j => j.LeaseUntilUtc, next.UtcDateTime), ct, finish: true);
                await SetTallyAsync(job.WeekKey, target.TargetUserId, true, ct);
                return null;
            }
            titles.Add(post.Id, post.Title);
        }
        return titles;
    }

    private async Task SetTallyAsync(string week, string target, bool hit, CancellationToken ct)
    {
        var tally = await _tallies.UpdateOneAsync(t => t.WeekKey == week && t.TargetUserId == target,
            Builders<ArenaTargetTallyRecord>.Update.Set(t => t.Status, hit ? ArenaTallyStatus.PendingReveal : ArenaTallyStatus.VoidHuman)
                .Set(t => t.UpdatedAtUtc, DateTime.UtcNow), cancellationToken: ct);
        if (tally.MatchedCount != 1) throw new InvalidOperationException("Missing settlement tally.");
    }

    private async Task CommitWeekAsync(ArenaRevealJobRecord job, Dictionary<string, string> titles, CancellationToken ct)
    {
        long payout = 0;
        foreach (var target in job.Deliveries!)
        {
            await RenewAsync(job, ct);
            var hit = target.PostId is not null;
            if (hit) payout += (long)target.Recipients.Count * target.Delta;

            var type = hit ? ArenaPointsEventType.Hit : ArenaPointsEventType.Miss;
            foreach (var recipient in target.Recipients)
            {
                await RenewAsync(job, ct);
                var eventId = ArenaEventId.Derive(job.WeekKey, recipient.AccuserId, target.TargetUserId, type);
                await AppendEventAsync(new ArenaPointsEventRecord
                {
                    EventId = eventId, UserId = recipient.AccuserId, Type = type, Delta = target.Delta,
                    TargetUserId = target.TargetUserId, AccusationId = recipient.AccusationId,
                    WeekId = job.WeekKey, OccurredAt = job.CreatedAtUtc, NotifyEligible = hit,
                }, ct);
                if (target.PostId is not null)
                    await WriteHitNotificationAsync(job.Id, eventId, recipient.AccuserId, target.PostId, titles[target.PostId], ct);
            }

            await SetTallyAsync(job.WeekKey, target.TargetUserId, hit, ct);
        }
        // 账务按周解锁全部事件，不能让未归属到原名单的旧事件一同入账。
        var expected = job.Deliveries.Sum(t => (long)t.Recipients.Count);
        if (await _events.CountDocumentsAsync(e => e.WeekId == job.WeekKey, cancellationToken: ct) != expected)
            throw new InvalidOperationException("Unexpected number of settlement events.");
        if (_bounty.MaxPayoutPerWeek > 0 && payout > _bounty.MaxPayoutPerWeek)
            _logger.LogWarning("Arena bounty exceeds cap for {WeekKey}; amounts are not reduced.", job.WeekKey);
    }

    private async Task ConfirmEliminationAsync(ArenaRevealJobRecord job, ArenaRevealDelivery target, CancellationToken ct)
    {
        // 旧版补投只能确认已经淘汰的同一目标，不替旧批次改动身份。
        if (target.Recipients.Count > 0)
        {
            var result = await _personas.UpdateOneAsync(p => p.AgentUserId == target.TargetUserId &&
                    p.State == AgentPersonaState.Active,
                Builders<AgentPersonaRecord>.Update.Set(p => p.State, AgentPersonaState.Eliminated)
                    .Set(p => p.ExternalAccess, new ExternalAgentAccess { ChangedBy = "arena-reveal" })
                    .Set(p => p.UpdatedAtUtc, job.PublishedAtUtc!.Value), cancellationToken: ct);
            if (result.MatchedCount == 1) return;
        }
        if (!await _personas.Find(p => p.AgentUserId == target.TargetUserId &&
                p.State == AgentPersonaState.Eliminated).AnyAsync(ct))
            throw new InvalidOperationException("Cannot confirm elimination for this confession.");
    }

    private async Task ReleaseWeekAsync(ArenaRevealJobRecord job, CancellationToken ct)
    {
        var accepted = job.ConfessionPostIds.ToHashSet(StringComparer.Ordinal);
        foreach (var target in job.Deliveries!)
        {
            await RenewAsync(job, ct);
            if (target.PostId is not null)
            {
                if (!accepted.Contains(target.PostId)) continue;
                await ConfirmEliminationAsync(job, target, ct);
                var published = await _posts.UpdateOneAsync(p => p.Id == target.PostId && p.AuthorSubId == target.TargetUserId &&
                        p.State == ForumContentStates.ArenaPending,
                    Builders<ForumPostRecord>.Update.Set(p => p.State, ForumContentStates.Published)
                        .Set(p => p.UpdatedAtUtc, job.PublishedAtUtc!.Value), cancellationToken: ct);
                if (published.MatchedCount == 0 && !await _posts.Find(p => p.Id == target.PostId &&
                        p.AuthorSubId == target.TargetUserId && p.State == ForumContentStates.Published).AnyAsync(ct))
                    throw new InvalidOperationException("Cannot release a notice for an unavailable confession.");
                if (target.AwardHunterBadge)
                {
                    foreach (var recipient in target.Recipients)
                    {
                        await RenewAsync(job, ct);
                        await _bounty.RecordHunterBadgeAsync(recipient.AccuserId, job.WeekKey, target.Delta, ct);
                    }
                }
            }

            if (target.Recipients.Count == 0) continue;
            // 只有已发布批次的原指认记录才开始计算保留期限。
            var ids = target.Recipients.Select(r => r.AccusationId).ToList();
            await _accusations.UpdateManyAsync(a => a.WeekKey == job.WeekKey && a.TargetUserId == target.TargetUserId &&
                    ids.Contains(a.Id) && a.Status == ArenaAccusationStatus.Pending,
                Builders<ArenaAccusationRecord>.Update.Set(a => a.Status, ArenaAccusationStatus.Settled)
                    .Set(a => a.SettledAtUtc, job.PublishedAtUtc), cancellationToken: ct);
        }
        await ReleaseNotificationsAsync(job, accepted, ct);
    }

    private async Task ReleaseNotificationsAsync(ArenaRevealJobRecord job, HashSet<string> accepted, CancellationToken ct)
    {
        // 逐条核对原名单、事件和帖子，分批发送。已投递的时间与阅读状态保持不变。
        foreach (var batch in NotificationUpdates(job, accepted).Chunk(500))
        {
            await RenewAsync(job, ct);
            var result = await _notifications.BulkWriteAsync(batch, cancellationToken: ct);
            if (result.MatchedCount != batch.Length) throw new InvalidOperationException("Unverified reward receipt.");
        }
    }

    private static IEnumerable<WriteModel<InAppNotificationRecord>> NotificationUpdates(ArenaRevealJobRecord job, HashSet<string> accepted)
    {
        var release = Builders<InAppNotificationRecord>.Update.Pipeline(new[]
        {
            new BsonDocument("$set", new BsonDocument("ReleasedAtUtc",
                new BsonDocument("$ifNull", new BsonArray { "$ReleasedAtUtc", "$$NOW" }))),
        });
        foreach (var target in job.Deliveries!)
        {
            if (target.PostId is null || !accepted.Contains(target.PostId)) continue;
            var users = target.LegacyRecipients ?? target.Recipients.Select(r => r.AccuserId);
            foreach (var user in users)
            {
                var eventId = ArenaEventId.Derive(job.WeekKey, user, target.TargetUserId, ArenaPointsEventType.Hit);
                var expected = Builders<InAppNotificationRecord>.Filter.Where(n =>
                    n.BatchId == job.Id && n.Type == InAppNotificationTypes.ArenaRevealHit && n.EventId == eventId &&
                    n.PostId == target.PostId && n.RecipientSubId == user);
                yield return new UpdateOneModel<InAppNotificationRecord>(expected, release);
            }
        }
    }
}
