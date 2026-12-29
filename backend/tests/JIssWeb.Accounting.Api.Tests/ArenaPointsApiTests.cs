using JIssWeb.Accounting.Api.Controllers;
using JIssWeb.Accounting.Api.Mongo;
using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Services;
using JIssWeb.Common;
using JIssWeb.Common.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;
using System.Security.Claims;
using Xunit;

namespace JIssWeb.Accounting.Api.Tests;

[Collection("Accounting")]
public class ArenaPointsApiTests(AccountingIntegrationFixture fx)
{
    private static ClaimsPrincipal Principal(string sub, string? role = null)
    {
        var id = new ClaimsIdentity();
        id.AddClaim(new Claim("sub", sub));
        id.AddClaim(new Claim("userId", sub));
        if (role is not null) id.AddClaim(new Claim(ForumRoleClaim.Name, role));
        return new ClaimsPrincipal(id);
    }

    private static T WithUser<T>(T controller, ClaimsPrincipal user) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
        return controller;
    }

    private async Task SeedLedgerAsync(string userId, int balance)
    {
        var ledger = fx.GetDatabase().GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
        await ledger.InsertOneAsync(new UserPointsLedgerRecord { UserId = userId, Balance = balance });
    }

    private async Task<int> BalanceOfAsync(string userId)
    {
        var ledger = fx.GetDatabase().GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
        var doc = await ledger.Find(Builders<UserPointsLedgerRecord>.Filter.Eq(x => x.UserId, userId)).FirstOrDefaultAsync();
        return doc?.Balance ?? 0;
    }

    [Fact]
    public async Task Balance_returns_own_balance()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("self", 120);
        var ctrl = WithUser(new PointsController(fx.GetDatabase()), Principal("self"));

        var r = await ctrl.GetBalance(null);
        var ok = Assert.IsType<OkObjectResult>(r);
        var body = Assert.IsType<ApiResult<PointsBalanceResponse>>(ok.Value);
        Assert.True(body.Success);
        Assert.Equal(120, body.Data!.Balance);
    }

    [Fact]
    public async Task Balance_querying_other_as_member_is_forbidden()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("other", 50);
        var ctrl = WithUser(new PointsController(fx.GetDatabase()), Principal("self"));

        var r = await ctrl.GetBalance("other");
        Assert.IsType<ForbidResult>(r);
    }

    [Fact]
    public async Task Balance_querying_other_as_moderator_succeeds()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("other", 50);
        var ctrl = WithUser(new PointsController(fx.GetDatabase()), Principal("self", ForumRoleClaim.Moderator));

        var r = await ctrl.GetBalance("other");
        var ok = Assert.IsType<OkObjectResult>(r);
        var body = Assert.IsType<ApiResult<PointsBalanceResponse>>(ok.Value);
        Assert.Equal(50, body.Data!.Balance);
    }

    [Fact]
    public async Task History_response_has_no_privacy_leak_fields()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("self", 100);
        var tx = fx.GetDatabase().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        await tx.InsertOneAsync(new UserPointsTransactionRecord
        {
            TxId = "t1", UserId = "self", Type = "accusation_hit", Delta = 50, BalanceAfter = 100, OccurredAtUtc = DateTime.UtcNow,
        });
        var ctrl = WithUser(new PointsController(fx.GetDatabase()), Principal("self"));

        var r = await ctrl.GetHistory(null);
        var ok = Assert.IsType<OkObjectResult>(r);
        var body = Assert.IsType<ApiResult<List<PointsHistoryItem>>>(ok.Value);
        Assert.Single(body.Data!);
        var item = body.Data![0];
        // 序列化后不应出现 eventId / targetUserId。
        var json = System.Text.Json.JsonSerializer.Serialize(item);
        Assert.DoesNotContain("eventId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("targetUserId", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task My_shop_counts_only_my_unspent_catalog_items_and_keeps_public_catalog_anonymous()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("self", 120);
        var db = fx.GetDatabase();
        var svc = new ArenaSkillService(db);
        var ctrl = WithUser(new SkillsController(svc), Principal("self", ForumRoleClaim.Admin));
        var inventory = db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
        await inventory.InsertManyAsync(new[]
        {
            new UserSkillInventoryRecord { UserId = "other", SkillId = "public_inquiry" },
            new UserSkillInventoryRecord { UserId = "self", SkillId = "behavior_scan", Consumed = true },
            new UserSkillInventoryRecord { UserId = "self", SkillId = "retired_skill" },
            new UserSkillInventoryRecord { UserId = "self", SkillId = "death_shield" },
        });
        await svc.PurchaseAsync("self", "behavior_scan");
        await svc.PurchaseAsync("self", "behavior_scan");
        var response = Assert.IsType<OkObjectResult>(await ctrl.Me());
        var shop = Assert.IsType<ApiResult<SkillShopSnapshot>>(response.Value).Data!;
        Assert.Equal(60, shop.Balance);
        Assert.Equal(3, shop.Skills.Count);
        Assert.Equal(2, shop.Skills.Single(x => x.SkillId == "behavior_scan").Owned);
        Assert.Equal(1, shop.Skills.Single(x => x.SkillId == "death_shield").Owned);
        Assert.Equal(0, shop.Skills.Single(x => x.SkillId == "public_inquiry").Owned);
        Assert.All(shop.Skills, x => Assert.Equal(DetectiveSkillCatalog.PriceOf(x.SkillId), x.Price));
        var json = System.Text.Json.JsonSerializer.Serialize(shop);
        Assert.DoesNotContain("UserId", json);
        Assert.DoesNotContain("GrantedAt", json);
        var catalog = Assert.IsType<OkObjectResult>(ctrl.Catalog());
        Assert.DoesNotContain("Owned", System.Text.Json.JsonSerializer.Serialize(catalog.Value));
        var empty = await svc.GetShopAsync("new-user");
        Assert.Equal(0, empty.Balance);
        Assert.All(empty.Skills, x => Assert.Equal(0, x.Owned));
    }

    [Fact]
    public async Task Rejected_inventory_write_restores_debit_and_removes_only_its_own_receipt()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("self", 100);
        var db = fx.GetDatabase();
        var svc = new ArenaSkillService(db);
        var inventory = db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
        await inventory.Indexes.CreateOneAsync(new CreateIndexModel<UserSkillInventoryRecord>(
            Builders<UserSkillInventoryRecord>.IndexKeys.Ascending(i => i.UserId),
            new CreateIndexOptions { Unique = true, Name = "test_one_copy" }));
        try
        {
            Assert.True((await svc.PurchaseAsync("self", "behavior_scan")).Success);
            await Assert.ThrowsAsync<MongoWriteException>(() => svc.PurchaseAsync("self", "death_shield"));
            Assert.Equal(70, await BalanceOfAsync("self"));
            var tx = db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
            Assert.Equal("skill_purchase:behavior_scan", (await tx.Find(t => t.UserId == "self").SingleAsync()).Type);
        }
        finally
        {
            await inventory.Indexes.DropOneAsync("test_one_copy");
        }
    }

    [Fact]
    public async Task History_paginates_deterministically_when_many_rows_share_the_same_millisecond()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var now = DateTime.UtcNow;
        var tx = db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
        await tx.InsertManyAsync(Enumerable.Range(1, 4).Select(i => new UserPointsTransactionRecord
        {
            UserId = "self", Delta = i, OccurredAtUtc = now, TxId = i.ToString(),
        }));
        var ctrl = WithUser(new PointsController(db), Principal("self"));
        foreach (var page in new[] { 1, 2 })
        {
            var ok = Assert.IsType<OkObjectResult>(await ctrl.GetHistory(null, page, 2));
            var items = Assert.IsType<ApiResult<List<PointsHistoryItem>>>(ok.Value).Data!;
            Assert.Equal(page == 1 ? new[] { 4, 3 } : new[] { 2, 1 }, items.Select(i => i.Delta));
        }
        Assert.IsType<BadRequestObjectResult>(await ctrl.GetHistory(null, int.MaxValue, 100));
    }

    [Fact]
    public async Task Parallel_purchases_record_their_own_balance_and_never_overdraw()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("self", 300);
        var db = fx.GetDatabase();
        var svc = new ArenaSkillService(db);
        var purchases = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => svc.PurchaseAsync("self", DetectiveSkillCatalog.BehaviorScan)));
        Assert.Equal(10, purchases.Count(p => p.Success));
        Assert.Equal(0, await BalanceOfAsync("self"));
        var tx = await db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName)
            .Find(t => t.UserId == "self").ToListAsync();
        Assert.Equal(Enumerable.Range(0, 10).Select(i => i * 30), tx.Select(t => t.BalanceAfter).Order());
        var inventory = db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
        Assert.Equal(10, await inventory.CountDocumentsAsync(i => i.UserId == "self" && !i.Consumed));
    }

    [Fact]
    public async Task Failed_purchases_return_stable_codes_without_charging()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("self", 20);
        var ctrl = WithUser(new SkillsController(new ArenaSkillService(fx.GetDatabase())), Principal("self"));
        var poor = Assert.IsType<OkObjectResult>(await ctrl.Purchase(new SkillPurchaseRequest("behavior_scan")));
        var invalid = Assert.IsType<OkObjectResult>(await ctrl.Purchase(new SkillPurchaseRequest("unknown")));
        Assert.Equal("INSUFFICIENT_BALANCE", Assert.IsType<ApiResult<object>>(poor.Value).Code);
        Assert.Equal("INVALID_SKILL", Assert.IsType<ApiResult<object>>(invalid.Value).Code);
        Assert.Equal(20, await BalanceOfAsync("self"));
    }

    [Fact]
    public async Task Purchase_valid_skill_deducts_and_grants()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("self", 100);
        var svc = new ArenaSkillService(fx.GetDatabase());
        var ctrl = WithUser(new SkillsController(svc), Principal("self"));

        var r = await ctrl.Purchase(new SkillPurchaseRequest(DetectiveSkillCatalog.BehaviorScan));
        var ok = Assert.IsType<OkObjectResult>(r);
        var body = Assert.IsType<ApiResult<object>>(ok.Value);
        Assert.True(body.Success);

        Assert.Equal(70, await BalanceOfAsync("self")); // 100 - 30
        var inv = fx.GetDatabase().GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
        var rows = await inv.Find(Builders<UserSkillInventoryRecord>.Filter.Eq(x => x.UserId, "self")).ToListAsync();
        Assert.Single(rows);
    }

    [Fact]
    public async Task Purchase_insufficient_balance_is_rejected()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("self", 10);
        var svc = new ArenaSkillService(fx.GetDatabase());
        var ctrl = WithUser(new SkillsController(svc), Principal("self"));

        var r = await ctrl.Purchase(new SkillPurchaseRequest(DetectiveSkillCatalog.PublicInquiry)); // 80 > 10
        var ok = Assert.IsType<OkObjectResult>(r);
        var body = Assert.IsType<ApiResult<object>>(ok.Value);
        Assert.False(body.Success);
        Assert.Equal(10, await BalanceOfAsync("self")); // 未扣费
    }

    [Fact]
    public async Task Purchase_invalid_skill_is_rejected()
    {
        await fx.ClearAsync();
        await SeedLedgerAsync("self", 100);
        var svc = new ArenaSkillService(fx.GetDatabase());
        var ctrl = WithUser(new SkillsController(svc), Principal("self"));

        var r = await ctrl.Purchase(new SkillPurchaseRequest("bogus"));
        var ok = Assert.IsType<OkObjectResult>(r);
        var body = Assert.IsType<ApiResult<object>>(ok.Value);
        Assert.False(body.Success);
    }
}
