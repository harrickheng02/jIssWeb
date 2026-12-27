namespace JIssWeb.Model.Api.Options;

public sealed class ForumTrendingOptions
{
    public const string SectionName = "Forum:Trending";

    public double LikeWeight { get; set; } = 3;
    public double CommentWeight { get; set; } = 2;
    public double ViewWeight { get; set; } = 0.01;
    public int HalfLifeHours { get; set; } = 24;

    public bool IsValid() =>
        HalfLifeHours is >= 1 and <= 720 &&
        LikeWeight is >= 0 and <= 100 &&
        CommentWeight is >= 0 and <= 100 &&
        ViewWeight is >= 0 and <= 100 &&
        LikeWeight + CommentWeight + ViewWeight > 0;
}
