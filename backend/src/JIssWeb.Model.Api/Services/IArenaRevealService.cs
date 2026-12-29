namespace JIssWeb.Model.Api.Services;

/// <summary>weekKey 原子领取结果：本实例领取成功 / 已被（本或他实例）领取。</summary>
public enum ClaimOutcome
{
    Owned,
    NotOwned,
}

/// <summary>单周揭露执行结果：已处理 / 跳过（已存在或执行失败）。</summary>
public enum RevealOutcome
{
    Processed,
    Skipped,
}

public interface IArenaRevealService
{
    /// <summary>仅返回可重新领取且仍有未完成工作的周。</summary>
    Task<IReadOnlyList<string>> PendingWeeksAsync(CancellationToken ct = default);

    /// <summary>
    /// 原子领取某 weekKey 的揭露批次（weekKey 唯一，已有任务只有在领取到期且尚有工作时才可接管）。
    /// 这是多实例并发与断点续跑的幂等护盾（D2 / D13）。
    /// </summary>
    Task<ClaimOutcome> TryClaimWeekAsync(string weekKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// 执行单周揭露编排：领取 → 批次状态机推进（settling → settled → revealing → completed）。
    /// 提交前只写私有结果，提交后补齐投递。
    /// </summary>
    Task<RevealOutcome> RevealWeekAsync(string weekKey, CancellationToken cancellationToken = default);
}
