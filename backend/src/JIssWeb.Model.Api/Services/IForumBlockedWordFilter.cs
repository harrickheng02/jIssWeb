namespace JIssWeb.Model.Api.Services;

public enum BlockedWordEvaluation
{
    Pass,
    Reject,
    Local,
}

public interface IForumBlockedWordFilter
{
    bool IsBlocked(string? title, string? body);

    BlockedWordEvaluation Evaluate(string? title, string? body);

    /// <summary>管理端写入后立即使当前实例的注册表快照失效，下一次 Evaluate 重新读取 Mongo。</summary>
    void InvalidateCache();
}
