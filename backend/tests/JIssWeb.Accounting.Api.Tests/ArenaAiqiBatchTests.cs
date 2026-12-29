using JIssWeb.Accounting.Api.Mongo;
using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Services;
using JIssWeb.Common;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace JIssWeb.Accounting.Api.Tests;

[Collection("Accounting")]
public class ArenaAiqiBatchTests(AccountingIntegrationFixture fx)
{
    private IMongoDatabase Db() => fx.GetDatabase();

    private async Task SeedEventAsync(string userId, string type, DateTime at, int delta = 50)
    {
        await Db().GetCollection<ArenaSourceEventRecord>("arena_points_events").InsertOneAsync(new ArenaSourceEventRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            EventId = $"{at:yyyyMMdd}|{userId}|t|{type}",
            UserId = userId,
            Type = type,
            Delta = delta,
            TargetUserId = "t_" + userId,
            WeekId = "wk",
            OccurredAtUtc = at,
            NotifyEligible = false,
        });
    }

    private async Task SeedTransactionAsync(string userId, int delta, DateTime at)
    {
        await Db().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName)
            .InsertOneAsync(new UserPointsTransactionRecord
            {
                Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
                TxId = Guid.NewGuid().ToString("N"),
                UserId = userId,
                Type = "accusation_hit",
                Delta = delta,
                BalanceAfter = delta,
                OccurredAtUtc = at,
            });
    }

    private async Task SeedLedgerAsync(string userId, int balance)
    {
        await Db().GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName)
            .InsertOneAsync(new UserPointsLedgerRecord { UserId = userId, Balance = balance });
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("revealing")]
    [InlineData("delivering")]
    [InlineData("legacy")]
    [InlineData("future")]
    public async Task A_partial_week_cannot_claim_metrics_or_disclose_intermediate_counts(string status)
    {
        await fx.ClearAsync();
        var week = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc);
        var jobs = Db().GetCollection<BsonDocument>("arena_reveal_jobs");
        var metrics = Db().GetCollection<ArenaAiqiResultRecord>(AccountingMongoSetup.AiqiResultsCollectionName);
        var runs = Db().GetCollection<ArenaMetricRunRecord>(AccountingMongoSetup.MetricRunsCollectionName);
        var svc = new ArenaAiqiBatchService(Db(), NullLogger<ArenaAiqiBatchService>.Instance);
        await SeedEventAsync("one", ArenaSourceEventType.Hit, week.AddDays(4));
        if (status != "missing")
        {
            var job = new BsonDocument
            {
                { "WeekKey", "wk" }, { "State", status == "revealing" ? status : "completed" },
                { "PublishedAtUtc", DateTime.UtcNow.AddDays(status == "future" ? 1 : -1) },
            };
            if (status != "legacy") job["DeliveredAtUtc"] = DateTime.UtcNow;
            if (status == "delivering") job["Deliveries"] = new BsonArray();
            await jobs.InsertOneAsync(job);
        }
        await svc.RunWeekAsync("2026-02-02", week, week.AddDays(7));
        Assert.False(await metrics.Find(_ => true).AnyAsync());
        Assert.False(await runs.Find(_ => true).AnyAsync());

        await SeedEventAsync("two", ArenaSourceEventType.Miss, week.AddDays(4), -5);
        await fx.PublishWeekAsync("wk");
        await jobs.UpdateOneAsync(new BsonDocument("WeekKey", "wk"), Builders<BsonDocument>.Update.Unset("Deliveries"));
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => svc.RunWeekAsync("2026-02-02", week, week.AddDays(7))));
        var result = await metrics.Find(_ => true).SingleAsync();
        Assert.Equal(2, result.ActiveUsers);
        Assert.Equal(0.5, result.Aiqi);
    }

    [Fact]
    public async Task Late_events_repair_the_original_metric_without_reissuing_packs()
    {
        await fx.ClearAsync();
        var week = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc);
        var svc = new ArenaAiqiBatchService(Db(), NullLogger<ArenaAiqiBatchService>.Instance);
        await SeedLedgerAsync("poor", 5);
        await SeedTransactionAsync("poor", -30, week);
        await SeedEventAsync("one", ArenaSourceEventType.Hit, week.AddDays(4));
        await fx.PublishWeekAsync("wk");
        await svc.RunWeekAsync("2026-02-02", week, week.AddDays(7));
        await SeedLedgerAsync("another", 5);
        await SeedEventAsync("two", ArenaSourceEventType.Miss, week.AddDays(4), -5);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => svc.RunWeekAsync("2026-02-02", week, week.AddDays(7))));
        var result = await Db().GetCollection<ArenaAiqiResultRecord>(AccountingMongoSetup.AiqiResultsCollectionName)
            .Find(_ => true).SingleAsync();
        Assert.Equal(2, result.TotalAccusations);
        Assert.Equal(0.5, result.Aiqi);
        var tx = Db().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        Assert.Equal("poor", (await tx.Find(t => t.Type == "warmup_pack").SingleAsync()).UserId);
        Assert.Equal(1, await Db().GetCollection<ArenaNetflowResultRecord>(AccountingMongoSetup.NetflowResultsCollectionName)
            .CountDocumentsAsync(_ => true));
    }

    [Fact]
    public async Task RunWeekAsync_computes_success_rate_and_aiqi()
    {
        await fx.ClearAsync();
        var start = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc); // 周一
        var end = start.AddDays(7);
        // u1: 2 hit, u2: 1 miss → 成功率 2/3, 活跃 2, 指认 3, hunterCoef = 3/(2*0.5)=3 → 1(clamp)
        await SeedEventAsync("u1", ArenaSourceEventType.Hit, start.AddDays(1));
        await SeedEventAsync("u1", ArenaSourceEventType.Hit, start.AddDays(2));
        await SeedEventAsync("u2", ArenaSourceEventType.Miss, start.AddDays(3), -5);

        await fx.PublishWeekAsync("wk");
        var svc = new ArenaAiqiBatchService(Db(), NullLogger<ArenaAiqiBatchService>.Instance);
        await svc.RunWeekAsync("2026-02-02", start, end);

        var r = await Db().GetCollection<ArenaAiqiResultRecord>(AccountingMongoSetup.AiqiResultsCollectionName)
            .Find(Builders<ArenaAiqiResultRecord>.Filter.Eq(x => x.WeekKey, "2026-02-02")).FirstAsync();
        Assert.Equal(2d / 3, r.DetectionSuccessRate, 5);
        Assert.Equal(3, r.TotalAccusations);
        Assert.Equal(2, r.ActiveUsers);
        Assert.True(r.SampleSufficient);
        Assert.Equal((1 - 2d / 3) * 1d, r.Aiqi, 5);
    }

    [Fact]
    public void ComputeMetrics_flags_insufficient_sample_when_coef_below_0_3()
    {
        // 猎手参与修正系数 = 指认 / (活跃×0.5)。活跃侦探基数远大于指认数时（如广义论坛活跃口径）系数可低于 0.3。
        var (_, sufficient, coef) = ArenaAiqiBatchService.ComputeMetrics(1, 0, 10);
        Assert.True(coef < 0.3);
        Assert.False(sufficient);
    }

    [Fact]
    public void ComputeMetrics_sufficient_when_coef_at_least_0_3()
    {
        // 2 hit + 1 miss，活跃 1 → 系数 = 3/(1*0.5) = 6 ≥ 0.3，充足。
        var (aiqi, sufficient, _) = ArenaAiqiBatchService.ComputeMetrics(2, 1, 1);
        Assert.True(sufficient);
        Assert.Equal((1 - 2d / 3) * 1d, aiqi, 5);
    }

    [Fact]
    public async Task RunWeekAsync_is_idempotent_per_week()
    {
        await fx.ClearAsync();
        var start = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddDays(7);
        await SeedEventAsync("u1", ArenaSourceEventType.Hit, start.AddDays(1));
        await fx.PublishWeekAsync("wk");

        var svc = new ArenaAiqiBatchService(Db(), NullLogger<ArenaAiqiBatchService>.Instance);
        await svc.RunWeekAsync("2026-02-02", start, end);
        await svc.RunWeekAsync("2026-02-02", start, end); // 幂等：重复写入应被跳过

        var count = await Db().GetCollection<ArenaAiqiResultRecord>(AccountingMongoSetup.AiqiResultsCollectionName)
            .CountDocumentsAsync(Builders<ArenaAiqiResultRecord>.Filter.Eq(x => x.WeekKey, "2026-02-02"));
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task RunWeekAsync_inflation_alert_when_netflow_positive()
    {
        await fx.ClearAsync();
        var start = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddDays(7);
        await SeedTransactionAsync("u1", 50, start.AddDays(1));
        await SeedTransactionAsync("u2", 30, start.AddDays(2));

        var svc = new ArenaAiqiBatchService(Db(), NullLogger<ArenaAiqiBatchService>.Instance);
        await svc.RunWeekAsync("2026-02-02", start, end);

        var nf = await Db().GetCollection<ArenaNetflowResultRecord>(AccountingMongoSetup.NetflowResultsCollectionName)
            .Find(Builders<ArenaNetflowResultRecord>.Filter.Eq(x => x.WeekKey, "2026-02-02")).FirstAsync();
        Assert.Equal(80, nf.NetFlow);
        Assert.True(nf.InflationAlert);
    }

    [Theory]
    [InlineData(50, 55, false)]
    [InlineData(-5, 15, true)]
    public async Task Warmup_uses_balance_at_grant_time_and_records_only_the_pack(int delta, int expected, bool granted)
    {
        await fx.ClearAsync();
        var start = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc);
        await SeedLedgerAsync("buyer", 5);
        await SeedTransactionAsync("buyer", -30, start);
        await SeedEventAsync("buyer", delta > 0 ? "accusation_hit" : "accusation_miss", start.AddDays(8), delta);
        await fx.PublishWeekAsync("wk");
        await fx.BeforeFirstLedgerWriteAsync(
            batch => new ArenaAiqiBatchService(batch, NullLogger<ArenaAiqiBatchService>.Instance)
                .RunWeekAsync("2026-02-02", start, start.AddDays(7)),
            () => new ArenaPointsConsumerService(Db(), NullLogger<ArenaPointsConsumerService>.Instance).RunOnceAsync());

        var entry = await Db().GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName)
            .Find(t => t.UserId == "buyer").SingleAsync();
        Assert.Equal(expected, entry.Balance);
        var summary = await Db().GetCollection<ArenaNetflowResultRecord>(AccountingMongoSetup.NetflowResultsCollectionName)
            .Find(n => n.WeekKey == "2026-02-02").SingleAsync();
        Assert.Equal(granted, summary.WarmupPackIssued);
        var packs = await Db().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName)
            .Find(t => t.Type == "warmup_pack").ToListAsync();
        if (granted)
        {
            var pack = Assert.Single(packs);
            Assert.Equal(15, pack.Delta);
            Assert.Equal(expected, pack.BalanceAfter);
        }
        else Assert.Empty(packs);
    }

    [Fact]
    public async Task RunWeekAsync_issues_warmup_pack_when_netflow_below_15pct_stock()
    {
        await fx.ClearAsync();
        var start = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddDays(7);
        // 存量 200（两位各 100），本周净流出 -60（>15% of 200 = -30）→ 触发热身包，发给低余额(<10)用户。
        await SeedLedgerAsync("rich", 190);
        await SeedLedgerAsync("poor", 8);
        await SeedTransactionAsync("poor", -60, start.AddDays(1));

        var svc = new ArenaAiqiBatchService(Db(), NullLogger<ArenaAiqiBatchService>.Instance);
        await svc.RunWeekAsync("2026-02-02", start, end);

        var nf = await Db().GetCollection<ArenaNetflowResultRecord>(AccountingMongoSetup.NetflowResultsCollectionName)
            .Find(Builders<ArenaNetflowResultRecord>.Filter.Eq(x => x.WeekKey, "2026-02-02")).FirstAsync();
        Assert.False(nf.InflationAlert);
        Assert.True(nf.WarmupPackIssued);

        // poor 用户 (8) +15 → 23；rich 用户不受影响。
        var poor = await Db().GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName)
            .Find(Builders<UserPointsLedgerRecord>.Filter.Eq(x => x.UserId, "poor")).FirstAsync();
        Assert.Equal(23, poor.Balance);
        var warmTx = await Db().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName)
            .Find(Builders<UserPointsTransactionRecord>.Filter.Eq(x => x.Type, "warmup_pack")).ToListAsync();
        Assert.Single(warmTx);
        Assert.Equal(15, warmTx[0].Delta);
    }

    [Fact]
    public void StartOfWeek_returns_monday()
    {
        // 2026-02-04 是周三 → 周一为 2026-02-02
        Assert.Equal(new DateTime(2026, 2, 2), ArenaAiqiBatchService.StartOfWeek(new DateTime(2026, 2, 4)));
        // 周一本身
        Assert.Equal(new DateTime(2026, 2, 2), ArenaAiqiBatchService.StartOfWeek(new DateTime(2026, 2, 2)));
    }
}
