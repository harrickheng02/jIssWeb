namespace JIssWeb.Model.Api.Options;

public sealed class ForumBlockedWordsOptions
{
    public const string SectionName = "Forum:BlockedWords";

    public const string HandlingReject = "reject";
    public const string HandlingLocal = "local";

    public bool Enabled { get; set; }
    /// <summary>默认使用 Mongo 运营注册表；false 时仅使用静态 Words（回滚/直接单测兼容）。</summary>
    public bool UseRegistry { get; set; } = true;
    /// <summary>启用的 Mongo 词表在进程内快照缓存秒数，最小按 1 秒。</summary>
    public int CacheTtlSeconds { get; set; } = 30;
    public List<string> Words { get; set; } = new();
    /// <summary>When a blocked word matches: <c>reject</c> (400) or <c>local</c> (client-only storage, no persist).</summary>
    public string Handling { get; set; } = HandlingLocal;
}
