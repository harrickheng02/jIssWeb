using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Mongo;
using MongoDB.Driver;

namespace JIssWeb.Accounting.Api.Services;

/// <summary>只处理已扣分的待发订单。启动时先补发一次，此后定期处理晚到或中断的写入。</summary>
public sealed class SkillOrderRecoveryService(IMongoDatabase db, ILogger<SkillOrderRecoveryService> logger) : BackgroundService
{
    private readonly IMongoCollection<UserPointsLedgerRecord> _ledger =
        db.GetCollection<UserPointsLedgerRecord>(AccountingMongoSetup.LedgerCollectionName);
    private readonly SkillOrderFulfillment _fulfillment = new(db);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (MongoException ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Skill order scan deferred ({ErrorType}).", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        var pending = Builders<UserPointsLedgerRecord>.Filter.Exists(l => l.PendingPurchase!.ItemId);
        await _ledger.Find(pending).Project(l => new { l.UserId, l.PendingPurchase }).ForEachAsync(async row =>
        {
            try
            {
                var order = await _fulfillment.CompleteAsync(row.UserId, row.PendingPurchase!, ct);
                if (order is null)
                    logger.LogWarning("Pending skill purchase could not be confirmed. Check the pending records.");
            }
            catch (MongoException ex) when (!ct.IsCancellationRequested)
            {
                // 某个用户的写入失败不能阻塞其他订单。异常原文可能带有内部索引键。
                logger.LogWarning("Skill order fulfillment deferred ({ErrorType}).", ex.GetType().Name);
            }
        }, ct);
    }
}
