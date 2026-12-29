using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Mongo;
using JIssWeb.Accounting.Api.Services;
using JIssWeb.Common;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace JIssWeb.Accounting.Api.Tests;

[Collection("Accounting")]
public sealed class ArenaSeasonArchiveTests(AccountingIntegrationFixture fx)
{
    private static readonly DateTime Jan = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private sealed class Clock : TimeProvider
    {
        internal DateTime Now { get; set; } = Jan;
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private readonly Clock _clock = new();
    private IMongoDatabase Db => fx.GetDatabase();
    private IMongoCollection<UserPointsTransactionRecord> Transactions =>
        Db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
    private IMongoCollection<BsonDocument> Archives => Db.GetCollection<BsonDocument>("arena_season_archives");
    private ArenaSeasonService Reader => new(Db, _clock);
    private ArenaSeasonArchiveService Worker => new(Db, _clock, NullLogger<ArenaSeasonArchiveService>.Instance);

    private static UserPointsTransactionRecord Tx(int delta, DateTime utc, string sub = "me") =>
        new()
        {
            UserId = sub, Delta = delta, OccurredAtUtc = utc, BalanceAfter = 175,
            TxId = Guid.NewGuid().ToString(), Type = delta > 0 ? ArenaSourceEventType.Hit : ArenaSourceEventType.Miss,
        };

    [Fact]
    public async Task Automated_rollover_archives_completed_quarters_only_without_touching_wallet_or_inventory()
    {
        await fx.ClearAsync();
        var ledger = Db.GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
        var inventory = Db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
        await ledger.InsertOneAsync(new UserPointsLedgerRecord { UserId = "me", Balance = 175 });
        await inventory.InsertOneAsync(new UserSkillInventoryRecord { UserId = "me", SkillId = DetectiveSkillCatalog.DeathShield });
        var first = Jan.AddMonths(-3);
        await Transactions.InsertManyAsync([
            Tx(100, first.AddYears(-2)), Tx(80, first), Tx(-5, Jan.AddMilliseconds(-1)),
            Tx(75, first.AddMonths(1), "other"), Tx(50, Jan, "other"),
        ]);
        _clock.Now = Jan.AddMilliseconds(-1);
        await Worker.RunOnceAsync();
        Assert.Equal(1, await Archives.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
        var before = (await Reader.ReadAsync("me", "quarter"))!;
        Assert.Equal("2026-Q4", before.Period);
        Assert.Equal("open", before.Status);
        Assert.Equal(75, before.Mine!.Score);

        _clock.Now = Jan;
        var current = (await Reader.ReadAsync("me", "quarter"))!;
        Assert.Equal("2027-Q1", current.Period);
        Assert.Null(current.Mine);
        Assert.Equal(0, Assert.Single(current.Months).Score);
        Assert.Equal("closed", (await Reader.ReadAsync("me", "2026-Q4"))!.Status);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Worker.RunOnceAsync()));
        await Worker.RunOnceAsync();
        var archived = (await Reader.ReadAsync("me", "2026-Q4"))!;
        Assert.Equal("archived", archived.Status);
        Assert.Equal(before.Mine, archived.Mine);
        Assert.Equal(before.Months.ToArray(), archived.Months.ToArray());
        Assert.Equal(new SeasonStanding(1, 75, 2), Assert.Single(archived.Leaders));
        Assert.Equal(3, await Archives.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
        Assert.Equal("archived", (await Reader.ReadAsync("me", "2024-Q4"))!.Status);
        Assert.Equal(80, (await Reader.ReadAsync("me", "2026-10"))!.Mine!.Score);
        var november = (await Reader.ReadAsync("me", "2026-11"))!;
        Assert.Equal("archived", november.Status);
        Assert.Equal(1, november.Participants);
        Assert.Null(november.Mine);
        Assert.Equal(-5, (await Reader.ReadAsync("me", "2026-12"))!.Mine!.Score);
        Assert.Equal(175, (await ledger.Find(x => x.UserId == "me").SingleAsync()).Balance);
        Assert.Equal(5, await Transactions.CountDocumentsAsync(FilterDefinition<UserPointsTransactionRecord>.Empty));
        Assert.Equal(1, await inventory.CountDocumentsAsync(x => !x.Consumed));
    }

    [Fact]
    public async Task Partial_archive_is_never_read_as_a_complete_result_and_a_retry_recovers_late_postings()
    {
        await fx.ClearAsync();
        var time = Jan.AddDays(-1);
        await Transactions.InsertOneAsync(Tx(50, time));
        await Worker.RunOnceAsync();
        // 归档后补到同一用户和另一位参赛者。临时数据库拒绝更新旧行。
        await Transactions.InsertManyAsync([Tx(-2, time), Tx(80, time, "other")]);
        Task Validate(BsonDocument filter) => Db.RunCommandAsync<BsonDocument>(
            new BsonDocument { { "collMod", "arena_season_archives" }, { "validator", filter } });
        await Validate(new BsonDocument("Score", new BsonDocument("$ne", 48)));
        try
        {
            var error = await Assert.ThrowsAsync<MongoCommandException>(() => Worker.RunOnceAsync());
            Assert.Equal(121, error.Code);
            var pending = (await Reader.ReadAsync("me", "2026-Q4"))!;
            Assert.Equal("closed", pending.Status);
            Assert.Equal(2, pending.Participants);
            Assert.Equal(2, pending.Mine!.Rank);
            Assert.Equal(48, pending.Mine.Score);
            Assert.Equal(48, (await Reader.ReadAsync("me", "2026-12"))!.Mine!.Score);
            Assert.Null((await Reader.ReadAsync("me", "quarter"))!.Mine);
        }
        finally
        {
            await Validate(new BsonDocument());
        }
        await Worker.RunOnceAsync();
        await Worker.RunOnceAsync();
        var recovered = (await Reader.ReadAsync("me", "2026-Q4"))!;
        Assert.Equal("archived", recovered.Status);
        Assert.Equal(48, recovered.Mine!.Score);
        Assert.Equal(2, recovered.Mine.Rank);
        Assert.Equal(2, await Archives.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
        var personal = await Archives.Find(Builders<BsonDocument>.Filter.Eq("_id.UserId", "me")).SingleAsync();
        Assert.Equal(2, personal["Entries"].ToInt64());
        Assert.DoesNotContain("Balance", personal.ToJson());
        Assert.DoesNotContain("TxId", personal.ToJson());
    }
}
