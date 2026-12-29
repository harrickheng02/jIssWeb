using JIssWeb.Accounting.Api.Mongo;
using JIssWeb.Accounting.Api.Models;
using JIssWeb.Common;
using MongoDB.Driver;

namespace JIssWeb.Accounting.Api.Services;

public record SkillPurchaseResult(bool Success, string? Error = null, SkillOrder? Order = null);

public record SkillOrder(
    string OrderId, string SkillId, string Name, int Price, int BalanceAfter, DateTime PurchasedAtUtc, string Status)
{
    internal static SkillOrder Pending(PendingSkillPurchase p) => new(
        p.OrderId, p.SkillId, ArenaSkillService.SkillName(p.SkillId),
        p.Price, p.BalanceAfter, p.PurchasedAtUtc, "processing");

    internal static SkillOrder From(UserSkillInventoryRecord item) => new(
        item.OrderId!, item.SkillId, ArenaSkillService.SkillName(item.SkillId),
        item.PurchasePrice!.Value, item.BalanceAfterPurchase!.Value, item.GrantedAtUtc, item.Consumed ? "used" : "available");
}

/// <summary>
/// 侦探技能购买：扣费 + 库存登记。余额不足或 skillId 非法时拒绝，不写库存、不扣费。
/// 余额扣减用条件更新（balance >= price）保证原子，避免并发超扣。
/// </summary>
public sealed class ArenaSkillService
{
    private readonly IMongoCollection<UserPointsLedgerRecord> _ledger;
    private readonly SkillOrderFulfillment _fulfillment;
    private readonly IMongoCollection<UserSkillInventoryRecord> _inventory;

    public ArenaSkillService(IMongoDatabase db)
    {
        _ledger = db.GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
        _fulfillment = new SkillOrderFulfillment(db);
        _inventory = db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);
    }

    public IReadOnlyCollection<SkillCatalogItem> Catalog()
        => DetectiveSkillCatalog.Prices
            .Select(kv => new SkillCatalogItem(kv.Key, SkillName(kv.Key), kv.Value))
            .ToList();

    public async Task<SkillShopSnapshot> GetShopAsync(string userId, CancellationToken ct = default)
    {
        var account = _ledger.Find(x => x.UserId == userId)
            .Project(x => new { x.Balance, x.PendingPurchase }).FirstOrDefaultAsync(ct);
        var inventory = _inventory.Aggregate()
            .Match(x => x.UserId == userId && !x.Consumed)
            .Group(x => x.SkillId, g => new { SkillId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        await Task.WhenAll(account, inventory);
        var wallet = await account;
        var pending = wallet?.PendingPurchase;
        var waiting = pending is not null && await _fulfillment.FindDeliveredAsync(userId, pending.OrderId, ct) is null
            ? SkillOrder.Pending(pending) : null;
        var owned = (await inventory).ToDictionary(x => x.SkillId, x => x.Count);
        var skills = Catalog().Select(s => new OwnedSkill(
            s.SkillId, s.Name, s.Price, owned.GetValueOrDefault(s.SkillId))).ToList();
        return new SkillShopSnapshot(wallet?.Balance ?? 0, skills, waiting);
    }

    public async Task<SkillOrder?> GetOrderAsync(string userId, string key, CancellationToken ct = default)
    {
        if (!IsOrderId(key)) return null;
        key = key.ToLowerInvariant();
        var pending = await _ledger.Find(l => l.UserId == userId && l.PendingPurchase!.OrderId == key)
            .Project(l => l.PendingPurchase).FirstOrDefaultAsync(ct);
        return await _fulfillment.FindDeliveredAsync(userId, key, ct)
            ?? (pending is null ? null : SkillOrder.Pending(pending));
    }

    public async Task<SkillOrderPage?> GetOrdersAsync(string userId, string? before, int size, CancellationToken ct = default)
    {
        if (size is < 1 or > 50) return null;
        var f = Builders<UserSkillInventoryRecord>.Filter;
        var filter = f.Eq(i => i.UserId, userId) & f.Type(i => i.OrderId, MongoDB.Bson.BsonType.String);
        if (before is not null)
        {
            if (!IsOrderId(before)) return null;
            var cursor = await _fulfillment.FindDeliveredAsync(userId, before.ToLowerInvariant(), ct);
            if (cursor is null) return null;
            // 用本人订单定位本页起点，日期相同时按唯一订单号排序。新订单不挤走旧页的记录。
            filter &= f.Lt(i => i.GrantedAtUtc, cursor.PurchasedAtUtc)
                | (f.Eq(i => i.GrantedAtUtc, cursor.PurchasedAtUtc) & f.Lt(i => i.OrderId, cursor.OrderId));
        }

        var items = await _inventory.Find(filter).SortByDescending(i => i.GrantedAtUtc)
            .ThenByDescending(i => i.OrderId).Limit(size + 1).ToListAsync(ct);
        var orders = items.Take(size).Select(SkillOrder.From).ToList();
        return new SkillOrderPage(orders, items.Count > size ? orders[^1].OrderId : null);
    }

    public async Task<SkillPurchaseResult> PurchaseAsync(
        string userId, string skillId, CancellationToken ct = default, string? orderId = null)
    {
        if (string.IsNullOrWhiteSpace(skillId) || !DetectiveSkillCatalog.IsValidSkill(skillId))
            return new(false, "invalid_skill");
        if (orderId is not null && !IsOrderId(orderId)) return new(false, "invalid_order_id");

        var key = orderId?.ToLowerInvariant() ?? Guid.NewGuid().ToString();
        var price = DetectiveSkillCatalog.PriceOf(skillId);
        while (true)
        {
            // 先读账户版本，再查已发订单。即使期间另一实例完成同号订单，下面的条件扣款也会失败。
            var account = await _ledger.Find(l => l.UserId == userId).FirstOrDefaultAsync(ct);
            if (orderId is not null && await _fulfillment.FindDeliveredAsync(userId, key, ct) is { } existing)
                return existing.SkillId == skillId ? new(true, Order: existing) : new(false, "order_skill_mismatch");

            if (account?.PendingPurchase is { } pending)
            {
                if (pending.OrderId == key && pending.SkillId != skillId) return new(false, "order_skill_mismatch");
                var completed = await FinishOrderAsync(userId, pending, key, ct);
                if (completed is null) return new(false, "order_pending");
                if (pending.OrderId == key) return new(true, Order: completed);
                continue;
            }

            if (account is null || account.Balance < price) return new(false, "insufficient_balance");
            var purchase = new PendingSkillPurchase
            {
                OrderId = key, SkillId = skillId, Price = price, BalanceAfter = account.Balance - price,
                PurchasedAtUtc = DateTime.UtcNow,
            };
            var debit = await _ledger.UpdateOneAsync(l => l.Id == account.Id && l.PurchaseVersion == account.PurchaseVersion
                    && l.PendingPurchase == null && l.Balance == account.Balance,
                Builders<UserPointsLedgerRecord>.Update.Inc(l => l.Balance, -price)
                    .Set(l => l.PurchaseVersion, purchase.ItemId)
                    .Set(l => l.PendingPurchase, purchase)
                    .Set(l => l.UpdatedAtUtc, purchase.PurchasedAtUtc), cancellationToken: ct);
            if (debit.MatchedCount == 0) continue;

            // 余额和待发凭证已原子落库。不随客户端断开而放弃本笔发货。
            var order = await FinishOrderAsync(userId, purchase, key, CancellationToken.None);
            return order is null ? new(false, "order_pending") : new(true, Order: order);
        }
    }

    private async Task<SkillOrder?> FinishOrderAsync(
        string userId, PendingSkillPurchase pending, string requestedKey, CancellationToken ct)
    {
        try
        {
            return await _fulfillment.CompleteAsync(userId, pending, ct);
        }
        catch (MongoException) when (!ct.IsCancellationRequested)
        {
            // 前一笔可能已发货但仍无法清除待发标记。不得用其回执继续循环或扣减下一笔。
            if (pending.OrderId != requestedKey) return null;
            // 写入回执丢失或下一步暂不可写时，只报告重新读到的状态。明确回退的订单没有凭证。
            var known = await GetOrderAsync(userId, pending.OrderId, ct);
            if (known?.SkillId != pending.SkillId) throw;
            return known;
        }
    }

    internal static bool IsOrderId(string key)
        => Guid.TryParseExact(key, "D", out var value) && key.Length == 36 && value != Guid.Empty;

    internal static string SkillName(string skillId) => skillId switch
    {
        DetectiveSkillCatalog.BehaviorScan => "行为扫描",
        DetectiveSkillCatalog.DeathShield => "免死护盾",
        DetectiveSkillCatalog.PublicInquiry => "公开质询",
        _ => skillId,
    };
}

public record SkillCatalogItem(string SkillId, string Name, int Price);
public record OwnedSkill(string SkillId, string Name, int Price, int Owned);
public record SkillShopSnapshot(int Balance, IReadOnlyList<OwnedSkill> Skills, SkillOrder? PendingOrder = null);
public record SkillOrderPage(IReadOnlyList<SkillOrder> Items, string? NextCursor);
