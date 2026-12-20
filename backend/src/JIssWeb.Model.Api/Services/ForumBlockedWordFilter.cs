using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

/// <summary>
/// 屏蔽词判定。UseRegistry=true（默认）时只读 Mongo 中 isEnabled 的词，并以 TTL 快照缓存；
/// UseRegistry=false 或旧单参数构造保持静态 options.Words 行为。
/// </summary>
public sealed class ForumBlockedWordFilter : IForumBlockedWordFilter
{
    private sealed class WordSnapshot
    {
        public WordSnapshot(string[] words, DateTime expiresAtUtc)
        {
            Words = words;
            ExpiresAtUtc = expiresAtUtc;
        }

        public string[] Words { get; }
        public DateTime ExpiresAtUtc { get; }
    }

    private readonly IOptions<ForumBlockedWordsOptions> _options;
    private readonly IMongoCollection<ForumBlockedWordRecord>? _collection;
    private readonly ILogger<ForumBlockedWordFilter>? _logger;
    private readonly object _refreshGate = new();
    private volatile WordSnapshot? _snapshot;

    /// <summary>兼容既有直接单测的静态模式（无 Mongo 依赖）。</summary>
    public ForumBlockedWordFilter(IOptions<ForumBlockedWordsOptions> options)
    {
        _options = options;
    }

    public ForumBlockedWordFilter(
        IOptions<ForumBlockedWordsOptions> options,
        IMongoClient mongoClient,
        IOptions<MongoSettings> mongoOptions,
        ILogger<ForumBlockedWordFilter> logger)
    {
        _options = options;
        _logger = logger;
        var db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _collection = db.GetCollection<ForumBlockedWordRecord>(ForumMongoSetup.BlockedWordsCollectionName);
    }

    public bool IsBlocked(string? title, string? body) => Evaluate(title, body) != BlockedWordEvaluation.Pass;

    public BlockedWordEvaluation Evaluate(string? title, string? body)
    {
        var opt = _options.Value;
        if (!opt.Enabled)
            return BlockedWordEvaluation.Pass;

        var words = GetActiveWords(opt);
        if (words.Count == 0)
            return BlockedWordEvaluation.Pass;

        var trimmedTitle = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        var trimmedBody = string.IsNullOrWhiteSpace(body) ? null : body.Trim();

        foreach (var word in words)
        {
            if (string.IsNullOrWhiteSpace(word))
                continue;
            var w = word.Trim();
            if (ContainsIgnoreCase(trimmedTitle, w) || ContainsIgnoreCase(trimmedBody, w))
            {
                return string.Equals(opt.Handling, ForumBlockedWordsOptions.HandlingReject, StringComparison.OrdinalIgnoreCase)
                    ? BlockedWordEvaluation.Reject
                    : BlockedWordEvaluation.Local;
            }
        }

        return BlockedWordEvaluation.Pass;
    }

    public void InvalidateCache()
    {
        lock (_refreshGate)
        {
            _snapshot = null;
        }
    }

    private IReadOnlyList<string> GetActiveWords(ForumBlockedWordsOptions opt)
    {
        // 旧单参数构造/显式关闭注册表：静态模式。
        if (!opt.UseRegistry || _collection is null)
            return Normalize(opt.Words);

        var now = DateTime.UtcNow;
        var snapshot = _snapshot;
        if (snapshot is not null && snapshot.ExpiresAtUtc > now)
            return snapshot.Words;

        lock (_refreshGate)
        {
            now = DateTime.UtcNow;
            snapshot = _snapshot;
            if (snapshot is not null && snapshot.ExpiresAtUtc > now)
                return snapshot.Words;

            var ttlSeconds = Math.Max(1, opt.CacheTtlSeconds);
            try
            {
                var raw = _collection.Find(x => x.IsEnabled).Project(x => x.Word).ToList();
                var words = Normalize(raw);
                _snapshot = new WordSnapshot(words, now.AddSeconds(ttlSeconds));
                return words;
            }
            catch (Exception ex)
            {
                var stale = snapshot ?? _snapshot;
                _logger?.LogWarning(ex,
                    "Failed to load blocked words from MongoDB; {Fallback}",
                    stale is not null ? "using last successful snapshot" : "falling back to static configured words");
                if (stale is not null)
                {
                    // 保留上次成功词表，短时间后重试，避免数据库故障期间写入口全部受影响或每次请求打库。
                    // 用失败后的当前时间计算退避，慢超时后旧快照不会立刻过期而让每个请求重复等待数据库。
                    _snapshot = new WordSnapshot(stale.Words, DateTime.UtcNow.AddSeconds(Math.Min(ttlSeconds, 1)));
                    return stale.Words;
                }
                return Normalize(opt.Words);
            }
        }
    }

    private static string[] Normalize(IEnumerable<string>? words)
    {
        if (words is null) return Array.Empty<string>();
        return words
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Select(w => w.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool ContainsIgnoreCase(string? text, string word)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        return text.Contains(word, StringComparison.OrdinalIgnoreCase);
    }
}
