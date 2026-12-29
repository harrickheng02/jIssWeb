using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

/// <summary>
/// 图灵场单周揭露编排服务（G4 调度 + G5 prepare + G6 commit）。
/// 核心职责：
/// 1) weekKey 原子领取（唯一索引防止重复建批，过期任务由新实例续跑，D13）；
/// 2) prepare：只读批量判 accountType（查 agent_personas）→ 不可变结算计划 → state=settled，零对外副作用；
/// 3) commit：预留自白帖与获奖名单 → 私有帖子、积分事件、tally / 通知
///    （uniq_eventId 幂等）→ 单 CAS 置 completed（唯一对外可见性门禁）→ 身份与徽章、翻帖和通知；
/// 4) 批次状态机 settling → settled → revealing → completed 分阶段幂等，失败保留 in-progress 由续跑接管。
/// </summary>
public sealed partial class ArenaRevealService : IArenaRevealService
{
    private readonly IMongoCollection<ArenaRevealJobRecord> _jobs;
    private readonly IMongoCollection<ArenaSettlementPlanRecord> _plans;
    private readonly IMongoCollection<ArenaTargetTallyRecord> _tallies;
    private readonly IMongoCollection<ArenaAccusationRecord> _accusations;
    private readonly IMongoCollection<ArenaPointsEventRecord> _events;
    private readonly IMongoCollection<InAppNotificationRecord> _notifications;
    private readonly IMongoCollection<AgentPersonaRecord> _personas;
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly ArenaRevealOptions _options;
    private readonly IArenaConfessionGenerator _confessionGenerator;
    private readonly IForumBlockedWordFilter _blockedWords;
    private readonly ILogger<ArenaRevealService> _logger;
    private readonly IArenaBountyService _bounty;
    private readonly IContentModerationGate? _moderation;

    public ArenaRevealService(
        IMongoClient mongoClient,
        IOptions<MongoSettings> mongoOptions,
        IOptions<ArenaRevealOptions> arenaOptions,
        IArenaConfessionGenerator confessionGenerator,
        IForumBlockedWordFilter blockedWords,
        ILogger<ArenaRevealService> logger,
        IArenaBountyService bountyService,
        IContentModerationGate? moderation = null)
    {
        var db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _jobs = db.GetCollection<ArenaRevealJobRecord>(ArenaMongoSetup.RevealJobsCollectionName);
        _plans = db.GetCollection<ArenaSettlementPlanRecord>(ArenaMongoSetup.SettlementPlansCollectionName);
        _tallies = db.GetCollection<ArenaTargetTallyRecord>(ArenaMongoSetup.TalliesCollectionName);
        _accusations = db.GetCollection<ArenaAccusationRecord>(ArenaMongoSetup.AccusationsCollectionName);
        _events = db.GetCollection<ArenaPointsEventRecord>(ArenaMongoSetup.PointsEventsCollectionName);
        _notifications = db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);
        _personas = db.GetCollection<AgentPersonaRecord>(AgentMongoSetup.PersonasCollectionName);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _options = arenaOptions.Value;
        _confessionGenerator = confessionGenerator;
        _blockedWords = blockedWords;
        _logger = logger;
        _bounty = bountyService;
        _moderation = moderation;
    }

    public async Task<RevealOutcome> RevealWeekAsync(string weekKey, CancellationToken cancellationToken = default)
    {
        var job = await AcquireAsync(weekKey, cancellationToken);
        if (job is null) return RevealOutcome.Skipped;

        try
        {
            if (job.State != ArenaRevealJobState.Completed && !await SettleAsync(job, cancellationToken))
                return RevealOutcome.Skipped;

            await ReleaseWeekAsync(job, cancellationToken);
            // 已完成且无临时投递记录是终态。之后同一周不再重新结算或重置通知时间。
            await SaveAsync(job, Builders<ArenaRevealJobRecord>.Update.Unset(j => j.Deliveries)
                .Set(j => j.DeliveredAtUtc, DateTime.UtcNow).Unset(j => j.RunId).Unset(j => j.LeaseUntilUtc), cancellationToken, finish: true);
            _logger.LogInformation("Arena reveal week {WeekKey} released.", weekKey);
            return RevealOutcome.Processed;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 数据库错误可能含索引键与指认对象，不输出原始异常。
            _logger.LogError("Arena reveal week {WeekKey} deferred ({ErrorType}).", weekKey, ex.GetType().Name);
            await RelinquishAsync(job, cancellationToken);
            return RevealOutcome.Skipped;
        }
    }

    private async Task<bool> SettleAsync(ArenaRevealJobRecord job, CancellationToken ct)
    {
        var update = Builders<ArenaRevealJobRecord>.Update;
        var replay = job.State == ArenaRevealJobState.Revealing;
        if (job.Deliveries is null)
        {
            var plan = await _plans.Find(p => p.WeekKey == job.WeekKey).FirstOrDefaultAsync(ct);
            if (plan is null)
            {
                if (job.State != ArenaRevealJobState.Settling)
                    throw new InvalidOperationException("Missing settlement plan.");
                try
                {
                    await _bounty.ComputeWeekAsync(job.WeekKey, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogWarning("Arena bounty computation deferred ({ErrorType}).", ex.GetType().Name);
                }
                plan = await PrepareWeekAsync(job.WeekKey, ct);
            }

            // 进入 settled 的同时冻结原获奖人和金额。旧 revealing 任务只能补齐名单，不能回退阶段。
            var deliveries = await PlanDeliveriesAsync(job, plan.Verdicts, ct);
            var state = replay ? ArenaRevealJobState.Revealing : ArenaRevealJobState.Settled;
            await SaveAsync(job, update.Set(j => j.State, state).Set(j => j.Deliveries, deliveries), ct);
            job.Deliveries = deliveries;
            job.State = state;
        }

        if (job.State == ArenaRevealJobState.Settled)
        {
            await SaveAsync(job, update.Set(j => j.State, ArenaRevealJobState.Revealing), ct);
            job.State = ArenaRevealJobState.Revealing;
        }

        var titles = await StageConfessionsAsync(job, replay, ct);
        if (titles is null) return false;
        await CommitWeekAsync(job, titles, ct);
        var postIds = titles.Keys.ToList();
        // 唯一发布点。对外身份、徽章、自白帖与通知都在这次写入成功之后才释放。
        var now = DateTime.UtcNow;
        await SaveAsync(job, update.Set(j => j.State, ArenaRevealJobState.Completed)
            .Set(j => j.PublishedAtUtc, now).Set(j => j.ConfessionPostIds, postIds)
            .Set(j => j.ProcessedCount, job.Deliveries.Count), ct);
        job.ConfessionPostIds = postIds;
        job.State = ArenaRevealJobState.Completed;
        job.PublishedAtUtc = now;
        return true;
    }

    /// <summary>
    /// prepare：只读批量判 accountType → 不可变结算计划。零对外副作用。
    /// 批量查询失败则抛出异常 → 调用方不落盘、整批不结算、可从断点续跑（D5）。
    /// </summary>
    private async Task<ArenaSettlementPlanRecord> PrepareWeekAsync(string weekKey, CancellationToken cancellationToken)
    {
        var targets = await _tallies.Find(t => t.WeekKey == weekKey && t.Status == ArenaTallyStatus.ThresholdReached)
            .Project(t => t.TargetUserId).ToListAsync(cancellationToken);
        var agents = targets.Count == 0 ? new HashSet<string>(StringComparer.Ordinal) :
            (await _personas.Find(p => targets.Contains(p.AgentUserId)).Project(p => p.AgentUserId)
                .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var verdicts = targets.Select(target => new ArenaSettlementVerdict
        {
            TargetUserId = target,
            IsAgent = agents.Contains(target),
            Verdict = agents.Contains(target) ? ArenaPointsEventType.Hit : ArenaPointsEventType.Miss,
        }).ToList();

        var plan = new ArenaSettlementPlanRecord { WeekKey = weekKey, Verdicts = verdicts };
        try
        {
            await _plans.InsertOneAsync(plan, cancellationToken: cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000)
        {
            // 计划已存在（prepare 幂等）：读取既有计划，不重复判定。
            var existing = await _plans.Find(Builders<ArenaSettlementPlanRecord>.Filter.Eq(p => p.WeekKey, weekKey))
                .FirstAsync(cancellationToken);
            return existing;
        }

        return plan;
    }

    /// <summary>
    /// 解析经内容安全校验的自白帖正文（D8 P0）。LLM 生成的 body 若被屏蔽词命中则降级为静态模板；
    /// 静态模板仍命中则返回 null，由调用方保留 pending_reveal 顺延。
    /// </summary>
    private async Task<string?> ResolveSafeConfessionBodyAsync(string targetUserId, AgentPersonaRecord persona, CancellationToken cancellationToken)
    {
        const string title = "自白：我是一个 AI 智能体";
        var generation = await _confessionGenerator.GenerateAsync(persona, cancellationToken);
        var body = generation.Body;
        var fallback = _blockedWords.Evaluate(title, body) != BlockedWordEvaluation.Pass;
        // AI 版主异常沿用直写路径的放行规则，屏蔽词校验异常必须交给结算重试处理。
        if (!fallback && _moderation is not null)
        {
            try
            {
                var decision = await _moderation.EvaluateAsync(new ModerationRequest(
                    "post", "", "", "综合", "", title, body) { PrivatePreview = true }, cancellationToken);
                fallback = decision.State == ForumContentStates.PendingReview;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Arena confession moderation failed ({ErrorType}). Keeping generated body.", ex.GetType().Name);
            }
        }

        if (!fallback) return body;
        _logger.LogWarning("Arena confession failed content checks. Falling back to static template.");
        var template = ArenaConfessionTemplate.StaticBody(targetUserId);
        return _blockedWords.Evaluate(title, template) == BlockedWordEvaluation.Pass ? template : null;
    }

    private async Task AppendEventAsync(ArenaPointsEventRecord ev, CancellationToken cancellationToken)
    {
        try
        {
            await _events.InsertOneAsync(ev, cancellationToken: cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000)
        {
            // 唯一键冲突只证明有同名记录。金额或归属冲突时不能把错误事件随整批公开。
            if (!await _events.Find(e => e.EventId == ev.EventId && e.WeekId == ev.WeekId &&
                e.UserId == ev.UserId && e.TargetUserId == ev.TargetUserId && e.AccusationId == ev.AccusationId &&
                e.Type == ev.Type && e.Delta == ev.Delta && e.NotifyEligible == ev.NotifyEligible)
                .AnyAsync(cancellationToken)) throw;
        }
    }

    private async Task WriteHitNotificationAsync(string jobId, string eventId, string recipientSubId, string postId, string title, CancellationToken cancellationToken)
    {
        var notif = new InAppNotificationRecord
        {
            Id = ObjectId.GenerateNewId().ToString(),
            RecipientSubId = recipientSubId,
            Type = InAppNotificationTypes.ArenaRevealHit,
            EventId = eventId,
            BatchId = jobId,
            PostId = postId,
            PostTitle = title,
            ActorSubId = "",
            CreatedAtUtc = DateTime.UtcNow,
        };
        try
        {
            await _notifications.InsertOneAsync(notif, cancellationToken: cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000)
        {
            // 重放只能复用同一事件、原收件人和原帖的回执。
            if (!await _notifications.Find(n => n.EventId == eventId && n.BatchId == jobId &&
                n.RecipientSubId == recipientSubId && n.PostId == postId && n.Type == InAppNotificationTypes.ArenaRevealHit)
                .AnyAsync(cancellationToken)) throw;
        }
    }
}
