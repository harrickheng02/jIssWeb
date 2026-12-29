using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Mongo;
using JIssWeb.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Accounting.Api.Services;

/// <summary>
/// 积分账本消费者（后台服务）。从 #33 不可变事件源持续消费，维护每用户余额与只追加流水。
/// - 幂等：唯一领取记录、带序号的余额快照和固定流水主键支持中断续跑。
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

    /// <summary>按事件源的 _id 顺序处理。每个实例都必须先完成前一笔，才能处理后一笔。</summary>
    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        var lastId = await _state.Find(x => x.Id == "singleton")
            .Project(x => x.LastProcessedId).FirstOrDefaultAsync(ct);
        const int size = 200;
        while (true)
        {
            var filter = string.IsNullOrEmpty(lastId)
                ? Builders<ArenaSourceEventRecord>.Filter.Empty
                : Builders<ArenaSourceEventRecord>.Filter.Gt(x => x.Id, lastId);
            var batch = await _events.Find(filter).SortBy(x => x.Id).Limit(size).ToListAsync(ct);
            if (batch.Count == 0) return;

            // Model.Api 先追加事件再发布周任务。不能提前扣分、耗盾或越过未发布的事件。
            var published = await PublishedWeeksAsync(batch, ct);
            var ready = batch.FindIndex(e => !published.Contains(e.WeekId));
            if (ready == 0) return;
            if (ready > 0) batch.RemoveRange(ready, batch.Count - ready);

            foreach (var ev in batch)
            {
                var receipt = await ClaimAsync(ev, ct);
                if (!receipt.Pending) continue;

                if (!await WaiveWithShieldAsync(ev.UserId, receipt, ct))
                    await ApplyBalanceAsync(ev, receipt.Id, ct);

                await _consumed.UpdateOneAsync(x => x.Id == receipt.Id && x.Pending,
                    Builders<ArenaPointsConsumedEventRecord>.Update.Unset(x => x.Pending).Unset(x => x.ShieldId),
                    cancellationToken: ct);
            }

            // 较慢实例完成旧批次时不能回退游标。
            await _state.UpdateOneAsync(x => x.Id == "singleton",
                Builders<ArenaPointsConsumerStateRecord>.Update.Max(x => x.LastProcessedId, batch[^1].Id)
                    .CurrentDate(x => x.UpdatedAtUtc), new UpdateOptions { IsUpsert = true }, ct);
            if (batch.Count < size) return;
            lastId = batch[^1].Id;
        }
    }

    private async Task<HashSet<string>> PublishedWeeksAsync(List<ArenaSourceEventRecord> batch, CancellationToken ct)
    {
        var weeks = batch.Select(e => e.WeekId).Where(w => !string.IsNullOrWhiteSpace(w)).Distinct();
        var f = Builders<BsonDocument>.Filter;
        using var cursor = await _revealJobs.DistinctAsync<string>("WeekKey",
            f.In("WeekKey", weeks) & f.Eq("State", "completed") & f.Lte("PublishedAtUtc", DateTime.UtcNow),
            cancellationToken: ct);
        return (await cursor.ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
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

        return await _consumed.FindOneAndUpdateAsync(x => x.EventId == ev.EventId, insert,
            new FindOneAndUpdateOptions<ArenaPointsConsumedEventRecord>
            {
                IsUpsert = true, ReturnDocument = ReturnDocument.After,
            }, ct);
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

    private async Task ApplyBalanceAsync(ArenaSourceEventRecord ev, string receiptId, CancellationToken ct)
    {
        // 同一原子更新既修改余额，也保存补写流水必需的前后值。迟到实例只能读回已有结果。
        var newer = new BsonDocument("$lt", new BsonArray
        {
            new BsonDocument("$ifNull", new BsonArray { "$LastSettlement.SourceId", "" }), ev.Id,
        });
        BsonDocument IfNew(BsonValue value, string original)
            => new("$cond", new BsonArray { newer, value, original });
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
        var ledger = await _ledger.FindOneAndUpdateAsync(x => x.UserId == ev.UserId, update,
            new FindOneAndUpdateOptions<UserPointsLedgerRecord> { IsUpsert = true, ReturnDocument = ReturnDocument.After }, ct);
        var applied = ledger.LastSettlement!;
        // 更新的事件已完成，说明其他实例已经写完本笔。零变动也不追加明细。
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
