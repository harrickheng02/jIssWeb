using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Mongo;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Accounting.Api.Services;

/// <summary>实时计分和季末归档共用这里的入账条件与月明细，避免两套算法。</summary>
internal sealed class ArenaSeasonScores(IMongoDatabase db)
{
    private readonly IMongoCollection<UserPointsTransactionRecord> _transactions =
        db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);

    private readonly IMongoCollection<BsonDocument> _archives =
        db.GetCollection<BsonDocument>(AccountingMongoSetup.SeasonArchivesCollectionName);

    internal Task<long> CountAsync(ArenaSeasonPeriod period, CancellationToken ct) =>
        _transactions.CountDocumentsAsync(Scoring(period.Start, period.End), cancellationToken: ct);

    // 只读取有积分收支的历史季度。按月计数再归季，兼容没有 $dateTrunc 的 MongoDB。
    internal async Task<Dictionary<ArenaSeasonPeriod, long>> ClosedQuartersAsync(DateTime now, CancellationToken ct)
    {
        var cutoff = ArenaSeasonPeriod.Quarter(now).Start;
        var months = await _transactions.Aggregate(new AggregateOptions { AllowDiskUse = true })
            .Match(Scoring(DateTime.MinValue, cutoff))
            .Group(t => new { t.OccurredAtUtc.Year, t.OccurredAtUtc.Month },
                g => new { g.Key.Year, g.Key.Month, Entries = g.LongCount() })
            .ToListAsync(ct);
        return months.GroupBy(m => ArenaSeasonPeriod.Quarter(new DateTime(m.Year, m.Month, 1, 0, 0, 0, DateTimeKind.Utc)))
            .ToDictionary(g => g.Key, g => g.Sum(m => m.Entries));
    }

    internal async Task ArchiveAsync(ArenaSeasonPeriod quarter, long entries, DateTime now, CancellationToken ct)
    {
        var saved = await Archived(quarter)
            .Group<BsonDocument>(new BsonDocument { { "_id", BsonNull.Value }, { "Entries", new BsonDocument("$sum", "$Entries") } })
            .FirstOrDefaultAsync(ct);
        if (saved?["Entries"].ToInt64() >= entries) return;

        // 全部来源都是只追加的流水。旧实例晚完成时不能用较少的流水覆盖新的月明细。
        var more = new BsonDocument("$gt", new BsonArray { "$$new.Entries", "$Entries" });
        var latest = new BsonDocument("$cond", new BsonArray { more, "$$new", "$$ROOT" });
        await Live(quarter, now).MergeAsync(_archives, new MergeStageOptions<BsonDocument>
        {
            WhenMatched = MergeStageWhenMatched.Pipeline,
            WhenMatchedPipeline = new[] { new BsonDocument("$replaceWith", latest) },
            WhenNotMatched = MergeStageWhenNotMatched.Insert,
        }, ct);
    }

    internal IAggregateFluent<BsonDocument> Archived(ArenaSeasonPeriod period)
    {
        var scores = _archives.Aggregate(new AggregateOptions { AllowDiskUse = true })
            .Match(new BsonDocument("_id.Quarter", ArenaSeasonPeriod.QuarterKey(period.Start)));
        if (period.IsQuarter) return scores;

        // 只在该月有收支的人参与月排名，不能把本季度的所有人都算成参赛者。
        var months = new BsonDocument("$filter", new BsonDocument
        {
            { "input", "$Months" }, { "cond", new BsonDocument("$eq", new BsonArray { "$$this.Month", period.Start.Month }) },
        });
        return scores.Match(new BsonDocument("Months.Month", period.Start.Month))
            .Project<BsonDocument>(new BsonDocument("Months", months))
            .Project<BsonDocument>(new BsonDocument
            {
                { "Months", 1 }, { "Score", new BsonDocument("$sum", "$Months.Score") },
                { "Entries", new BsonDocument("$sum", "$Months.Entries") },
            });
    }

    private static FilterDefinition<UserPointsTransactionRecord> Scoring(DateTime start, DateTime end)
    {
        var f = Builders<UserPointsTransactionRecord>.Filter;
        return f.Gte(t => t.OccurredAtUtc, start) & f.Lt(t => t.OccurredAtUtc, end)
            & f.Gt(t => t.UserId, "")
            & ((f.Eq(t => t.Type, ArenaSourceEventType.Hit) & f.Gt(t => t.Delta, 0))
                | (f.Eq(t => t.Type, ArenaSourceEventType.Miss) & f.Lt(t => t.Delta, 0)));
    }

    // 每人每月一行，再合为每人一行。明细数组长度始终不超过 3。
    internal IAggregateFluent<BsonDocument> Live(ArenaSeasonPeriod period, DateTime now)
    {
        var filter = Scoring(period.Start, period.End);
        if (period.End > now) filter &= Builders<UserPointsTransactionRecord>.Filter.Lte(t => t.OccurredAtUtc, now);
        var hit = new BsonDocument("$gt", new BsonArray { "$Delta", 0 });
        var debit = new BsonDocument("$multiply", new BsonArray { "$Delta", -1L });
        BsonDocument SumIf(BsonValue yes, BsonValue no) =>
            new("$sum", new BsonDocument("$cond", new BsonArray { hit, yes, no }));

        return _transactions.Aggregate(new AggregateOptions { AllowDiskUse = true })
            .Match(filter)
            .Group<BsonDocument>(new BsonDocument
            {
                { "_id", new BsonDocument { { "UserId", "$UserId" }, { "Month", new BsonDocument("$month", "$OccurredAtUtc") } } },
                { "Score", new BsonDocument("$sum", "$Delta") },
                { "Entries", new BsonDocument("$sum", 1L) },
                { "Earned", SumIf("$Delta", 0L) },
                { "Deducted", SumIf(0L, debit) },
                { "Hits", SumIf(1L, 0L) },
                { "Penalties", SumIf(0L, 1L) },
            })
            .Group<BsonDocument>(new BsonDocument
            {
                { "_id", new BsonDocument { { "Quarter", ArenaSeasonPeriod.QuarterKey(period.Start) }, { "UserId", "$_id.UserId" } } },
                { "Score", new BsonDocument("$sum", "$Score") },
                { "Entries", new BsonDocument("$sum", "$Entries") },
                { "Months", new BsonDocument("$push", new BsonDocument
                    {
                        { "Month", "$_id.Month" }, { "Score", "$Score" }, { "Entries", "$Entries" },
                        { "Earned", "$Earned" }, { "Deducted", "$Deducted" }, { "Hits", "$Hits" }, { "Penalties", "$Penalties" },
                    })
                },
            });
    }
}
