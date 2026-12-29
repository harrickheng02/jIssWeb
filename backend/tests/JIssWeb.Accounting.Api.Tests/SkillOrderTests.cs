using System.Security.Claims;
using System.Text.Json;
using JIssWeb.Accounting.Api.Controllers;
using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Mongo;
using JIssWeb.Accounting.Api.Services;
using JIssWeb.Common;
using JIssWeb.Common.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace JIssWeb.Accounting.Api.Tests;

[Collection("Accounting")]
public class SkillOrderTests(AccountingIntegrationFixture fx)
{
    private const string Scan = DetectiveSkillCatalog.BehaviorScan;
    private const string Shield = DetectiveSkillCatalog.DeathShield;
    private const string Buyer = "order-buyer";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private IMongoDatabase Db => fx.GetDatabase();
    private IMongoCollection<UserPointsLedgerRecord> Ledgers =>
        Db.GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
    private IMongoCollection<UserPointsTransactionRecord> Transactions =>
        Db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
    private IMongoCollection<UserSkillInventoryRecord> Items =>
        Db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);

    private async Task ResetAsync(int balance = 300)
    {
        await fx.ClearAsync();
        await Ledgers.InsertOneAsync(new UserPointsLedgerRecord { UserId = Buyer, Balance = balance });
    }

    private SkillsController Controller(string user = Buyer, IMongoDatabase? db = null)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim("sub", user), new Claim("userId", user), new Claim(ForumRoleClaim.Name, ForumRoleClaim.Admin),
        }, "test");
        return new SkillsController(new ArenaSkillService(db ?? Db))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) },
            },
        };
    }

    private async Task<ApiResult<object>> Purchase(string? orderId, string skillId = Scan, string user = Buyer, IMongoDatabase? db = null)
    {
        var body = JsonSerializer.Serialize(new { skillId, orderId }, Json);
        var request = JsonSerializer.Deserialize<SkillPurchaseRequest>(body, Json)!;
        var result = await Controller(user, db).Purchase(request);
        return Assert.IsType<ApiResult<object>>(Assert.IsType<OkObjectResult>(result).Value);
    }

    private static JsonElement Receipt(ApiResult<object> result)
    {
        Assert.True(result.Success, result.Message);
        return JsonSerializer.SerializeToElement(result.Data, Json);
    }

    private async Task<int> Balance(string user = Buyer)
        => (await Ledgers.Find(l => l.UserId == user).SingleAsync()).Balance;

    [Fact]
    public async Task A_concurrent_order_is_charged_only_once_across_service_instances()
    {
        await ResetAsync(600);
        var key = Guid.NewGuid().ToString();
        var replies = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Purchase(key)));
        Assert.Equal(570, await Balance());
        Assert.Equal(1, await Transactions.CountDocumentsAsync(x => x.UserId == Buyer));
        Assert.Equal(1, await Items.CountDocumentsAsync(x => x.UserId == Buyer && !x.Consumed));
        foreach (var reply in replies)
        {
            var receipt = Receipt(reply);
            Assert.Equal(key, receipt.GetProperty("orderId").GetString());
            Assert.Equal(30, receipt.GetProperty("price").GetInt32());
            Assert.Equal(570, receipt.GetProperty("balanceAfter").GetInt32());
            Assert.Equal("available", receipt.GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task Replay_after_use_preserves_the_initial_amount_and_cannot_reactivate_stock()
    {
        await ResetAsync();
        var key = Guid.NewGuid().ToString();
        var first = Receipt(await Purchase(key));
        await Items.UpdateOneAsync(i => i.UserId == Buyer, Builders<UserSkillInventoryRecord>.Update.Set(i => i.Consumed, true));
        Receipt(await Purchase(Guid.NewGuid().ToString(), Shield));
        var replay = Receipt(await Purchase(key.ToUpperInvariant()));
        Assert.Equal(220, await Balance());
        Assert.Equal(270, replay.GetProperty("balanceAfter").GetInt32());
        Assert.Equal(first.GetProperty("purchasedAtUtc").GetDateTime(), replay.GetProperty("purchasedAtUtc").GetDateTime());
        Assert.Equal("used", replay.GetProperty("status").GetString());
        Assert.False(await Items.Find(i => i.SkillId == Scan && !i.Consumed).AnyAsync());
        Assert.Equal(2, await Transactions.CountDocumentsAsync(t => t.UserId == Buyer));
    }

    [Fact]
    public async Task Key_is_scoped_to_the_buyer_and_cannot_change_the_skill()
    {
        await ResetAsync();
        await Ledgers.InsertOneAsync(new UserPointsLedgerRecord { UserId = "neighbor", Balance = 100 });
        var key = Guid.NewGuid().ToString();
        Assert.True((await Purchase(key)).Success);
        var changed = await Purchase(key, Shield);
        Assert.False(changed.Success);
        Assert.Equal("ORDER_SKILL_MISMATCH", changed.Code);
        Assert.True((await Purchase(key, Shield, "neighbor")).Success);
        Assert.Equal(270, await Balance());
        Assert.Equal(50, await Balance("neighbor"));
    }

    [Fact]
    public async Task Invalid_keys_are_rejected_and_legacy_calls_still_create_separate_orders()
    {
        await ResetAsync();
        foreach (var key in new[] { "", "   ", "secret-person", Guid.Empty.ToString(), new string('a', 128) })
            Assert.Equal("INVALID_ORDER_ID", (await Purchase(key)).Code);
        var first = Receipt(await Purchase(null));
        var second = Receipt(await Purchase(null));
        Assert.NotEqual(first.GetProperty("orderId").GetString(), second.GetProperty("orderId").GetString());
        Assert.Equal(240, await Balance());
    }

    [Fact]
    public async Task A_stalled_first_attempt_cannot_charge_again_after_a_completed_replay()
    {
        await ResetAsync();
        var key = Guid.NewGuid().ToString();
        await fx.BeforeFirstLedgerWriteAsync(
            async db => Assert.True((await Purchase(key, db: db)).Success),
            async () =>
            {
                Assert.True((await Purchase(key)).Success);
                Assert.True((await Purchase(Guid.NewGuid().ToString(), Shield)).Success);
            });
        Assert.Equal(220, await Balance());
        Assert.Equal(2, await Transactions.CountDocumentsAsync(t => t.UserId == Buyer));
    }

    private Task SetValidator(string name, BsonDocument validator) =>
        Db.RunCommandAsync<BsonDocument>(new BsonDocument { { "collMod", name }, { "validator", validator } });

    private async Task InterruptWriteAsync(
        string name, BsonDocument validator, Func<Task<SkillPurchaseResult>> request, string expected = "processing")
    {
        await SetValidator(name, validator);
        try
        {
            var receipt = await request();
            Assert.True(receipt.Success);
            Assert.Equal(expected, receipt.Order!.Status);
        }
        finally { await SetValidator(name, new BsonDocument()); }
    }

    private async Task Recover() =>
        await new SkillOrderRecoveryService(Db,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SkillOrderRecoveryService>.Instance).RunOnceAsync();

    [Theory]
    [InlineData("receipt")]
    [InlineData("activation")]
    [InlineData("cleanup")]
    public async Task A_new_worker_can_finish_every_paid_phase_without_a_second_debit(string phase)
    {
        await ResetAsync(120);
        var key = Guid.NewGuid().ToString();
        var (collection, validator) = phase switch
        {
            "receipt" => (AccountingMongoSetup.TransactionsCollectionName,
                new BsonDocument("Type", new BsonDocument("$ne", "skill_purchase:behavior_scan"))),
            "activation" => (AccountingMongoSetup.SkillInventoryCollectionName,
                new BsonDocument("OrderId", new BsonDocument("$exists", false))),
            _ => (AccountingMongoSetup.LedgerCollectionName,
                new BsonDocument("PendingPurchase", new BsonDocument("$exists", true))),
        };
        await InterruptWriteAsync(collection, validator,
            () => new ArenaSkillService(Db).PurchaseAsync(Buyer, Scan, orderId: key),
            phase == "cleanup" ? "available" : "processing");
        var original = (await Ledgers.Find(l => l.UserId == Buyer).SingleAsync()).PendingPurchase!;
        Assert.Equal(90, await Balance());
        Assert.Equal(key, original.OrderId);
        var shop = await new ArenaSkillService(Db).GetShopAsync(Buyer);
        Assert.Equal(phase == "cleanup" ? 1 : 0, shop.Skills.Single(s => s.SkillId == Scan).Owned);
        if (phase == "cleanup")
        {
            // The recipient may spend the copy before a delayed cleanup retries.
            await Items.UpdateOneAsync(i => i.UserId == Buyer, Builders<UserSkillInventoryRecord>.Update.Set(i => i.Consumed, true));
        }

        // A separate reward must not be mixed into the original receipt.
        await Ledgers.UpdateOneAsync(l => l.UserId == Buyer, Builders<UserPointsLedgerRecord>.Update.Inc(l => l.Balance, 100));
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Recover()));
        await Recover();
        Assert.Equal(190, await Balance());
        var tx = await Transactions.Find(t => t.UserId == Buyer).SingleAsync();
        Assert.Equal(-30, tx.Delta);
        Assert.Equal(90, tx.BalanceAfter);
        Assert.Equal(original.PurchasedAtUtc, tx.OccurredAtUtc);
        var item = await Items.Find(i => i.UserId == Buyer).SingleAsync();
        Assert.Equal(phase == "cleanup", item.Consumed);
        Assert.Equal(key, item.OrderId);
        Assert.False(item.GrantPending);
        Assert.Null((await Ledgers.Find(l => l.UserId == Buyer).SingleAsync()).PendingPurchase);
    }

    [Fact]
    public async Task Held_shield_cannot_absorb_a_miss_until_the_related_receipt_is_written()
    {
        await ResetAsync(100);
        var key = Guid.NewGuid().ToString();
        await InterruptWriteAsync(AccountingMongoSetup.TransactionsCollectionName,
            new BsonDocument("Type", new BsonDocument("$ne", "skill_purchase:death_shield")),
            () => new ArenaSkillService(Db).PurchaseAsync(Buyer, Shield, orderId: key));
        await fx.PublishWeekAsync("purchase");
        var events = Db.GetCollection<ArenaSourceEventRecord>("arena_points_events");
        await events.InsertOneAsync(new ArenaSourceEventRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), EventId = "purchase-shield-test", UserId = Buyer, WeekId = "purchase",
            Type = ArenaSourceEventType.Miss, Delta = -5, OccurredAtUtc = DateTime.UtcNow,
        });
        await new ArenaPointsConsumerService(Db,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ArenaPointsConsumerService>.Instance).RunOnceAsync();
        Assert.Equal(45, await Balance());
        var completed = Receipt(await Purchase(key, Shield));
        Assert.Equal(50, completed.GetProperty("balanceAfter").GetInt32());
        Assert.Equal(1, await Items.CountDocumentsAsync(i => !i.Consumed));
        Assert.Equal(45, await Balance());
    }

    [Fact]
    public async Task A_worker_resumes_an_unreserved_order_without_creating_new_charges()
    {
        await ResetAsync(70);
        var order = new PendingSkillPurchase
        {
            OrderId = Guid.NewGuid().ToString(), SkillId = Scan, Price = 30, BalanceAfter = 70,
            PurchasedAtUtc = DateTime.UtcNow.AddMinutes(-4),
        };
        await Ledgers.UpdateOneAsync(l => l.UserId == Buyer, Builders<UserPointsLedgerRecord>.Update
            .Set(l => l.PendingPurchase, order).Set(l => l.PurchaseVersion, order.ItemId));
        await Task.WhenAll(Recover(), Recover(), Recover());
        Assert.Equal(70, await Balance());
        var item = await Items.Find(i => i.UserId == Buyer).SingleAsync();
        Assert.False(item.Consumed);
        Assert.Equal(order.OrderId, item.OrderId);
        Assert.Equal(1, await Transactions.CountDocumentsAsync(t => t.UserId == Buyer));
    }

    [Fact]
    public async Task A_pending_order_can_be_checked_without_charging_or_returning_private_fields()
    {
        await ResetAsync(120);
        var key = Guid.NewGuid().ToString();
        await InterruptWriteAsync(AccountingMongoSetup.TransactionsCollectionName,
            new BsonDocument("Type", new BsonDocument("$ne", "skill_purchase:behavior_scan")),
            () => new ArenaSkillService(Db).PurchaseAsync(Buyer, Scan, orderId: key));

        var ctrl = Controller();
        var status = Assert.IsType<OkObjectResult>(await ctrl.Order(key));
        var body = Assert.IsType<ApiResult<SkillOrder>>(status.Value).Data!;
        Assert.Equal("processing", body.Status);
        Assert.Equal(90, body.BalanceAfter);
        Assert.Equal(30, body.Price);
        var shop = Assert.IsType<ApiResult<SkillShopSnapshot>>(Assert.IsType<OkObjectResult>(await ctrl.Me()).Value).Data!;
        Assert.Equal(body, shop.PendingOrder);
        Assert.Equal(0, shop.Skills.Single(s => s.SkillId == Scan).Owned);
        Assert.False(await Transactions.Find(t => t.UserId == Buyer).AnyAsync());

        var other = Controller("someone-else");
        Assert.IsType<NotFoundObjectResult>(await other.Order(key));
        Assert.IsType<NotFoundObjectResult>(await ctrl.Order("invalid"));
        Assert.IsType<BadRequestObjectResult>(await other.Orders(key, 10));
        var hidden = Assert.IsType<ApiResult<SkillOrderPage>>(Assert.IsType<OkObjectResult>(
            await other.Orders(null, 10)).Value).Data!;
        Assert.Empty(hidden.Items);

        await Recover();
        var final = Assert.IsType<ApiResult<SkillOrder>>(Assert.IsType<OkObjectResult>(await ctrl.Order(key)).Value).Data!;
        Assert.Equal(body with { Status = "available" }, final);
        Assert.Null((await new ArenaSkillService(Db).GetShopAsync(Buyer)).PendingOrder);
        var fields = JsonSerializer.SerializeToElement(final, Json).EnumerateObject().Select(p => p.Name).Order();
        Assert.Equal(new[] { "balanceAfter", "name", "orderId", "price", "purchasedAtUtc", "skillId", "status" }, fields);
    }

    [Fact]
    public async Task History_cursor_handles_ties_and_new_orders_without_guessing_legacy_prices()
    {
        await ResetAsync(600);
        var keys = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid().ToString()).ToList();
        foreach (var key in keys) Receipt(await Purchase(key));
        var time = DateTime.UtcNow.AddMinutes(-5);
        await Items.UpdateManyAsync(i => i.UserId == Buyer, Builders<UserSkillInventoryRecord>.Update.Set(i => i.GrantedAtUtc, time));
        await Items.InsertOneAsync(new UserSkillInventoryRecord { UserId = Buyer, SkillId = Scan });
        await Items.UpdateOneAsync(i => i.OrderId == keys[0],
            Builders<UserSkillInventoryRecord>.Update.Set(i => i.Consumed, true));

        var ctrl = Controller();
        async Task<SkillOrderPage> Page(string? before = null) => Assert.IsType<ApiResult<SkillOrderPage>>(
            Assert.IsType<OkObjectResult>(await ctrl.Orders(before, 2)).Value).Data!;

        var first = await Page();
        Assert.Equal(2, first.Items.Count);
        Assert.Equal(first.Items.Last().OrderId, first.NextCursor);
        Receipt(await Purchase(Guid.NewGuid().ToString(), Shield));
        var next = await Page(first.NextCursor);
        var last = await Page(next.NextCursor);
        var all = first.Items.Concat(next.Items).Concat(last.Items).ToList();
        Assert.Equal(keys.OrderDescending(StringComparer.Ordinal), all.Select(o => o.OrderId));
        Assert.Equal("used", all.Single(o => o.OrderId == keys[0]).Status);
        Assert.Null(last.NextCursor);
        Assert.Equal(5, (await new ArenaSkillService(Db).GetShopAsync(Buyer)).Skills.Single(s => s.SkillId == Scan).Owned);
        Assert.IsType<BadRequestObjectResult>(await ctrl.Orders("invalid", 2));
        Assert.IsType<BadRequestObjectResult>(await ctrl.Orders(null, 0));
        Assert.IsType<BadRequestObjectResult>(await ctrl.Orders(null, 51));
    }

    [Fact]
    public async Task A_confirmed_debit_returns_processing_while_an_old_receipt_remains_readable()
    {
        await ResetAsync();
        var first = Guid.NewGuid().ToString();
        var original = Receipt(await Purchase(first));
        var waiting = Guid.NewGuid().ToString();
        await SetValidator(AccountingMongoSetup.TransactionsCollectionName,
            new BsonDocument("Type", new BsonDocument("$ne", "skill_purchase:death_shield")));
        try
        {
            var pending = Receipt(await Purchase(waiting, Shield));
            Assert.Equal("processing", pending.GetProperty("status").GetString());
            Assert.Equal(220, pending.GetProperty("balanceAfter").GetInt32());
            Assert.Equal(pending.ToString(), Receipt(await Purchase(waiting, Shield)).ToString());
            Assert.Equal(original.ToString(), Receipt(await Purchase(first)).ToString());
            Assert.Equal("ORDER_SKILL_MISMATCH", (await Purchase(waiting, Scan)).Code);
            Assert.Equal("ORDER_PENDING", (await Purchase(Guid.NewGuid().ToString())).Code);
            Assert.Equal(220, await Balance());
            Assert.Equal(1, await Transactions.CountDocumentsAsync(t => t.UserId == Buyer));
            Assert.False(await Items.Find(i => i.SkillId == Shield && !i.Consumed).AnyAsync());
        }
        finally { await SetValidator(AccountingMongoSetup.TransactionsCollectionName, new BsonDocument()); }

        await Recover();
        Assert.Equal("available", Receipt(await Purchase(waiting, Shield)).GetProperty("status").GetString());
        Assert.Equal(220, await Balance());
        Assert.Equal(2, await Transactions.CountDocumentsAsync(t => t.UserId == Buyer));
    }

    [Fact]
    public async Task Cleanup_failure_cannot_loop_or_charge_a_different_purchase()
    {
        await ResetAsync();
        var key = Guid.NewGuid().ToString();
        var next = Guid.NewGuid().ToString();
        var service = new ArenaSkillService(Db);
        await SetValidator(AccountingMongoSetup.LedgerCollectionName,
            new BsonDocument("PendingPurchase", new BsonDocument("$exists", true)));
        try
        {
            var delivered = await service.PurchaseAsync(Buyer, Scan, orderId: key);
            Assert.Equal("available", delivered.Order!.Status);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var blocked = await service.PurchaseAsync(Buyer, Shield, timeout.Token, next);
            Assert.Equal("order_pending", blocked.Error);
            Assert.Equal(270, await Balance());
            Assert.Null(await service.GetOrderAsync(Buyer, next));
        }
        finally { await SetValidator(AccountingMongoSetup.LedgerCollectionName, new BsonDocument()); }

        Assert.True((await service.PurchaseAsync(Buyer, Shield, orderId: next)).Success);
        Assert.Equal(220, await Balance());
        Assert.Equal(2, await Transactions.CountDocumentsAsync(t => t.UserId == Buyer));
    }

    [Fact]
    public async Task Missing_reserved_item_id_never_creates_a_transaction_on_retries()
    {
        await ResetAsync(70);
        var key = Guid.NewGuid().ToString();
        var pending = new BsonDocument
        {
            { "OrderId", key }, { "SkillId", Scan }, { "Price", 30 }, { "BalanceAfter", 70 },
            { "PurchasedAtUtc", DateTime.UtcNow }, { "Reserved", true },
        };
        await Db.GetCollection<BsonDocument>(AccountingMongoSetup.LedgerCollectionName)
            .UpdateOneAsync(x => x["UserId"] == Buyer, Builders<BsonDocument>.Update.Set("PendingPurchase", pending));
        Assert.Equal("ORDER_PENDING", (await Purchase(key)).Code);
        Assert.Equal("ORDER_PENDING", (await Purchase(key)).Code);
        Assert.False(await Transactions.Find(_ => true).AnyAsync());
        Assert.False(await Items.Find(_ => true).AnyAsync());
        Assert.Equal(70, await Balance());
    }

    [Fact]
    public async Task A_bad_pending_item_id_cannot_stop_recovery_or_create_a_grant()
    {
        await ResetAsync(70);
        var pending = new PendingSkillPurchase
        {
            OrderId = Guid.NewGuid().ToString(), SkillId = Scan, Price = 30, BalanceAfter = 70,
            PurchasedAtUtc = DateTime.UtcNow, ItemId = "invalid",
        };
        await Ledgers.UpdateOneAsync(l => l.UserId == Buyer,
            Builders<UserPointsLedgerRecord>.Update.Set(l => l.PendingPurchase, pending));
        await Ledgers.InsertOneAsync(new UserPointsLedgerRecord
        {
            UserId = "other", Balance = 70, PendingPurchase = new PendingSkillPurchase
            {
                OrderId = Guid.NewGuid().ToString(), SkillId = Scan, Price = 30, BalanceAfter = 70,
                PurchasedAtUtc = DateTime.UtcNow,
            },
        });
        await Recover();
        Assert.Equal("other", (await Items.Find(_ => true).SingleAsync()).UserId);
        Assert.Equal("other", (await Transactions.Find(_ => true).SingleAsync()).UserId);
        Assert.Equal(70, await Balance());
        Assert.NotNull((await Ledgers.Find(l => l.UserId == Buyer).SingleAsync()).PendingPurchase);
    }

    [Fact]
    public async Task Recovery_does_not_block_other_accounts_or_double_refund_a_rejected_reservation()
    {
        await ResetAsync(40);
        var pending = new PendingSkillPurchase
        {
            SkillId = Scan, Price = 30, OrderId = Guid.NewGuid().ToString(), PurchasedAtUtc = DateTime.UtcNow,
            BalanceAfter = 20,
        };
        await Ledgers.UpdateOneAsync(l => l.UserId == Buyer, Builders<UserPointsLedgerRecord>.Update
            .Set(l => l.PendingPurchase, pending).Set(l => l.PurchaseVersion, pending.ItemId));
        await Ledgers.InsertOneAsync(new UserPointsLedgerRecord
        {
            UserId = "other", Balance = 50, PendingPurchase = new PendingSkillPurchase
            {
                OrderId = Guid.NewGuid().ToString(), SkillId = Scan, PurchasedAtUtc = DateTime.UtcNow,
                Price = 30, BalanceAfter = 50,
            },
        });
        await SetValidator(AccountingMongoSetup.SkillInventoryCollectionName,
            new BsonDocument("UserId", new BsonDocument("$ne", Buyer)));
        try { await Task.WhenAll(Recover(), Recover(), Recover()); }
        finally { await SetValidator(AccountingMongoSetup.SkillInventoryCollectionName, new BsonDocument()); }
        Assert.Equal(70, await Balance());
        Assert.Equal(50, await Balance("other"));
        Assert.Equal("other", (await Items.Find(_ => true).SingleAsync()).UserId);
        Assert.Equal("other", (await Transactions.Find(_ => true).SingleAsync()).UserId);
        Assert.False(await Ledgers.Find(x => x.PendingPurchase != null).AnyAsync());
    }
}
