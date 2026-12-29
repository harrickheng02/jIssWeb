namespace JIssWeb.Model.Api.Options;

public class ForumBoardsOptions
{
    public const string SectionName = "Forum";

    public List<ForumBoardEntry> Boards { get; set; } = new();

    public string DefaultTitle()
    {
        var general = Boards.FirstOrDefault(x => x.Id.Equals("general", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(general?.Title)) return general.Title.Trim();
        var first = Boards.FirstOrDefault();
        return string.IsNullOrWhiteSpace(first?.Title) ? "综合" : first.Title.Trim();
    }
}

public class ForumBoardEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
}
