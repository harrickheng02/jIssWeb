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
            if ((await DeliveredAsync(cursor.Current, ct)).FirstOrDefault() is { } issue) return issue;
        return null;
    }

    private static readonly ProjectionDefinition<BsonDocument> Header = Builders<BsonDocument>.Projection
        .Include("WeekKey").Include("State").Include("PublishedAtUtc").Include("DeliveredAtUtc").Include("ConfessionPostIds");

    private Issue? Decode(BsonDocument row)
    {
        if (row["State"] != "completed" || !row["PublishedAtUtc"].IsBsonDateTime || !row["WeekKey"].IsString
            || !IsMonday(row["WeekKey"].AsString)) return null;
        if (row.TryGetValue("DeliveredAtUtc", out var delivered)
            && (!delivered.IsBsonDateTime || delivered.ToUniversalTime() > utcNow)) return null;
        return new Issue(row["WeekKey"].AsString, row["PublishedAtUtc"].ToUniversalTime());
    }

    // 旧服务先写 completed 后释放帖子和通知，且没有 Deliveries。只按批次和帖子键
    // 批量核验未放行的痕迹，不取通知正文、收件人、作者或事件。已删除的帖子仍可留空。
    private async Task<List<Issue>> DeliveredAsync(IEnumerable<BsonDocument> candidates, CancellationToken ct)
    {
        var rows = candidates.Where(r => Decode(r) is not null).ToList();
        var legacy = rows.Where(r => !r.Contains("DeliveredAtUtc")).ToList();
        if (legacy.Count == 0) return rows.Select(Decode).OfType<Issue>().ToList();

        var batchIds = legacy.Select(r => r["_id"].ToString()!).ToArray();
        var notices = database.GetCollection<BsonDocument>("forum_in_app_notifications");
        using var pending = await notices.DistinctAsync<string>("BatchId",
            Filter.In("BatchId", batchIds) & Filter.Eq("ReleasedAtUtc", BsonNull.Value), cancellationToken: ct);
        var blocked = (await pending.ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var posts = legacy.SelectMany(r => PostIds(r).Select(id => (Id: id, Batch: r["_id"].ToString()!)))
            .ToLookup(x => x.Id, x => x.Batch, StringComparer.Ordinal);
        if (posts.Count > 0)
        {
            var privatePosts = await database.GetCollection<BsonDocument>("forum_posts")
                .Find(Filter.In("_id", posts.Select(g => g.Key)) & Filter.Eq("State", "arena_pending"))
                .Project(Builders<BsonDocument>.Projection.Include("_id")).ToListAsync(ct);
            foreach (var post in privatePosts) blocked.UnionWith(posts[post["_id"].AsString]);
        }
        return rows.Where(r => !blocked.Contains(r["_id"].ToString()!)).Select(Decode).OfType<Issue>().ToList();
    }

    private static IEnumerable<string> PostIds(BsonDocument row) =>
        row.TryGetValue("ConfessionPostIds", out var ids) && ids.IsBsonArray
            ? ids.AsBsonArray.Where(id => id.IsString).Select(id => id.AsString) : [];

    public async Task<string[]> AvailableAsync(string[] weeks, CancellationToken ct)
    {
        var rows = await _jobs.Find(_published & Filter.In("WeekKey", weeks)).Project(Header).ToListAsync(ct);
        var available = (await DeliveredAsync(rows, ct)).Select(x => x.Week).ToHashSet(StringComparer.Ordinal);
        return weeks.Where(available.Contains).ToArray();
    }

    public async Task<string[]> ConfessionIdsAsync(Issue issue, CancellationToken ct)
    {
        var row = await _jobs.Find(_published & Filter.Eq("WeekKey", issue.Week))
            .Project(Builders<BsonDocument>.Projection.Include("ConfessionPostIds").Exclude("_id"))
            .FirstOrDefaultAsync(ct);
        if (row is null) return [];
        return PostIds(row)
            .Where(id => id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            .Distinct(StringComparer.Ordinal).ToArray();
    }
}
