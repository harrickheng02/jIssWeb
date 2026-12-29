using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Infrastructure;

/// <summary>只读周揭露索引。公告、战报与研究导出共用投递完成条件，不读取指认人或投递名单。</summary>
public sealed class PublishedArenaWeeks(IMongoDatabase database, DateTime utcNow, string currentMonday)
{
    private static readonly FilterDefinitionBuilder<BsonDocument> Filter = Builders<BsonDocument>.Filter;
    private readonly IMongoCollection<BsonDocument> _jobs = database.GetCollection<BsonDocument>("arena_reveal_jobs");

    // completed 先于实际投递。自白帖、淘汰和通知全部放行后，Model 才移除本周的临时名单。
    private readonly FilterDefinition<BsonDocument> _published =
        Filter.Lt("WeekKey", currentMonday) & Filter.Eq("State", "completed")
        & Filter.Lte("PublishedAtUtc", utcNow) & Filter.Exists("Deliveries", false);

    public static bool IsMonday(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
        && day.DayOfWeek == DayOfWeek.Monday;

    public sealed record Issue(string Week, DateTime PublishedAtUtc);

    public Task<Issue?> FindAsync(string? week, CancellationToken ct) =>
        FirstAsync(week is null ? Filter.Empty : Filter.Eq("WeekKey", week), false, ct);

    public Task<Issue?> PreviousAsync(string week, CancellationToken ct) =>
        FirstAsync(Filter.Lt("WeekKey", week), false, ct);

    public Task<Issue?> NextAsync(string week, CancellationToken ct) =>
        FirstAsync(Filter.Gt("WeekKey", week), true, ct);

    private async Task<Issue?> FirstAsync(FilterDefinition<BsonDocument> range, bool ascending, CancellationToken ct)
    {
        var order = Builders<BsonDocument>.Sort;
        // 按已有周键索引寻址。遇到旧库中的无效日期时继续找，不让它遮住有效的往期。
        using var cursor = await _jobs.Find(_published & range, new FindOptions { BatchSize = 4 })
            .Sort(ascending ? order.Ascending("WeekKey") : order.Descending("WeekKey"))
            .Project(Header).ToCursorAsync(ct);
        while (await cursor.MoveNextAsync(ct))
            foreach (var row in cursor.Current)
                if (Decode(row) is { } issue) return issue;
        return null;
    }

    private static readonly ProjectionDefinition<BsonDocument> Header = Builders<BsonDocument>.Projection
        .Include("WeekKey").Include("State").Include("PublishedAtUtc").Exclude("_id");

    private static Issue? Decode(BsonDocument row)
    {
        if (row["State"] != "completed" || !row["PublishedAtUtc"].IsBsonDateTime || !row["WeekKey"].IsString
            || !IsMonday(row["WeekKey"].AsString)) return null;
        return new Issue(row["WeekKey"].AsString, row["PublishedAtUtc"].ToUniversalTime());
    }

    public async Task<string[]> AvailableAsync(string[] weeks, CancellationToken ct)
    {
        var rows = await _jobs.Find(_published & Filter.In("WeekKey", weeks)).Project(Header).ToListAsync(ct);
        var available = rows.Select(Decode).OfType<Issue>().Select(x => x.Week).ToHashSet(StringComparer.Ordinal);
        return weeks.Where(available.Contains).ToArray();
    }

    public async Task<string[]> ConfessionIdsAsync(Issue issue, CancellationToken ct)
    {
        var row = await _jobs.Find(_published & Filter.Eq("WeekKey", issue.Week))
            .Project(Builders<BsonDocument>.Projection.Include("ConfessionPostIds").Exclude("_id"))
            .FirstOrDefaultAsync(ct);
        if (row is null || !row.TryGetValue("ConfessionPostIds", out var ids) || !ids.IsBsonArray) return [];
        return ids.AsBsonArray.Where(id => id.IsString).Select(id => id.AsString)
            .Where(id => id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            .Distinct(StringComparer.Ordinal).ToArray();
    }
}
