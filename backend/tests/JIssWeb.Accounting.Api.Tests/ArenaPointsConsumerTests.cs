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
public class ArenaPointsConsumerTests(AccountingIntegrationFixture fx)
{
    private static readonly string Events = "arena_points_events";

    private IMongoCollection<ArenaSourceEventRecord> EventsCol()
        => fx.GetDatabase().GetCollection<ArenaSourceEventRecord>(Events);

    private ArenaPointsConsumerService Create() => new(fx.GetDatabase(), NullLogger<ArenaPointsConsumerService>.Instance);

    private async Task<ArenaSourceEventRecord> SeedEventAsync(string userId, string type, int delta, string week = "2026-W47")
    {
        var ev = new ArenaSourceEventRecord
        {
            Id = ObjectId.GenerateNewId().ToString(),
            EventId = $"{week}|{userId}|target_{userId}|{type}",
            UserId = userId,
            Type = type,
            Delta = delta,
            TargetUserId = "target_" + userId,
            WeekId = week,
            OccurredAtUtc = DateTime.UtcNow,
            NotifyEligible = type == "accusation_hit",
        };
        await fx.PublishWeekAsync(week);
        await EventsCol().InsertOneAsync(ev);
        return ev;
    }

    private async Task<int> BalanceOfAsync(string userId)
    {
        var ledger = fx.GetDatabase().GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
        var doc = await ledger.Find(Builders<UserPointsLedgerRecord>.Filter.Eq(x => x.UserId, userId)).FirstOrDefaultAsync();
        return doc?.Balance ?? 0;
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("settling", false)]
    [InlineData("revealing", true)]
    [InlineData("completed", false)]
    public async Task Settlement_waits_for_publication_without_consuming_shields_or_passing_the_blocked_event(
        string? state, bool hasTime)
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var inventory = db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
        var receipts = db.GetCollection<ArenaPointsConsumedEventRecord>(AccountingMongoSetup.ConsumedEventsCollectionName);
        var cursor = db.GetCollection<ArenaPointsConsumerStateRecord>(AccountingMongoSetup.ConsumerStateCollectionName);
        await inventory.InsertOneAsync(new UserSkillInventoryRecord { UserId = "me", SkillId = DetectiveSkillCatalog.DeathShield });
        var first = await SeedEventAsync("me", "accusation_hit", 50, "past");
        var blocked = await SeedEventAsync("me", "accusation_miss", -5, "pending");
        await SeedEventAsync("me", "accusation_hit", 70, "pending");
        var last = await SeedEventAsync("me", "accusation_hit", 80, "later");
        var jobs = db.GetCollection<BsonDocument>("arena_reveal_jobs");
        await jobs.DeleteOneAsync(x => x["WeekKey"] == "pending");
        if (state is not null)
            await jobs.InsertOneAsync(new BsonDocument
            {
                { "WeekKey", "pending" }, { "State", state },
                { "PublishedAtUtc", hasTime ? new BsonDateTime(DateTime.UtcNow) : BsonNull.Value },
            });

        var service = Create();
        await service.RunOnceAsync();
        await service.RunOnceAsync();
        Assert.Equal(50, await BalanceOfAsync("me"));
        Assert.Equal(first.Id, (await cursor.Find(x => x.Id == "singleton").SingleAsync()).LastProcessedId);
        Assert.False(await receipts.Find(x => x.EventId == blocked.EventId).AnyAsync());
        Assert.False(await inventory.Find(x => x.Consumed).AnyAsync());

        await fx.PublishWeekAsync("pending");
        await service.RunOnceAsync();
        await service.RunOnceAsync();
        Assert.Equal(200, await BalanceOfAsync("me"));
        Assert.Equal(last.Id, (await cursor.Find(x => x.Id == "singleton").SingleAsync()).LastProcessedId);
        Assert.Equal(4, await receipts.CountDocumentsAsync(x => !x.Pending));
        Assert.True(await inventory.Find(x => x.Consumed).AnyAsync());
    }

    [Fact]
    public async Task Reveal_event_with_producer_timestamp_can_be_spent_and_is_not_replayed()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        // 使用 Model.Api 写入的原始 BSON，避免读写同一个镜像类型掩盖契约错误。
        var occurredAt = new DateTime(2026, 12, 25, 14, 1, 0, DateTimeKind.Utc);
        var original = new BsonDocument
        {
            { "_id", ObjectId.GenerateNewId().ToString() },
            { "EventId", "week|player|hidden|accusation_hit" },
            { "UserId", "player" }, { "TargetUserId", "hidden" },
            { "Type", "accusation_hit" }, { "Delta", 60 }, { "WeekId", "2026-12-25" },
            { "AccusationId", "internal" }, { "OccurredAt", occurredAt }, { "NotifyEligible", true },
        };
        var events = db.GetCollection<BsonDocument>(Events);
        await fx.PublishWeekAsync("2026-12-25");
        await events.InsertOneAsync(original);
        await Create().RunOnceAsync();
        var purchase = await new ArenaSkillService(db).PurchaseAsync("player", DetectiveSkillCatalog.BehaviorScan);
        Assert.True(purchase.Success);
        await Create().RunOnceAsync();
        Assert.Equal(30, await BalanceOfAsync("player"));
        var tx = db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        var earned = await tx.Find(t => t.Type == "accusation_hit").SingleAsync();
        Assert.Equal(occurredAt, earned.OccurredAtUtc);
        Assert.Equal(60, earned.Delta);
        Assert.Equal(original, await events.Find(FilterDefinition<BsonDocument>.Empty).SingleAsync());
    }

    private async Task RejectWriteAsync(string collection, BsonDocument validator)
    {
        var db = fx.GetDatabase();
        Task Configure(BsonDocument rule) => db.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "collMod", collection }, { "validator", rule },
        });
        await Configure(validator);
        try
        {
            await Assert.ThrowsAnyAsync<MongoException>(() => Create().RunOnceAsync());
        }
        finally
        {
            await Configure(new BsonDocument());
        }
    }

    [Fact]
    public async Task A_rejected_balance_write_is_retried_before_later_events()
    {
        await fx.ClearAsync();
        await SeedEventAsync("resume", "accusation_hit", 50);
        await SeedEventAsync("resume", "accusation_miss", -5);
        await RejectWriteAsync(AccountingMongoSetup.LedgerCollectionName,
            new BsonDocument("Balance", new BsonDocument("$ne", 50)));
        Assert.Equal(0, await BalanceOfAsync("resume"));
        await Create().RunOnceAsync();
        Assert.Equal(45, await BalanceOfAsync("resume"));
        var tx = fx.GetDatabase().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        Assert.Equal(2, await tx.CountDocumentsAsync(t => t.UserId == "resume"));
    }

    [Fact]
    public async Task Rejected_transaction_is_recovered_with_the_original_balance_after_an_intervening_purchase()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var ev = await SeedEventAsync("retry", "accusation_hit", 80);
        await RejectWriteAsync(AccountingMongoSetup.TransactionsCollectionName,
            new BsonDocument("Type", new BsonDocument("$ne", "accusation_hit")));
        Assert.Equal(80, await BalanceOfAsync("retry"));
        Assert.True((await new ArenaSkillService(db).PurchaseAsync("retry", DetectiveSkillCatalog.BehaviorScan)).Success);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Create().RunOnceAsync()));
        Assert.Equal(50, await BalanceOfAsync("retry"));
        var tx = db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        var earned = await tx.Find(t => t.Type == "accusation_hit").SingleAsync();
        Assert.Equal(80, earned.BalanceAfter);
        Assert.Equal(80, earned.Delta);
        Assert.Equal(ev.OccurredAtUtc, earned.OccurredAtUtc, TimeSpan.FromMilliseconds(1));
        Assert.DoesNotContain(ev.EventId, earned.ToJson());
        Assert.DoesNotContain(ev.TargetUserId, earned.ToJson());
    }

    private static ArenaSourceEventRecord Delayed(string type, int delta) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(), EventId = "old|late|private|" + type,
        UserId = "late", TargetUserId = "private", WeekId = "old", Type = type, Delta = delta,
        OccurredAtUtc = new DateTime(2025, 12, 26, 14, 0, 0, DateTimeKind.Utc),
    };

    [Fact]
    public async Task Delivery_must_finish_before_spending_rewards_or_consuming_a_shield()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var jobs = db.GetCollection<BsonDocument>("arena_reveal_jobs");
        var inventory = db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
        await inventory.InsertOneAsync(new UserSkillInventoryRecord { UserId = "me", SkillId = DetectiveSkillCatalog.DeathShield });
        await SeedEventAsync("me", ArenaSourceEventType.Hit, 50);
        await SeedEventAsync("me", ArenaSourceEventType.Miss, -5);
        await jobs.UpdateOneAsync(new BsonDocument(), Builders<BsonDocument>.Update.Set("Deliveries", new BsonArray()));
        await Create().RunOnceAsync();
        Assert.Equal(0, await BalanceOfAsync("me"));
        Assert.False(await inventory.Find(x => x.Consumed).AnyAsync());
        await jobs.UpdateOneAsync(new BsonDocument(), Builders<BsonDocument>.Update.Unset("Deliveries"));
        await Create().RunOnceAsync();
        Assert.Equal(50, await BalanceOfAsync("me"));
        Assert.True(await inventory.Find(x => x.Consumed).AnyAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unpublished_late_miss_must_block_later_credits_across_restarts(bool hasReadyPrefix)
    {
        await fx.ClearAsync();
        var prefix = hasReadyPrefix ? Delayed(ArenaSourceEventType.Hit, 70) : null;
        if (prefix is not null)
        {
            prefix.UserId = "other";
            prefix.WeekId = "ready";
            await fx.PublishWeekAsync("ready");
        }
        var miss = Delayed(ArenaSourceEventType.Miss, -5);
        await SeedEventAsync("first", ArenaSourceEventType.Hit, 50, "checkpoint");
        await Create().RunOnceAsync();
        if (prefix is not null) await EventsCol().InsertOneAsync(prefix);
        await EventsCol().InsertOneAsync(miss);
        await SeedEventAsync("late", ArenaSourceEventType.Hit, 50, "new");
        await Task.WhenAll(Create().RunOnceAsync(), Create().RunOnceAsync());
        await Create().RunOnceAsync();
        if (hasReadyPrefix) Assert.Equal(70, await BalanceOfAsync("other"));
        Assert.Equal(0, await BalanceOfAsync("late"));
        await fx.PublishWeekAsync("old");
        await Task.WhenAll(Create().RunOnceAsync(), Create().RunOnceAsync());
        await Create().RunOnceAsync();
        Assert.Equal(50, await BalanceOfAsync("late"));
        var tx = fx.GetDatabase().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        Assert.Equal(50, (await tx.Find(t => t.UserId == "late").SingleAsync()).BalanceAfter);
        var receipts = fx.GetDatabase().GetCollection<ArenaPointsConsumedEventRecord>(AccountingMongoSetup.ConsumedEventsCollectionName);
        Assert.True(await receipts.Find(r => r.EventId == miss.EventId && !r.Pending).AnyAsync());
    }

    [Fact]
    public async Task Legacy_completion_without_verified_delivery_cannot_change_balances()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        await SeedEventAsync("late", ArenaSourceEventType.Hit, 50, "legacy");
        var jobs = db.GetCollection<BsonDocument>("arena_reveal_jobs");
        await jobs.UpdateOneAsync(new BsonDocument("WeekKey", "legacy"), Builders<BsonDocument>.Update.Unset("DeliveredAtUtc"));
        await Create().RunOnceAsync();
        Assert.Equal(0, await BalanceOfAsync("late"));
        await jobs.UpdateOneAsync(new BsonDocument("WeekKey", "legacy"), Builders<BsonDocument>.Update.CurrentDate("DeliveredAtUtc"));
        await Create().RunOnceAsync();
        Assert.Equal(50, await BalanceOfAsync("late"));
    }

    [Fact]
    public async Task Legacy_cursor_revisits_late_events_beyond_the_first_review_page()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var late = Delayed(ArenaSourceEventType.Hit, 70);
        var previous = Enumerable.Range(0, 205).Select(i => new ArenaSourceEventRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), EventId = "paid" + i, UserId = "late",
            WeekId = "new", Type = ArenaSourceEventType.Hit, Delta = 5,
        }).ToList();
        await EventsCol().InsertManyAsync(previous);
        var paid = db.GetCollection<BsonDocument>(AccountingMongoSetup.ConsumedEventsCollectionName);
        await paid.InsertManyAsync(previous.Select(e => new BsonDocument("EventId", e.EventId)));
        await fx.PublishWeekAsync("new");
        await db.GetCollection<BsonDocument>(AccountingMongoSetup.ConsumerStateCollectionName).InsertOneAsync(
            new BsonDocument { { "_id", "singleton" }, { "LastProcessedId", previous[^1].Id } });
        await EventsCol().InsertOneAsync(late);
        await fx.PublishWeekAsync("old");
        for (var i = 0; i < 3; i++) await Create().RunOnceAsync();
        Assert.Equal(70, await BalanceOfAsync("late"));
    }

    [Fact]
    public async Task Lower_id_committed_after_the_checkpoint_is_paid_once_in_its_original_quarter()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var late = Delayed(ArenaSourceEventType.Hit, 70);
        var later = await SeedEventAsync("late", ArenaSourceEventType.Hit, 50, "new");
        await Create().RunOnceAsync();
        await EventsCol().InsertOneAsync(late);
        await Create().RunOnceAsync();
        Assert.Equal(50, await BalanceOfAsync("late"));
        await fx.PublishWeekAsync("old");
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Create().RunOnceAsync()));
        await Create().RunOnceAsync();
        Assert.Equal(120, await BalanceOfAsync("late"));
        var tx = db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        Assert.Equal(2, await tx.CountDocumentsAsync(_ => true));
        Assert.Equal(120, (await tx.Find(t => t.Delta == 70).SingleAsync()).BalanceAfter);
        var season = new ArenaSeasonService(db, TimeProvider.System);
        Assert.Equal(70, (await season.ReadAsync("late", "2025-Q4"))!.Mine!.Score);
        var cursor = db.GetCollection<ArenaPointsConsumerStateRecord>(AccountingMongoSetup.ConsumerStateCollectionName);
        Assert.Equal(later.Id, (await cursor.Find(x => x.Id == "singleton").SingleAsync()).LastProcessedId);
    }

    [Fact]
    public async Task Backfill_cannot_displace_an_unfinished_snapshot_or_reuse_a_shield()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var miss = Delayed(ArenaSourceEventType.Miss, -5);
        var late = Delayed(ArenaSourceEventType.Hit, 70);
        await SeedEventAsync("late", ArenaSourceEventType.Hit, 50, "new");
        var inventory = db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
        await inventory.InsertManyAsync(Enumerable.Range(0, 2).Select(_ =>
            new UserSkillInventoryRecord { UserId = "late", SkillId = DetectiveSkillCatalog.DeathShield }));
        await RejectWriteAsync(AccountingMongoSetup.TransactionsCollectionName, new BsonDocument("Delta", 70));
        await EventsCol().InsertManyAsync([miss, late]);
        await fx.PublishWeekAsync("old");
        await Create().RunOnceAsync();
        await Create().RunOnceAsync();
        Assert.Equal(120, await BalanceOfAsync("late"));
        var tx = db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        Assert.Equal(50, (await tx.Find(t => t.Delta == 50).SingleAsync()).BalanceAfter);
        Assert.Equal(120, (await tx.Find(t => t.Delta == 70).SingleAsync()).BalanceAfter);
        Assert.Equal(1, await inventory.CountDocumentsAsync(t => t.Consumed));
    }

    [Fact]
    public async Task A_late_append_during_a_stalled_write_cannot_reorder_the_claimed_batch()
    {
        await fx.ClearAsync();
        var late = Delayed(ArenaSourceEventType.Hit, 70);
        await SeedEventAsync("late", ArenaSourceEventType.Hit, 50, "new");
        await SeedEventAsync("late", ArenaSourceEventType.Miss, -5, "new");
        await fx.BeforeFirstLedgerWriteAsync(
            d => new ArenaPointsConsumerService(d, NullLogger<ArenaPointsConsumerService>.Instance).RunOnceAsync(),
            async () =>
            {
                await EventsCol().InsertOneAsync(late);
                await fx.PublishWeekAsync("old");
                await Create().RunOnceAsync();
            });
        await Create().RunOnceAsync();
        Assert.Equal(115, await BalanceOfAsync("late"));
        var tx = fx.GetDatabase().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        Assert.Equal(50, (await tx.Find(t => t.Delta == 50).SingleAsync()).BalanceAfter);
        Assert.Equal(115, (await tx.Find(t => t.Delta == 70).SingleAsync()).BalanceAfter);
    }

    [Fact]
    public async Task A_stalled_consumer_cannot_apply_an_earlier_event_twice_or_skip_it()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        await SeedEventAsync("ordered", "accusation_hit", 50);
        await SeedEventAsync("ordered", "accusation_miss", -5);
        await fx.BeforeFirstLedgerWriteAsync(
            d => new ArenaPointsConsumerService(d, NullLogger<ArenaPointsConsumerService>.Instance).RunOnceAsync(),
            () => Create().RunOnceAsync());
        Assert.Equal(45, await BalanceOfAsync("ordered"));
        var tx = db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        Assert.Equal(2, await tx.CountDocumentsAsync(t => t.UserId == "ordered"));
        Assert.Equal(50, (await tx.Find(t => t.Type == "accusation_hit").SingleAsync()).BalanceAfter);
    }

    [Fact]
    public async Task A_retry_after_the_shield_is_spent_cannot_spend_a_second_shield()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var inventory = db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
        await inventory.InsertManyAsync(Enumerable.Range(0, 2).Select(_ =>
            new UserSkillInventoryRecord { UserId = "shield", SkillId = DetectiveSkillCatalog.DeathShield }));
        await SeedEventAsync("shield", "accusation_miss", -5);
        // 允许领取事件，拒绝最后一步完成标记。
        await RejectWriteAsync(AccountingMongoSetup.ConsumedEventsCollectionName, new BsonDocument("Pending", true));
        Assert.Equal(1, await inventory.CountDocumentsAsync(s => s.Consumed));
        await Create().RunOnceAsync();
        Assert.Equal(1, await inventory.CountDocumentsAsync(s => s.Consumed));
        await SeedEventAsync("shield", "accusation_miss", -5, "2026-W48");
        await Create().RunOnceAsync();
        Assert.Equal(2, await inventory.CountDocumentsAsync(s => s.Consumed));
    }

    [Fact]
    public async Task Startup_drains_a_backlog_without_waiting_for_a_timer_between_pages()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        await fx.PublishWeekAsync("backlog");
        var backlog = Enumerable.Range(1, 201).Select(index => new ArenaSourceEventRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), EventId = $"previous-{index}", UserId = "backlog", WeekId = "backlog",
            Type = "accusation_hit", Delta = 50, OccurredAtUtc = DateTime.UtcNow,
        }).ToList();
        await EventsCol().InsertManyAsync(backlog);
        var consumed = db.GetCollection<ArenaPointsConsumedEventRecord>(AccountingMongoSetup.ConsumedEventsCollectionName);
        await consumed.InsertManyAsync(backlog.Take(200).Select(e => new ArenaPointsConsumedEventRecord { EventId = e.EventId }));
        await Create().RunOnceAsync();
        Assert.Equal(50, await BalanceOfAsync("backlog"));
        Assert.Equal(201, await consumed.CountDocumentsAsync(FilterDefinition<ArenaPointsConsumedEventRecord>.Empty));
        Assert.False(await consumed.Find(x => x.Pending).AnyAsync());
    }

    [Fact]
    public async Task Retrying_after_a_completed_debit_cannot_redeem_a_newly_purchased_shield()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var ledger = db.GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
        await ledger.InsertOneAsync(new UserPointsLedgerRecord { UserId = "late-buyer", Balance = 90 });
        await SeedEventAsync("late-buyer", "accusation_miss", -5);
        await RejectWriteAsync(AccountingMongoSetup.ConsumedEventsCollectionName, new BsonDocument("Pending", true));
        Assert.True((await new ArenaSkillService(db).PurchaseAsync("late-buyer", DetectiveSkillCatalog.DeathShield)).Success);
        await Create().RunOnceAsync();
        var shop = await new ArenaSkillService(db).GetShopAsync("late-buyer");
        Assert.Equal(1, shop.Skills.Single(s => s.SkillId == DetectiveSkillCatalog.DeathShield).Owned);
        Assert.Equal(35, shop.Balance);
        var tx = db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        Assert.Equal(85, (await tx.Find(t => t.Type == "accusation_miss").SingleAsync()).BalanceAfter);
    }

    [Fact]
    public async Task Existing_completion_markers_remain_final_even_if_the_checkpoint_is_lost()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var ev = await SeedEventAsync("existing", "accusation_hit", 50);
        var consumed = db.GetCollection<BsonDocument>(AccountingMongoSetup.ConsumedEventsCollectionName);
        await consumed.InsertOneAsync(new BsonDocument("EventId", ev.EventId));
        await Create().RunOnceAsync();
        Assert.Equal(0, await BalanceOfAsync("existing"));
    }

    [Fact]
    public async Task Hit_event_increases_balance_by_50_and_writes_one_transaction()
    {
        await fx.ClearAsync();
        await SeedEventAsync("u1", "accusation_hit", 50);
        await Create().RunOnceAsync();

        Assert.Equal(50, await BalanceOfAsync("u1"));

        var tx = fx.GetDatabase().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        var list = await tx.Find(Builders<UserPointsTransactionRecord>.Filter.Eq(x => x.UserId, "u1")).ToListAsync();
        Assert.Single(list);
        Assert.Equal(50, list[0].Delta);
        Assert.Equal(50, list[0].BalanceAfter);
        Assert.DoesNotContain("eventId", list[0].ToString());
    }

    [Fact]
    public async Task Miss_event_decreases_balance_by_5()
    {
        await fx.ClearAsync();
        var ledger = fx.GetDatabase().GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
        await ledger.InsertOneAsync(new UserPointsLedgerRecord { UserId = "u2", Balance = 10 });
        await SeedEventAsync("u2", "accusation_miss", -5);
        await Create().RunOnceAsync();

        Assert.Equal(5, await BalanceOfAsync("u2"));
        var tx = fx.GetDatabase().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        var list = await tx.Find(Builders<UserPointsTransactionRecord>.Filter.Eq(x => x.UserId, "u2")).ToListAsync();
        Assert.Single(list);
        Assert.Equal(-5, list[0].Delta);
    }

    [Fact]
    public async Task Replaying_same_event_does_not_double_count()
    {
        await fx.ClearAsync();
        await SeedEventAsync("u3", "accusation_hit", 50);
        var svc = Create();
        await svc.RunOnceAsync();
        await svc.RunOnceAsync(); // 重放：事件仍在集合中，但已被消费去重

        Assert.Equal(50, await BalanceOfAsync("u3"));
        var tx = fx.GetDatabase().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        var list = await tx.Find(Builders<UserPointsTransactionRecord>.Filter.Eq(x => x.UserId, "u3")).ToListAsync();
        Assert.Single(list);
    }

    [Fact]
    public async Task Negative_balance_floor_clamps_to_zero_with_real_delta()
    {
        await fx.ClearAsync();
        // 预置余额 2，再 miss -5 → 钳到 0，流水 delta = -2。
        var ledger = fx.GetDatabase().GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
        await ledger.InsertOneAsync(new UserPointsLedgerRecord { UserId = "u4", Balance = 2 });

        await SeedEventAsync("u4", "accusation_miss", -5);
        await Create().RunOnceAsync();

        Assert.Equal(0, await BalanceOfAsync("u4"));
        var tx = fx.GetDatabase().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        var list = await tx.Find(Builders<UserPointsTransactionRecord>.Filter.Eq(x => x.UserId, "u4")).ToListAsync();
        Assert.Single(list);
        Assert.Equal(-2, list[0].Delta); // 真实扣减
        Assert.Equal(0, list[0].BalanceAfter);
    }

    [Fact]
    public async Task Death_shield_waives_miss_penalty_and_is_consumed_once()
    {
        await fx.ClearAsync();
        var inv = fx.GetDatabase().GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
        await inv.InsertOneAsync(new UserSkillInventoryRecord { UserId = "u5", SkillId = DetectiveSkillCatalog.DeathShield, Consumed = false });

        await SeedEventAsync("u5", "accusation_miss", -5);
        await Create().RunOnceAsync();

        Assert.Equal(0, await BalanceOfAsync("u5")); // 无扣分
        var tx = fx.GetDatabase().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        var list = await tx.Find(Builders<UserPointsTransactionRecord>.Filter.Eq(x => x.UserId, "u5")).ToListAsync();
        Assert.Empty(list); // 免死护盾不产生流水

        var after = await inv.Find(Builders<UserSkillInventoryRecord>.Filter.Eq(x => x.UserId, "u5")).FirstOrDefaultAsync();
        Assert.NotNull(after);
        Assert.True(after!.Consumed); // 护盾核销
    }

    [Fact]
    public async Task Death_shield_not_owned_still_applies_miss_penalty()
    {
        await fx.ClearAsync();
        var ledger = fx.GetDatabase().GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
        await ledger.InsertOneAsync(new UserPointsLedgerRecord { UserId = "u6", Balance = 10 });
        await SeedEventAsync("u6", "accusation_miss", -5);
        await Create().RunOnceAsync();

        Assert.Equal(5, await BalanceOfAsync("u6"));
    }
}
