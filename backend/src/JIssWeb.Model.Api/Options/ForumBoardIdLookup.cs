namespace JIssWeb.Model.Api.Options;

public static class ForumBoardIdLookup
{
    public static string? ResolveConfiguredBoardTitle(ForumBoardsOptions options, string? boardId)
    {
        if (string.IsNullOrWhiteSpace(boardId)) return null;
        var id = boardId.Trim();
        return options.Boards?.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))?.Title?.Trim();
    }

    /// <summary>A title can refer to more than one board. Never guess a canonical audit ID.</summary>
    public static string? ResolveBoardIdFromTitle(ForumBoardsOptions options, string? boardTitle)
    {
        var matches = MatchingBoardIds(options, boardTitle);
        return matches.Length == 1 && matches[0].Length > 0 ? matches[0] : null;
    }

    internal static string[] MatchingBoardIds(ForumBoardsOptions options, string? boardTitle)
    {
        if (string.IsNullOrWhiteSpace(boardTitle)) return [];
        var title = boardTitle.Trim();
        return options.Boards?
            .Where(x => string.Equals(x.Title?.Trim(), title, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Id?.Trim() ?? "")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
    }
}
