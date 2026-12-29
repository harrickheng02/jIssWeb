using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Mongo;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Accounting.Api.Services;

/// <summary>对已经扣款的订单补发。此处没有任何新的扣款路径。</summary>
internal sealed class SkillOrderFulfillment(IMongoDatabase db)
{
    private readonly IMongoCollection<UserPointsLedgerRecord> _ledger =
        db.GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
    private readonly IMongoCollection<UserPointsTransactionRecord> _transactions =
        db.GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName);
    private readonly IMongoCollection<UserSkillInventoryRecord> _inventory =
        db.GetCollection<UserSkillInventoryRecord>(AccountingMongoSetup.SkillInventoryCollectionName);

    public async Task<SkillOrder?> CompleteAsync(string user, PendingSkillPurchase purchase, CancellationToken ct)
    {
        if (!ObjectId.TryParse(purchase.ItemId, out var id) || !ArenaSkillService.IsOrderId(purchase.OrderId) ||
            string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(purchase.SkillId) || purchase.Price <= 0)
            return null;
        var itemId = new BsonObjectId(id);
        if (!purchase.Reserved)
        {
            // 先预留不可领取的库存。多个服务同时补发同一笔时只会命中同一份。
            try
            {
                await _inventory.UpdateOneAsync(i => i.Id == itemId, Builders<UserSkillInventoryRecord>.Update
                    .SetOnInsert(i => i.UserId, user)
                    .SetOnInsert(i => i.SkillId, purchase.SkillId)
                    .SetOnInsert(i => i.GrantedAtUtc, purchase.PurchasedAtUtc)
                    .SetOnInsert(i => i.Consumed, true)
                    .SetOnInsert(i => i.GrantPending, true), new UpdateOptions { IsUpsert = true }, ct);
            }
            catch (MongoWriteException ex) when (ex.WriteError is not null)
            {
                // 只有明确未预留成功且尚无其他实例确认时才可退款。未知写入结果保留原单。
                var refunded = await _ledger.UpdateOneAsync(l => l.UserId == user &&
                        l.PendingPurchase!.ItemId == purchase.ItemId && !l.PendingPurchase.Reserved,
                    Builders<UserPointsLedgerRecord>.Update.Inc(l => l.Balance, purchase.Price)
                        .Unset(l => l.PendingPurchase).CurrentDate(l => l.UpdatedAtUtc), cancellationToken: ct);
                if (refunded.MatchedCount != 0)
                    await _inventory.DeleteOneAsync(i => i.Id == itemId && i.UserId == user && i.GrantPending, ct);
                throw;
            }

            var reserved = await _ledger.UpdateOneAsync(
                l => l.UserId == user && l.PendingPurchase!.ItemId == purchase.ItemId,
                Builders<UserPointsLedgerRecord>.Update.Set(l => l.PendingPurchase!.Reserved, true), cancellationToken: ct);
            if (reserved.MatchedCount == 0)
            {
                // 其他实例已经完成或撤销了本笔。只能清理未发放的预留，绝不复活已消耗的库存。
                await _inventory.DeleteOneAsync(i => i.Id == itemId && i.UserId == user && i.GrantPending, ct);
                return await FindDeliveredAsync(user, purchase.OrderId, ct);
            }
        }

        // 确认预留后只向前补齐。即使当前余额又有变动，流水仍使用原始成交快照。
        await _transactions.UpdateOneAsync(t => t.Id == purchase.ItemId, Builders<UserPointsTransactionRecord>.Update
            .SetOnInsert(t => t.TxId, Guid.NewGuid().ToString("N"))
            .SetOnInsert(t => t.UserId, user)
            .SetOnInsert(t => t.Type, $"skill_purchase:{purchase.SkillId}")
            .SetOnInsert(t => t.Delta, -purchase.Price)
            .SetOnInsert(t => t.BalanceAfter, purchase.BalanceAfter)
            .SetOnInsert(t => t.OccurredAtUtc, purchase.PurchasedAtUtc),
            new UpdateOptions { IsUpsert = true }, ct);

        var granted = await _inventory.FindOneAndUpdateAsync(i => i.Id == itemId &&
                i.UserId == user && i.SkillId == purchase.SkillId && i.GrantPending,
            Builders<UserSkillInventoryRecord>.Update.Unset(i => i.GrantPending)
                .Set(i => i.OrderId, purchase.OrderId)
                .Set(i => i.PurchasePrice, purchase.Price)
                .Set(i => i.BalanceAfterPurchase, purchase.BalanceAfter)
                .Set(i => i.Consumed, false),
            new FindOneAndUpdateOptions<UserSkillInventoryRecord> { ReturnDocument = ReturnDocument.After }, ct);
        var order = granted is null
            ? await FindDeliveredAsync(user, purchase.OrderId, ct)
            : SkillOrder.From(granted);
        if (order is null) return null;

        await _ledger.UpdateOneAsync(l => l.UserId == user && l.PendingPurchase!.ItemId == purchase.ItemId,
            Builders<UserPointsLedgerRecord>.Update.Unset(l => l.PendingPurchase), cancellationToken: ct);
        return order;
    }

    public async Task<SkillOrder?> FindDeliveredAsync(string user, string orderId, CancellationToken ct)
    {
        var item = await _inventory.Find(i => i.UserId == user && i.OrderId == orderId).FirstOrDefaultAsync(ct);
        return item is null ? null : SkillOrder.From(item);
    }
}
