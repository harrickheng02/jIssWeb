using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Mongo;
using JIssWeb.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Accounting.Api.Services;

/// <summary>
/// 积分账本消费者（后台服务）。从 #33 不可变事件源持续消费，维护每用户余额与只追加流水。
/// - 幂等：唯一领取记录、带源编号的余额快照和固定流水主键支持中断续跑。
/// - 负余额下限 0：余额更新用 max(0, balance+delta) 原子管线。
/// - 免死护盾：处理 miss 事件时若用户持有未核销 death_shield，则 waive -5 并核销一次。
/// - 隐私：流水不写 eventId / targetUserId。
/// </summary>
public sealed class ArenaPointsConsumerService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly ILogger<ArenaPointsConsumerService> _logger;
    private readonly IMongoCollection<ArenaSourceEventRecord> _events;
    private readonly IMongoCollection<BsonDocument> _revealJobs;
    private readonly IMongoCollection<UserPointsLedgerRecord> _ledger;
    private readonly IMongoCollection<UserPointsTransactionRecord> _transactions;
    private readonly IMongoCollection<ArenaPointsConsumedEventRecord> _consumed;
    private readonly IMongoCollection<ArenaPointsConsumerStateRecord> _state;
    private readonly IMongoCollection<UserSkillInventoryRecord> _inventory;

    public ArenaPointsConsumerService(IMongoDatabase db, ILogger<ArenaPointsConsumerService> logger)
    {
        _logger = logger;
        // 事件源集合名与 #33 冻结契约一致（arena_points_events）。
        _events = db.GetCollection<ArenaSourceEventRecord>("arena_points_events");
        _revealJobs = db.GetCollection<BsonDocument>("arena_reveal_jobs");
        _ledger = db.GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
        _transactions = db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        _consumed = db.GetCollection<ArenaPointsConsumedEventRecord>(AccountingMongoSetup.ConsumedEventsCollectionName);
        _state = db.GetCollection<ArenaPointsConsumerStateRecord>(AccountingMongoSetup.ConsumerStateCollectionName);
        _inventory = db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (MongoException ex) when (!stoppingToken.IsCancellationRequested)
            {
                // 保留位点供下一轮续跑，不把含有指认对象的索引键写入日志。
                _logger.LogWarning("Points settlement deferred ({ErrorType}).", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    // 两个实例同时首次写入同一唯一键时，findAndModify 可能报重复键。
    // 只对相同条件重试一次且禁止插入，沿用已写入的页、回执或余额。
    private static async Task<T> UpsertAsync<T>(IMongoCollection<T> collection,
        System.Linq.Expressions.Expression<Func<T, bool>> key, UpdateDefinition<T> update, CancellationToken ct)
    {
        Task<T> Write(bool insert) => collection.FindOneAndUpdateAsync(key, update,
            new FindOneAndUpdateOptions<T> { IsUpsert = insert, ReturnDocument = ReturnDocument.After }, ct);
        try { return await Write(true); }
        catch (MongoException ex) when (ex is MongoCommandException { Code: 11000 }
            or MongoWriteException { WriteError.Category: ServerErrorCategory.DuplicateKey })
        {
            var current = await Write(false);
            if (current is null) throw;
            return current;
        }
    }

    private const int PageSize = 200;

    /// <summary>先完成已领取的整页。ObjectId 只用来分页，不代表写入顺序。</summary>
    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        var reviewed = false;
        while (true)
        {
            var state = await _state.Find(s => s.Id == "singleton").FirstOrDefaultAsync(ct);
            if (state is null)
            {
                state = await UpsertAsync(_state, s => s.Id == "singleton",
                    Builders<ArenaPointsConsumerStateRecord>.Update.SetOnInsert(s => s.LastProcessedId, ""), ct);
            }

            List<ArenaSourceEventRecord> batch;
            if (state.ActiveIds is { Length: > 0 } ids)
            {
                batch = await _events.Find(e => ids.Contains(e.Id)).SortBy(e => e.Id).ToListAsync(ct);
                if (batch.Count != ids.Length) return; // 不可变源缺失时保留领取页，不能跳账。
            }
            else
            {
                // 每轮从位点向前核对一页回执，轮转至开头后再从最新页开始。
                // 与正向位点独立，较小编号即使在另一周入账后才插入，也会被再次检查。
                var before = state.ReviewBeforeId;
                batch = [];
                if (!reviewed && state.LastProcessedId.Length > 0)
                {
                    (batch, before) = await ReviewPageAsync(state, ct);
                    reviewed = true;
                }
                if (batch.Count == 0)
                {
                    batch = await _events.Find(Builders<ArenaSourceEventRecord>.Filter.Gt(e => e.Id, state.LastProcessedId))
                        .SortBy(e => e.Id).Limit(PageSize).ToListAsync(ct);
                }
                if (batch.Count == 0 && before == state.ReviewBeforeId) return;

                // 同一时刻只有一份页清单。并发实例和中断重启必须按相同次序补完余额、流水和护盾。
                var version = Guid.NewGuid().ToString("N");
                var update = Builders<ArenaPointsConsumerStateRecord>.Update
                    .Set(s => s.Version, version).Set(s => s.ReviewBeforeId, before);
                if (batch.Count > 0) update = update.Set(s => s.ActiveIds, batch.Select(e => e.Id).ToArray());
                var claim = await _state.UpdateOneAsync(s => s.Id == "singleton" && s.Version == state.Version
                    && s.ActiveIds == null, update, cancellationToken: ct);
                if (claim.MatchedCount == 0) continue;
                if (batch.Count == 0) return;
                state.Version = version;
            }

            // 正向和回扫都先固定整页，再按发布状态处理连续前缀。未放行的余项留在单例中，
            // 重启或并发消费者都不能越过它们领取新页。
            var ready = await PublishedPrefixLengthAsync(batch, ct);
            if (ready == 0) return;
            foreach (var ev in batch.Take(ready))
            {
                // 必须先读快照，再查是否仍待处理。暂停的实例不能覆盖后续已完成的结算。
                var prior = await _ledger.Find(l => l.UserId == ev.UserId).Project(l => l.LastSettlement)
                    .FirstOrDefaultAsync(ct);
                var receipt = await ClaimAsync(ev, ct);
                if (!receipt.Pending) continue;

                if (!await WaiveWithShieldAsync(ev.UserId, receipt, ct))
                    await ApplyBalanceAsync(ev, receipt.Id, prior?.SourceId, ct);

                await _consumed.UpdateOneAsync(x => x.Id == receipt.Id && x.Pending,
                    Builders<ArenaPointsConsumedEventRecord>.Update.Unset(x => x.Pending).Unset(x => x.ShieldId),
                    cancellationToken: ct);
            }

            var advance = Builders<ArenaPointsConsumerStateRecord>.Update
                .Max(s => s.LastProcessedId, batch[ready - 1].Id).CurrentDate(s => s.UpdatedAtUtc)
                .Set(s => s.Version, Guid.NewGuid().ToString("N"));
            advance = ready == batch.Count
                ? advance.Unset(s => s.ActiveIds)
                : advance.Set(s => s.ActiveIds, batch.Skip(ready).Select(e => e.Id).ToArray());
            await _state.UpdateOneAsync(s => s.Id == "singleton" && s.Version == state.Version,
                advance, cancellationToken: ct);
            if (ready < batch.Count) return;
        }
    }

    private async Task<(List<ArenaSourceEventRecord>, string?)> ReviewPageAsync(
        ArenaPointsConsumerStateRecord state, CancellationToken ct)
    {
        var f = Builders<ArenaSourceEventRecord>.Filter;
        var range = state.ReviewBeforeId is null
            ? f.Lte(e => e.Id, state.LastProcessedId) : f.Lt(e => e.Id, state.ReviewBeforeId);
        var page = await _events.Find(range).SortByDescending(e => e.Id).Limit(PageSize)
            .Project(e => new { e.Id, e.EventId }).ToListAsync(ct);
        if (page.Count == 0) return ([], null);
        var keys = page.Select(e => e.EventId).ToArray();
        var done = await _consumed.Find(c => keys.Contains(c.EventId) && !c.Pending)
            .Project(c => c.EventId).ToListAsync(ct);
        var completed = done.ToHashSet(StringComparer.Ordinal);
        var missing = page.Where(e => !completed.Contains(e.EventId)).Select(e => e.Id).ToArray();
        string? next = page.Count < PageSize ? null : page[^1].Id;
        if (missing.Length == 0) return ([], next);
        var batch = await _events.Find(e => missing.Contains(e.Id)).SortBy(e => e.Id).ToListAsync(ct);
        return (batch, next);
    }

    private async Task<int> PublishedPrefixLengthAsync(List<ArenaSourceEventRecord> batch, CancellationToken ct)
    {
        var published = await SettlementPublication.ReadAsync(_revealJobs, batch.Select(e => e.WeekId), ct);
        var blocked = batch.FindIndex(e => !published.Contains(e.WeekId));
        return blocked < 0 ? batch.Count : blocked;
    }

    private async Task<ArenaPointsConsumedEventRecord> ClaimAsync(ArenaSourceEventRecord ev, CancellationToken ct)
    {
        // 首次领取固定护盾选择（包括当时没有护盾）。重放不能改用后来购买的库存。
        var insert = Builders<ArenaPointsConsumedEventRecord>.Update.SetOnInsert(x => x.Pending, true);
        if (ev.Type == ArenaSourceEventType.Miss)
        {
            var shield = await _inventory.Find(i => i.UserId == ev.UserId &&
                    i.SkillId == DetectiveSkillCatalog.DeathShield && !i.Consumed)
                .Project(i => i.Id).FirstOrDefaultAsync(ct);
            if (shield is not null) insert = insert.SetOnInsert(x => x.ShieldId, shield);
        }

        return await UpsertAsync(_consumed, x => x.EventId == ev.EventId, insert, ct);
    }

    private async Task<bool> WaiveWithShieldAsync(
        string userId, ArenaPointsConsumedEventRecord receipt, CancellationToken ct)
    {
        if (receipt.ShieldId is null) return false;
        var result = await _inventory.UpdateOneAsync(i =>
                i.Id == receipt.ShieldId && i.UserId == userId && i.SkillId == DetectiveSkillCatalog.DeathShield
                && (!i.Consumed || i.ShieldReceiptId == receipt.Id),
            Builders<UserSkillInventoryRecord>.Update.Set(i => i.Consumed, true).Set(i => i.ShieldReceiptId, receipt.Id),
            cancellationToken: ct);
        return result.MatchedCount > 0;
    }

    private async Task ApplyBalanceAsync(ArenaSourceEventRecord ev, string receiptId, string? priorId, CancellationToken ct)
    {
        // 同一原子更新既修改余额，也保存补写流水必需的前后值。迟到实例只能读回已有结果。
        var unchanged = new BsonDocument("$eq", new BsonArray
        {
            new BsonDocument("$ifNull", new BsonArray { "$LastSettlement.SourceId", "" }), priorId ?? "",
        });
        BsonValue IfNew(BsonValue value, string original) => priorId == ev.Id
            ? original : new BsonDocument("$cond", new BsonArray { unchanged, value, original });
        var before = new BsonDocument("$ifNull", new BsonArray { "$Balance", 0 });
        var after = new BsonDocument("$max", new BsonArray
        {
            0, new BsonDocument("$add", new BsonArray { before, ev.Delta }),
        });
        var snapshot = new BsonDocument { { "SourceId", ev.Id }, { "Before", before }, { "After", after } };
        var update = Builders<UserPointsLedgerRecord>.Update.Pipeline(new[]
        {
            new BsonDocument("$set", new BsonDocument
            {
                { "Balance", IfNew(after, "$Balance") },
                { "LastSettlement", IfNew(snapshot, "$LastSettlement") },
                { "UpdatedAtUtc", IfNew("$$NOW", "$UpdatedAtUtc") },
            }),
        });
        var ledger = await UpsertAsync(_ledger, x => x.UserId == ev.UserId, update, ct);
        var applied = ledger.LastSettlement!;
        // 不同快照只可能来自已完成本笔并继续处理的其他实例。零变动也不追加明细。
        if (applied.SourceId != ev.Id || applied.After == applied.Before) return;

        // 流水主键采用本地领取记录的随机主键，与包含目标身份的 EventId 无关。
        await _transactions.UpdateOneAsync(t => t.Id == receiptId, Builders<UserPointsTransactionRecord>.Update
            .SetOnInsert(t => t.TxId, Guid.NewGuid().ToString("N"))
            .SetOnInsert(t => t.UserId, ev.UserId)
            .SetOnInsert(t => t.Type, ev.Type)
            .SetOnInsert(t => t.Delta, applied.After - applied.Before)
            .SetOnInsert(t => t.BalanceAfter, applied.After)
            .SetOnInsert(t => t.OccurredAtUtc, ev.OccurredAtUtc),
            new UpdateOptions { IsUpsert = true }, ct);
    }
}
