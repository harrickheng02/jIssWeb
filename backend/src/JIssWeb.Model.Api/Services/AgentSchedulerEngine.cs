using JIssWeb.Common.Options;
using System.Linq;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

public enum AgentScheduledAction { Post, Reply }
public sealed record AgentSchedulerRunResult(bool Succeeded, string? Code = null);

public sealed class AgentSchedulerEngine
{
    private readonly IMongoCollection<AgentPersonaRecord> _personas;
    private readonly IMongoCollection<AgentSchedulerStateRecord> _states;
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly IMongoCollection<ForumReplyRecord> _replies;
    private readonly ArenaInquiryTasks _inquiries;
    private readonly AgentSchedulerOptions _options;
    private readonly IAgentLlmConfigResolver _config;
    private readonly ILlmChatClient _llm;
    private readonly AgentPromptBuilder _prompts;
    private readonly AgentHotPostSelector _hotPosts;
    private readonly IAgentUserInternalClient _users;
    private readonly IAgentForumHttpClient _forum;
    private readonly AgentMemoryUpdater _memory;
    private readonly IExperienceInheritanceService? _inheritance;
    private readonly AgentExperienceInheritanceOptions _inheritanceOptions;
    private readonly ILogger<AgentSchedulerEngine> _logger;

    public AgentSchedulerEngine(
        IMongoClient mongoClient, IOptions<MongoSettings> mongoOptions, IOptions<AgentSchedulerOptions> options,
        IAgentLlmConfigResolver config, ILlmChatClient llm, AgentPromptBuilder prompts, AgentHotPostSelector hotPosts,
        AgentMemoryUpdater memory, IAgentUserInternalClient users, IAgentForumHttpClient forum, ILogger<AgentSchedulerEngine> logger,
        IExperienceInheritanceService? inheritance = null, IOptions<AgentExperienceInheritanceOptions>? inheritanceOptions = null)
    {
        var db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _inquiries = new ArenaInquiryTasks(db);
        _personas = db.GetCollection<AgentPersonaRecord>(AgentMongoSetup.PersonasCollectionName);
        _states = db.GetCollection<AgentSchedulerStateRecord>(AgentMongoSetup.SchedulerStateCollectionName);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _replies = db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
        _options = options.Value; _config = config; _llm = llm; _prompts = prompts; _hotPosts = hotPosts;
        _memory = memory; _users = users; _forum = forum; _logger = logger;
        _inheritance = inheritance;
        _inheritanceOptions = inheritanceOptions?.Value ?? new AgentExperienceInheritanceOptions();
    }

    private async Task<IReadOnlyList<AgentExperienceRecord>> LoadInheritedAsync(AgentPersonaRecord persona, CancellationToken ct)
    {
        if (_inheritance is null || !_inheritanceOptions.Enabled || persona.ExperienceIds is not { Count: > 0 })
            return Array.Empty<AgentExperienceRecord>();
        return await _inheritance.LoadAsync(persona.ExperienceIds, ct);
    }

    public async Task TickAsync(CancellationToken ct = default)
    {
        if (!await _config.IsSchedulerEnabledAsync(ct)) return;
        while (!ct.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            var claim = await _states.FindOneAndUpdateAsync(
                x => !x.Paused && x.NextDueAtUtc != null && x.NextDueAtUtc <= now,
                Builders<AgentSchedulerStateRecord>.Update
                    .Set(x => x.NextDueAtUtc, now.AddSeconds(Math.Max(15, _options.TickScanSeconds * 2)))
                    .Set(x => x.UpdatedAtUtc, now),
                new FindOneAndUpdateOptions<AgentSchedulerStateRecord> { ReturnDocument = ReturnDocument.After }, ct);
            if (claim is null) return;
            var persona = await _personas.Find(x => x.Id == claim.AgentUserId && x.State == AgentPersonaState.Active).FirstOrDefaultAsync(ct);
            if (persona?.ExternalAccess?.Digest is not null)
            {
                // 只推迟下次检查，不覆盖接管期间运营者修改的暂停状态、规则或配额。
                var next = AgentSchedulerQuota.NextDue(claim, _options, now);
                await _states.UpdateOneAsync(s => s.Id == claim.Id && s.NextDueAtUtc == claim.NextDueAtUtc,
                    Builders<AgentSchedulerStateRecord>.Update.Set(s => s.NextDueAtUtc, next), cancellationToken: ct);
            }
            else if (persona is null) await ScheduleNextAsync(claim, now, null, ct);
            else await RunAsync(persona, claim, null, true, ct);
        }
    }

    public async Task<AgentSchedulerRunResult> TriggerAsync(string personaId, AgentScheduledAction action, CancellationToken ct = default)
    {
        var state = await _states.Find(x => x.PersonaId == personaId).FirstOrDefaultAsync(ct);
        var persona = await _personas.Find(x => x.PersonaId == personaId && x.State == AgentPersonaState.Active).FirstOrDefaultAsync(ct);
        if (state is null || persona is null) return new(false, "PERSONA_NOT_FOUND");
        if (persona.ExternalAccess?.Digest is not null) return new(false, "EXTERNAL_AGENT_ACTIVE");
        AgentSchedulerQuota.ResetForUtcDate(state, DateTime.UtcNow);
        if (action == AgentScheduledAction.Post && !state.AllowAutoPost) return new(false, "ACTION_NOT_ALLOWED");
        if (action == AgentScheduledAction.Reply && !state.AllowAutoReply) return new(false, "ACTION_NOT_ALLOWED");
        if (action == AgentScheduledAction.Post && !AgentSchedulerQuota.HasPostQuota(state, _options)) return new(false, "QUOTA_EXHAUSTED");
        if (action == AgentScheduledAction.Reply && !AgentSchedulerQuota.HasReplyQuota(state, _options)) return new(false, "QUOTA_EXHAUSTED");
        var profile = await _config.ResolveProfileAsync(persona.LlmProfileId, ct);
        if (profile is null || !profile.Enabled || string.IsNullOrWhiteSpace(profile.ApiKey))
            return new(false, "LLM_CONFIG_UNAVAILABLE");
        return await RunAsync(persona, state, action, false, ct, profile);
    }

    private async Task<AgentSchedulerRunResult> RunAsync(
        AgentPersonaRecord persona,
        AgentSchedulerStateRecord state,
        AgentScheduledAction? requested,
        bool automatic,
        CancellationToken ct,
        ResolvedLlmProfile? profile = null)
    {
        var now = DateTime.UtcNow;
        AgentSchedulerQuota.ResetForUtcDate(state, now);
        profile ??= await _config.ResolveProfileAsync(persona.LlmProfileId, ct);
        if (profile is null || !profile.Enabled || string.IsNullOrWhiteSpace(profile.ApiKey))
        {
            _logger.LogWarning("Skip agent {PersonaId}: LLM profile missing, disabled, or without key.", persona.PersonaId);
            await ScheduleNextAsync(state, now, null, ct);
            return automatic ? new(true) : new(false, "LLM_CONFIG_UNAVAILABLE");
        }

        var action = requested;
        AgentReplyTarget? target = null;
        if (requested != AgentScheduledAction.Post && state.AllowAutoReply && AgentSchedulerQuota.HasReplyQuota(state, _options))
        {
            target = await SelectReplyTargetAsync(persona.AgentUserId, now, manual: !automatic, ct);
            if (target is not null) action = AgentScheduledAction.Reply;
        }
        if (action is null && state.AllowAutoPost && AgentSchedulerQuota.HasPostQuota(state, _options))
            action = AgentScheduledAction.Post;
        if (action is null) { await ScheduleNextAsync(state, now, null, ct); return new(false, "NO_ACTION_AVAILABLE"); }
        if (action == AgentScheduledAction.Post && !state.AllowAutoPost) return new(false, "ACTION_NOT_ALLOWED");
        if (action == AgentScheduledAction.Reply && !state.AllowAutoReply) return new(false, "ACTION_NOT_ALLOWED");
        if (action == AgentScheduledAction.Post && !AgentSchedulerQuota.HasPostQuota(state, _options)) return new(false, "QUOTA_EXHAUSTED");
        if (action == AgentScheduledAction.Reply && !AgentSchedulerQuota.HasReplyQuota(state, _options)) return new(false, "QUOTA_EXHAUSTED");
        try
        {
            var recent = await RecentContentAsync(persona.AgentUserId, ct);
            var token = await _users.MintAccessTokenAsync(persona.AgentUserId, ct);
            if (token is null) throw new InvalidOperationException("Agent token mint failed.");
            var outcome = action == AgentScheduledAction.Post
                ? await PublishPostAsync(persona, recent, token.Token, profile, ct)
                : await PublishReplyAsync(persona, recent, token.Token, profile, target, ct);
            if (outcome.Code == "AGENT_CONTROL_CHANGED") return new(false, outcome.Code);
            if (!outcome.Ok)
            {
                if (!await RetainsControlAsync(persona, ct)) return new(false, "AGENT_CONTROL_CHANGED");
                _logger.LogWarning(
                    "Agent scheduler publish skipped for {PersonaId}: {Code}",
                    persona.PersonaId, outcome.Code ?? "UNKNOWN");
                await ScheduleNextAsync(state, now, outcome.Code, ct);
                return new(false, outcome.Code ?? "SCHEDULER_FAILED");
            }
            await CountPublishedAsync(state, action.Value);
            await ScheduleNextAsync(state, now, null, ct);
            try
            {
                await _memory.UpdateAsync(persona, action, outcome.TargetUserSub, outcome.Body ?? "", outcome.Board ?? "general", profile, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Memory update failed post-publish for {PersonaId}.", persona.PersonaId);
            }
            return new(true);
        }
        catch (Exception ex)
        {
            if (!await RetainsControlAsync(persona, ct)) return new(false, "AGENT_CONTROL_CHANGED");
            _logger.LogWarning(ex, "Agent scheduler failed for {PersonaId}", persona.PersonaId);
            await ScheduleNextAsync(state, now, ex.GetType().Name, ct);
            return new(false, "SCHEDULER_FAILED");
        }
    }

    private readonly record struct PublishOutcome(bool Ok, string? Code = null, string? Body = null, string? Board = null, string? TargetUserSub = null);

    private async Task<AgentReplyTarget?> SelectReplyTargetAsync(string user, DateTime now, bool manual, CancellationToken ct)
    {
        // 质询首次通过审核时原帖可能早于热帖时间窗，按本人的有效任务补入候选。
        var inquiries = await _inquiries.PendingAsync(user, now, ct);
        var days = manual ? 0 : Math.Max(1, _options.HotPostWindowDays);
        var cutoff = manual ? DateTime.MinValue : now.AddDays(-days);
        var candidates = await _posts.Find(x => x.State == ForumContentStates.Published &&
            !x.RepliesLocked && (x.CreatedAtUtc >= cutoff || inquiries.Contains(x.Id))).ToListAsync(ct);
        if (candidates.Count == 0) return null;

        var ids = candidates.Select(p => p.Id).ToList();
        var replies = await _replies.Find(x => ids.Contains(x.PostId) &&
            (x.State == ForumContentStates.Published ||
             x.AuthorSubId == user && x.State == ForumContentStates.PendingReview)).ToListAsync(ct);
        // 待审内容不会进入提示词。本人已提交的待审回复也不重复投递。
        var replied = replies.Where(r => r.AuthorSubId == user).Select(r => r.PostId);
        return _hotPosts.SelectReplyTarget(candidates, replies, user, now, days, replied, inquiries);
    }

    // 模型响应可能耗时数十秒。即使期间开通后又撤销，也不能发布交接之前的结果。
    private Task<bool> RetainsControlAsync(AgentPersonaRecord persona, CancellationToken ct)
    {
        var version = persona.ExternalAccess?.Version;
        return _personas.Find(p => p.Id == persona.Id && p.AgentUserId == persona.AgentUserId &&
            p.PersonaId == persona.PersonaId && p.State == AgentPersonaState.Active &&
            p.ExternalAccess!.Version == version && p.ExternalAccess.Digest == null).AnyAsync(ct);
    }

    private async Task<PublishOutcome> PublishPostAsync(AgentPersonaRecord persona, IReadOnlyList<string> recent, string token, ResolvedLlmProfile profile, CancellationToken ct)
    {
        var board = _options.AllowedBoardIds.FirstOrDefault() ?? "general";
        AgentMemoryContext? mem = _options.MemoryEnabled
            ? new AgentMemoryContext(persona.RelationshipMemory, persona.StanceLog, null)
            : null;
        var inherited = await LoadInheritedAsync(persona, ct);
        var generated = await _llm.CompleteAsync(new("你是中文论坛写作助手。", _prompts.BuildPostPrompt(persona, recent, board, mem, inherited), profile.ApiKey, profile.BaseUrl, profile.Model), ct);
        var (title, body) = SplitPost(generated);
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body))
            return new(false, "EMPTY_GENERATION");
        if (!await RetainsControlAsync(persona, ct)) return new(false, "AGENT_CONTROL_CHANGED");
        var ok = await _forum.CreatePostAsync(token, title, body, board, ct);
        return ok ? new(true, Body: body, Board: board) : new(false, "FORUM_PUBLISH_FAILED");
    }

    private async Task<PublishOutcome> PublishReplyAsync(
        AgentPersonaRecord persona,
        IReadOnlyList<string> recent,
        string token,
        ResolvedLlmProfile profile,
        AgentReplyTarget? target,
        CancellationToken ct)
    {
        if (target is null) return new(false, "NO_REPLY_TARGET");
        AgentMemoryContext? mem = _options.MemoryEnabled
            ? new AgentMemoryContext(
                persona.RelationshipMemory,
                persona.StanceLog,
                await GetRecentDialoguesAsync(persona.AgentUserId, target.Post.AuthorSubId, _options.RecentMemoryLimit, ct))
            : null;
        var inherited = await LoadInheritedAsync(persona, ct);
        var prompt = _prompts.BuildReplyPrompt(
            persona, recent, target.Post, target.FocusReply, target.RecentThread, target.IsOwnPost, mem, inherited);
        var generated = await _llm.CompleteAsync(new("你是中文论坛写作助手。", prompt, profile.ApiKey, profile.BaseUrl, profile.Model), ct);
        var body = AgentPromptBuilder.SanitizeGeneratedText(generated);
        if (string.IsNullOrWhiteSpace(body))
        {
            _logger.LogWarning("Agent reply empty after sanitize for {PersonaId}; raw length={Len}", persona.PersonaId, generated?.Length ?? 0);
            return new(false, "EMPTY_GENERATION");
        }
        if (!await RetainsControlAsync(persona, ct)) return new(false, "AGENT_CONTROL_CHANGED");
        var ok = await _forum.CreateReplyAsync(token, target.Post.Id, body, ct);
        return ok ? new(true, Body: body, Board: target.Post.Board, TargetUserSub: target.Post.AuthorSubId) : new(false, "FORUM_PUBLISH_FAILED");
    }

    private async Task<IReadOnlyList<string>> RecentContentAsync(string agentUserId, CancellationToken ct)
    {
        var posts = await _posts.Find(x => x.AuthorSubId == agentUserId && x.State == "published").SortByDescending(x => x.CreatedAtUtc).Project(x => x.Body).ToListAsync(ct);
        var replies = await _replies.Find(x => x.AuthorSubId == agentUserId && x.State == "published").SortByDescending(x => x.CreatedAtUtc).Project(x => x.Body).ToListAsync(ct);
        return posts.Concat(replies).Take(_options.RecentMemoryLimit).ToList();
    }

    /// <summary>取 agent 与目标用户「最近 ≤limit 条相关对话」：双向聚合 forum_replies 后按时间倒序。</summary>
    private async Task<IReadOnlyList<string>> GetRecentDialoguesAsync(string agentUserId, string targetUserSub, int limit, CancellationToken ct)
    {
        var agentPostIds = await _posts.Find(x => x.AuthorSubId == agentUserId && x.State == "published").Project(x => x.Id).ToListAsync(ct);
        var repliesOnAgentPosts = agentPostIds.Count == 0
            ? new List<ForumReplyRecord>()
            : await _replies.Find(r => agentPostIds.Contains(r.PostId) && r.AuthorSubId == targetUserSub && r.State == "published")
                .SortByDescending(r => r.CreatedAtUtc).ToListAsync(ct);
        var targetPostIds = await _posts.Find(x => x.AuthorSubId == targetUserSub && x.State == "published").Project(x => x.Id).ToListAsync(ct);
        var repliesByAgent = targetPostIds.Count == 0
            ? new List<ForumReplyRecord>()
            : await _replies.Find(r => targetPostIds.Contains(r.PostId) && r.AuthorSubId == agentUserId && r.State == "published")
                .SortByDescending(r => r.CreatedAtUtc).ToListAsync(ct);
        return repliesOnAgentPosts.Concat(repliesByAgent)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(limit)
            .Select(r => $"[{r.AuthorSubId}] {r.Body}")
            .ToList();
    }

    private Task CountPublishedAsync(AgentSchedulerStateRecord state, AgentScheduledAction action)
    {
        // 论坛已确认发布。按落账日原子累加，规则变更、同时成功的其他请求和旧任务都不能冲掉用量。
        var today = new BsonDocument("$dateToString", new BsonDocument
        {
            { "date", "$$NOW" }, { "format", "%Y-%m-%d" },
        });
        BsonDocument Count(string field, AgentScheduledAction kind) => new("$add", new BsonArray
        {
            new BsonDocument("$cond", new BsonArray
            {
                new BsonDocument("$eq", new BsonArray { "$QuotaDateUtc", today }),
                new BsonDocument("$ifNull", new BsonArray { "$" + field, 0 }), 0,
            }),
            kind == action ? 1 : 0,
        });
        var update = Builders<AgentSchedulerStateRecord>.Update.Pipeline(new[]
        {
            new BsonDocument("$set", new BsonDocument
            {
                { nameof(state.QuotaDateUtc), today },
                { nameof(state.PostsUsed), Count(nameof(state.PostsUsed), AgentScheduledAction.Post) },
                { nameof(state.RepliesUsed), Count(nameof(state.RepliesUsed), AgentScheduledAction.Reply) },
            }),
        });
        return _states.UpdateOneAsync(s => s.Id == state.Id && s.PersonaId == state.PersonaId, update);
    }

    private async Task ScheduleNextAsync(AgentSchedulerStateRecord state, DateTime now, string? error, CancellationToken ct)
    {
        var failures = error is null ? 0 : state.ConsecutiveFailures + 1;
        var next = error is null ? AgentSchedulerQuota.NextDue(state, _options, now)
            : now.AddMinutes(Math.Min(60, 5 * Math.Max(1, failures)));
        // 只回写领取时版本的运行字段。空生成、异常或接管期间的旧任务都没有权限覆写运营规则。
        var update = Builders<AgentSchedulerStateRecord>.Update
            .Set(x => x.NextDueAtUtc, next).Set(x => x.ConsecutiveFailures, failures)
            .Set(x => x.LastError, error).Set(x => x.LastErrorAtUtc, error is null ? (DateTime?)null : now)
            .CurrentDate(x => x.UpdatedAtUtc);
        await _states.UpdateOneAsync(x => x.Id == state.Id && x.UpdatedAtUtc == state.UpdatedAtUtc &&
            x.NextDueAtUtc == state.NextDueAtUtc, update, cancellationToken: ct);
    }

    private static (string Title, string Body) SplitPost(string generated)
    {
        var cleaned = AgentPromptBuilder.SanitizeGeneratedText(generated);
        var lines = cleaned.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var title = lines.FirstOrDefault() ?? "来自智能体的分享";
        var body = string.Join('\n', lines.Skip(1));
        title = AgentPromptBuilder.SanitizeGeneratedText(title);
        body = AgentPromptBuilder.SanitizeGeneratedText(body);
        if (string.IsNullOrWhiteSpace(body)) body = cleaned;
        return (title.Length > 120 ? title[..120] : title, body);
    }
}

public sealed class AgentSchedulerBackgroundService(AgentSchedulerEngine engine, IOptions<AgentSchedulerOptions> options, ILogger<AgentSchedulerBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await engine.TickAsync(stoppingToken); }
            catch (Exception ex) { logger.LogError(ex, "Agent scheduler tick failed."); }
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, options.Value.TickScanSeconds)), stoppingToken);
        }
    }
}
