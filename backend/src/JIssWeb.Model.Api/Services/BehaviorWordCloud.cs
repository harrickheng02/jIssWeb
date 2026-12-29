using JiebaNet.Segmenter;
using JIssWeb.Model.Api.Models;
using MongoDB.Bson;

namespace JIssWeb.Model.Api.Services;

/// <summary>按文档累计公开词频，词典只在进程首次遇到中文时加载，不保存发言原文。</summary>
internal sealed class BehaviorWordCloud(string target)
{
    private static readonly Lazy<JiebaSegmenter> Segmenter = new(() => new JiebaSegmenter());
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the", "an", "and", "or", "of", "to", "in", "on", "for", "is", "are", "was", "were",
        "this", "that", "it", "as", "at", "by", "be", "with", "from", "we", "you", "he", "she",
        "我们", "他们", "你们", "这个", "那个", "一个", "就是", "还是", "以及", "因为", "所以", "但是",
    };

    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    private static bool IsHan(char c) => c is >= '\u3400' and <= '\u9fff' or >= '\uf900' and <= '\ufaff';

    public void Add(string? text, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(text)) return;
        var i = 0;
        while (i < text.Length)
        {
            if (!char.IsLetterOrDigit(text[i])) { i++; continue; }
            var han = IsHan(text[i]);
            var start = i++;
            // 限制单次分词的输入，避免一篇无标点长文构造过大的分词图。
            while (i < text.Length && char.IsLetterOrDigit(text[i]) && IsHan(text[i]) == han &&
                   (!han || i - start < 1024)) i++;
            ct.ThrowIfCancellationRequested();
            if (i - start < 2) continue;
            if (han)
            {
                foreach (var word in Segmenter.Value.Cut(text[start..i], false, false))
                    Count(word);
            }
            else if (i - start <= 64)
            {
                Count(text[start..i].ToLowerInvariant());
            }
        }
    }

    private void Count(string word)
    {
        if (word.Length < 2 || StopWords.Contains(word) || !word.Any(char.IsLetter) ||
            word.Equals(target, StringComparison.OrdinalIgnoreCase) ||
            ObjectId.TryParse(word, out _) || Guid.TryParse(word, out _)) return;

        _counts[word] = _counts.GetValueOrDefault(word) + 1;
    }

    public List<WordCloudItem> Top() => _counts.OrderByDescending(p => p.Value)
        .ThenBy(p => p.Key, StringComparer.Ordinal).Take(20)
        .Select(p => new WordCloudItem(p.Key, p.Value)).ToList();
}
