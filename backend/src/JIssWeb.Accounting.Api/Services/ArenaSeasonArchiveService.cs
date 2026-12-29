using JIssWeb.Accounting.Api.Models;
using MongoDB.Driver;

namespace JIssWeb.Accounting.Api.Services;

/// <summary>启动时补齐往季，之后每天 UTC 零点核对迟到的入账。不读写可消费余额。</summary>
public sealed class ArenaSeasonArchiveService(
    IMongoDatabase db, TimeProvider clock, ILogger<ArenaSeasonArchiveService> logger) : BackgroundService
{
    private readonly ArenaSeasonScores _scores = new(db);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan delay;
            try
            {
                var started = clock.GetUtcNow().UtcDateTime;
                await RunOnceAsync(stoppingToken);
                delay = started.Date.AddDays(1) - clock.GetUtcNow().UtcDateTime;
                if (delay <= TimeSpan.Zero) continue;
            }
            catch (MongoException ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Season archive deferred ({ErrorType}).", ex.GetType().Name);
                delay = TimeSpan.FromMinutes(5);
            }
            await Task.Delay(delay, clock, stoppingToken);
        }
    }

    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var (quarter, entries) in await _scores.ClosedQuartersAsync(now, ct))
            await _scores.ArchiveAsync(quarter, entries, now, ct);
    }
}
