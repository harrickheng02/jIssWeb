using System.Text.Json;

namespace JIssWeb.Common.Security;

public static class ForumBoardIdsClaimJson
{
    /// <summary>
    /// Serializes board ids for the <see cref="ForumBoardIdsClaim"/> value (JSON array of strings).
    /// </summary>
    public static string Serialize(IReadOnlyList<string> boardIds)
    {
        var list = boardIds.Select(s => (s ?? "").Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return JsonSerializer.Serialize(list);
    }

    public static bool TryDeserialize(string raw, out List<string> boardIds)
    {
        boardIds = new List<string>();
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        try
        {
            var arr = JsonSerializer.Deserialize<List<string?>>(raw.Trim());
            // Only an actual empty list may request roster fallback. Reject the whole
            // scope if any id is invalid, even when a preceding id was valid.
            if (arr is null || arr.Any(string.IsNullOrWhiteSpace))
                return false;
            boardIds = arr.Select(id => id!.Trim()).ToList();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
