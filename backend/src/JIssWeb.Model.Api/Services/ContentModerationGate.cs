using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

/// <summary>待判定内容。只携带判定所需的最小字段，不含屏蔽词命中信息。</summary>
public sealed record ModerationRequest(
    string TargetType, string TargetId, string PostId, string BoardId, string AuthorSubId,
    string? Title, string Body)
{
    internal bool PrivatePreview { get; init; }
}

/// <summary>
/// 门禁结论。<see cref="State"/> 是内容最终应写入的 State（published / pending_review），
/// <see cref="Enqueued"/> 表示是否已写入复审队列。
/// </summary>
public sealed record ModerationDecision(string State, bool Enqueued, ModerationVerdict? Verdict = null)
{
    public static readonly ModerationDecision Pass = new(ForumContentStates.Published, false);

    [System.Text.Json.Serialization.JsonIgnore]
    public DiscussionReminderTicket? Reminder { get; init; }
}

/// <summary>已判定的编辑。仅在内容条件写入成功后提交队列，失败由调用方处理。</summary>
public sealed class PreparedModeration(ModerationDecision decision, Func<CancellationToken, Task>? enqueue = null)
{
    public ModerationDecision Decision { get; private set; } = decision;

    public async Task EnqueueAsync(CancellationToken ct = default)
    {
        if (enqueue is null || Decision.Enqueued) return;
        await enqueue(ct);
        Decision = Decision with { Enqueued = true };
    }

    internal async Task<bool> TryEnqueueAsync(ILogger logger)
    {
        try
        {
            await EnqueueAsync();
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Moderation queue write failed after content update ({ErrorType})", ex.GetType().Name);
            return false;
        }
    }
}

public interface IContentModerationGate
{
    Task<ModerationDecision> EvaluateAsync(ModerationRequest request, CancellationToken ct = default);

    async Task<PreparedModeration> PrepareEditAsync(ModerationRequest request, CancellationToken ct = default)
        => new(await EvaluateAsync(request, ct));
}

/// <summary>
/// AI 版主共用一次分类和日调用额度，公开复审与私下提醒分别处理。
/// 判定异常和超时按 Pass 放行。直接发布保留原有的入队失败放行策略。
/// </summary>
public sealed class ContentModerationGate : IContentModerationGate
{
    private readonly IMongoCollection<ForumModerationQueueRecord> _queue;
    private readonly IMongoCollection<ForumModerationDailyCallRecord> _dailyCalls;
    private readonly IContentModerator _moderator;
    private readonly IDuplicateContentDetector? _duplicates;
    private readonly ForumContentModerationOptions _options;
    private readonly ILogger<ContentModerationGate> _logger;

    public ContentModerationGate(
        IMongoClient mongoClient, IOptions<MongoSettings> mongoOptions,
        IContentModerator moderator,
        IOptions<ForumContentModerationOptions> options,
        ILogger<ContentModerationGate> logger,
        IDuplicateContentDetector? duplicates = null)
    {
        var db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _queue = db.GetCollection<ForumModerationQueueRecord>(ForumMongoSetup.ModerationQueueCollectionName);
        _dailyCalls = db.GetCollection<ForumModerationDailyCallRecord>(ForumMongoSetup.ModerationDailyCallsCollectionName);
        _moderator = moderator;
        _duplicates = duplicates;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<ModerationDecision> EvaluateAsync(ModerationRequest request, CancellationToken ct = default)
    {
        var prepared = await PrepareEditAsync(request, ct);
        try
        {
            await prepared.EnqueueAsync(ct);
            return prepared.Decision;
        }
        catch (Exception ex)
        {
            var fallback = FailOpen(request, ex);
            return prepared.Decision.Reminder is { } ticket ? fallback with { Reminder = ticket } : fallback;
        }
    }

    public async Task<PreparedModeration> PrepareEditAsync(ModerationRequest request, CancellationToken ct = default)
    {
        if (!_options.Enabled) return new(ModerationDecision.Pass);

        try
        {
            if (!await TryConsumeQuotaAsync(ct))
            {
                _logger.LogWarning("Content moderation daily cap {Cap} reached; degrading to pass.", _options.DailyLlmCallCap);
                return new(ModerationDecision.Pass);
            }

            var verdict = await ClassifyWithTimeoutAsync(request, ct);
            if (verdict is null) return new(ModerationDecision.Pass);

            PreparedModeration Deferred(string state, string status) =>
                request.PrivatePreview
                    ? new(new ModerationDecision(state, false, verdict))
                    : new(new ModerationDecision(state, false, verdict),
                        token => EnqueueAsync(request, verdict, status, token, ForumModerationSources.Llm));

            var mild = ForumModerationVerdicts.IsReminder(verdict.Verdict);
            if (!mild && verdict.IsViolation)
            {
                var autoHide = verdict.Confidence >= _options.AutoHideConfidence
                               && _options.AutoHideVerdicts.Contains(verdict.Verdict, StringComparer.OrdinalIgnoreCase);

                if (autoHide)
                    return Deferred(ForumContentStates.PendingReview, ForumModerationQueueStatuses.Pending);

                if (verdict.Confidence >= _options.FlagConfidence)
                    return Deferred(ForumContentStates.Published, ForumModerationQueueStatuses.Flagged);
            }

            var published = mild ? ModerationDecision.Pass : new ModerationDecision(ForumContentStates.Published, false, verdict);
            if (request.PrivatePreview) return new(published);
            if (mild && _options.CanRemind && verdict.Confidence is >= 0 and <= 1
                && verdict.Confidence >= _options.ReminderConfidence)
                published = published with
                {
                    Reminder = new DiscussionReminderTicket { Kind = verdict.Verdict, Confidence = verdict.Confidence },
                };

            // Same-author duplicate checks are independent of the private classification.
            // Only the local finding may be sent to the ordinary review queue.
            if (_duplicates != null)
            {
                try
                {
                    if (await _duplicates.DetectAndRecordAsync(request, ct))
                        return new(published, token => EnqueueAsync(request,
                            new ModerationVerdict(ForumModerationSources.Duplicate, 1, null),
                            ForumModerationQueueStatuses.Flagged, token, ForumModerationSources.Duplicate));
                }
                catch (Exception ex) when (published.Reminder != null && !ct.IsCancellationRequested)
                {
                    _logger.LogWarning("Duplicate detection unavailable ({ErrorType})", ex.GetType().Name);
                }
            }

            return new(published);
        }
        catch (Exception ex)
        {
            return new(FailOpen(request, ex));
        }
    }

    private ModerationDecision FailOpen(ModerationRequest request, Exception ex)
    {
        if (request.PrivatePreview)
            _logger.LogWarning("Private preview moderation failed ({ErrorType}); fail-open.", ex.GetType().Name);
        else
            _logger.LogWarning("Content moderation gate failed for {TargetType} ({ErrorType})", request.TargetType, ex.GetType().Name);
        return ModerationDecision.Pass;
    }

    private async Task<ModerationVerdict?> ClassifyWithTimeoutAsync(ModerationRequest request, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Math.Max(1, _options.TimeoutMs));
        try
        {
            // Enforce the deadline even if a provider ignores its cancellation token.
            var task = _moderator.ClassifyAsync(request.Title, request.Body, cts.Token);
            var result = await task.WaitAsync(cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogInformation("Content moderation timed out after {Timeout}ms; fail-open.", _options.TimeoutMs);
            return null;
        }
    }

    private async Task EnqueueAsync(
        ModerationRequest request, ModerationVerdict verdict, string status, CancellationToken ct,
        string source)
    {
        var record = new ForumModerationQueueRecord
        {
            TargetType = request.TargetType,
            TargetId = request.TargetId,
            PostId = request.PostId,
            BoardId = request.BoardId,
            AuthorSubId = request.AuthorSubId,
            Source = source,
            LlmProfileId = verdict.LlmProfileId,
            Status = status,
            Verdict = verdict.Verdict,
            Confidence = verdict.Confidence,
            Reason = verdict.Reason,
            CreatedAtUtc = DateTime.UtcNow,
        };
        try
        {
            await _queue.InsertOneAsync(record, cancellationToken: ct);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000)
        {
            // 幂等：同一内容同一来源已入队，静默跳过。
        }
    }

    /// <summary>日上限按 UTC 自然日计数，落在独立集合，跨进程重启仍生效。</summary>
    private async Task<bool> TryConsumeQuotaAsync(CancellationToken ct)
    {
        if (_options.DailyLlmCallCap <= 0) return true;

        var day = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var cap = _options.DailyLlmCallCap;
        // 在同一次原子更新中读取旧值、领取名额。降低配置上限也不能把已有次数调小。
        var used = new BsonDocument("$ifNull", new BsonArray { "$Count", 0 });
        var next = new BsonDocument("$cond", new BsonArray
        {
            new BsonDocument("$lt", new BsonArray { used, cap }),
            new BsonDocument("$add", new BsonArray { used, 1 }), used,
        });
        var update = Builders<ForumModerationDailyCallRecord>.Update.Pipeline(new[]
        {
            new BsonDocument("$set", new BsonDocument("Count", next)),
        });
        var before = await _dailyCalls.FindOneAndUpdateAsync(d => d.Day == day, update,
            new FindOneAndUpdateOptions<ForumModerationDailyCallRecord> { IsUpsert = true, ReturnDocument = ReturnDocument.Before },
            ct);
        return before is null || before.Count < cap;
    }
}
