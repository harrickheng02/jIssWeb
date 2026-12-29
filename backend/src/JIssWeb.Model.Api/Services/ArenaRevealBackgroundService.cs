using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JIssWeb.Model.Api.Services;

/// <summary>
/// 图灵场每周揭露调度（Model.Api 第 4 个 HostedService，D2）。
/// - 周五 RevealHourLocal（本地 Asia/Shanghai，缺 tzdata 降级 +8）触发，揭露上一自然周；
/// - ArenaReveal:Enabled=false 时整体不调度（便于灰度与测试）；
/// - ArenaReveal:CatchUpEnabled=true 时启动补跑最近 MaxCatchUpWeeks 个错过的 weekKey；
/// - 每周经 ArenaRevealSchedule 计算触发点与揭露周键，调用 IArenaRevealService（weekKey 原子领取保证多实例不重复，D13）。
/// </summary>
public sealed class ArenaRevealBackgroundService : BackgroundService
{
    private const int MaxCatchUpWeeks = 12;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<ArenaRevealOptions> _options;
    private readonly ILogger<ArenaRevealBackgroundService> _logger;

    public ArenaRevealBackgroundService(
        IServiceScopeFactory scopeFactory,
        IOptions<ArenaRevealOptions> options,
        ILogger<ArenaRevealBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opts = _options.Value;
        if (!opts.Enabled)
        {
            _logger.LogInformation(
                "ArenaRevealBackgroundService 未启用（ArenaReveal:Enabled=false），跳过调度。");
            return;
        }

        await Task.WhenAll(RecoverAsync(stoppingToken), ScheduleAsync(stoppingToken)).ConfigureAwait(false);
    }

    // 恢复已开始的批次不创建新的漏跑周，独立于启动时补跑。总开关停用时不会启动。
    private async Task RecoverAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IArenaRevealService>();
                foreach (var week in await service.PendingWeeksAsync(stoppingToken))
                    await RunRevealAsync(week, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Arena reveal recovery deferred ({ErrorType}).", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ScheduleAsync(CancellationToken stoppingToken)
    {
        var opts = _options.Value;
        var started = DateTimeOffset.UtcNow;
        var nextRun = ArenaRevealSchedule.ComputeNextRunUtc(started, opts.RevealHourLocal, opts.TimeZoneId);
        if (opts.CatchUpEnabled)
        {
            try
            {
                await CatchUpAsync(started, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError("Arena reveal catch-up failed ({ErrorType}).", ex.GetType().Name);
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var delay = nextRun - DateTimeOffset.UtcNow;
                if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;

                await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
                if (stoppingToken.IsCancellationRequested) break;

                var weekKey = ArenaRevealSchedule.ComputeRevealWeekKey(nextRun, opts.TimeZoneId);
                nextRun = ArenaRevealSchedule.ComputeNextRunUtc(nextRun, opts.RevealHourLocal, opts.TimeZoneId);
                await RunRevealAsync(weekKey, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError("Arena reveal scheduled pass failed ({ErrorType}).", ex.GetType().Name);
            }
        }
    }

    private async Task CatchUpAsync(DateTimeOffset started, CancellationToken cancellationToken)
    {
        var opts = _options.Value;
        foreach (var weekKey in ArenaRevealSchedule.DueWeeks(started, opts.RevealHourLocal, opts.TimeZoneId, MaxCatchUpWeeks))
        {
            if (cancellationToken.IsCancellationRequested) break;
            await RunRevealAsync(weekKey, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task RunRevealAsync(string weekKey, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IArenaRevealService>();
        var outcome = await service.RevealWeekAsync(weekKey, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Arena reveal week {WeekKey} outcome={Outcome}.", weekKey, outcome);

        // V0.3 账号轮换器：仅在批次已完成（completed 门禁已放开）后补齐参赛池。
        // 补齐钩子内部自吞异常，SHALL NOT 影响结算结果与 reveal_jobs 状态。
        if (outcome != RevealOutcome.Processed) return;

        var rotation = scope.ServiceProvider.GetService<IAgentRotationService>();
        if (rotation is null) return;
        await rotation.EnsureAfterRevealAsync(weekKey, cancellationToken).ConfigureAwait(false);
    }
}
