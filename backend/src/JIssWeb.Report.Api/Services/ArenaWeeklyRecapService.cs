using JIssWeb.Infrastructure;
using JIssWeb.Report.Api.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Report.Api.Services;

public sealed record WeeklyConfession(string PostId, string Nickname, string Title, string Excerpt);
public sealed record WeeklyRecap(string? Week, DateTime? PublishedAtUtc, string? PreviousWeek, string? NextWeek,
    int Page, int PageSize, int Total, WeeklyConfession[] Items);
public sealed record MyWeeklyResults(string Week, long Hits, long Misses);

public sealed class ArenaWeeklyRecapService([FromKeyedServices("arena-dashboard-model")] IMongoDatabase db, TimeProvider clock)
{
    public const int PageSize = 12;

    private PublishedArenaWeeks Releases()
    {
        var now = clock.GetUtcNow();
        return new PublishedArenaWeeks(db, now.UtcDateTime, ArenaDashboardSchedule.For(now));
    }

    public async Task<WeeklyRecap?> PublicAsync(string? week, int page, CancellationToken ct)
    {
        var releases = Releases();
        var issue = await releases.FindAsync(week, ct);
        if (issue is null)
            return week is null ? new WeeklyRecap(null, null, null, null, 1, PageSize, 0, []) : null;

        var previous = releases.PreviousAsync(issue.Week, ct);
        var next = releases.NextAsync(issue.Week, ct);
        var ids = releases.ConfessionIdsAsync(issue, ct);
        await Task.WhenAll(previous, next, ids);
        var (total, cards) = await ReadConfessionsAsync(await ids, page, ct);
        return new WeeklyRecap(issue.Week, issue.PublishedAtUtc, (await previous)?.Week, (await next)?.Week,
            page, PageSize, total, cards);
    }

    private async Task<(int Total, WeeklyConfession[] Cards)> ReadConfessionsAsync(string[] ids, int page, CancellationToken ct)
    {
        if (ids.Length == 0) return (0, []);
        // 不按标签或标题猜测自白。仅从当期帖子中筛选仍公开且身份已揭露的作者。
        // 去重先于计数和分页。摘要从当前正文截取，避免读出编辑前的旧文本。
        BsonDocument[] pipeline =
        [
            new("$match", new BsonDocument
            {
                { "_id", new BsonDocument("$in", new BsonArray(ids)) },
                { "State", "published" },
                { "AuthorSubId", new BsonRegularExpression(@"(*UCP)\S") },
            }),
            BsonDocument.Parse("""
                { $match: { $expr: { $and: [
                    { $eq: [ "$State", "published" ] },
                    { $eq: [ { $type: "$AuthorSubId" }, "string" ] },
                    { $eq: [ { $type: "$Title" }, "string" ] },
                    { $eq: [ { $type: "$Body" }, "string" ] }
                ] } } }
                """),
            BsonDocument.Parse("""
                { $project: {
                    AuthorSubId: 1,
                    title: { $substrCP: [ { $trim: { input: "$Title" } }, 0, 160 ] },
                    excerpt: { $substrCP: [ { $trim: { input: "$Body" } }, 0, 120 ] }
                } }
                """),
            new("$match", new BsonDocument
            {
                { "title", new BsonRegularExpression(@"(*UCP)\S") },
                { "excerpt", new BsonRegularExpression(@"(*UCP)\S") },
            }),
            new("$sort", new BsonDocument("_id", 1)),
            BsonDocument.Parse("""
                { $group: {
                    _id: "$AuthorSubId", postId: { $first: "$_id" },
                    title: { $first: "$title" }, excerpt: { $first: "$excerpt" }
                } }
                """),
            new("$lookup", new BsonDocument
            {
                { "from", HallCollectionNames.AgentPersonas }, { "localField", "_id" },
                { "foreignField", "_id" }, { "as", "author" },
            }),
            new("$unwind", "$author"),
            BsonDocument.Parse("""
                { $match: { $expr: { $and: [
                    { $eq: [ "$author.State", "eliminated" ] },
                    { $eq: [ "$author.AgentUserId", "$_id" ] }
                ] } } }
                """),
            BsonDocument.Parse("""
                { $project: {
                    _id: 0, postId: 1, title: 1, excerpt: 1,
                    nickname: { $cond: [
                        { $eq: [ { $type: "$author.Nickname" }, "string" ] },
                        { $substrCP: [ "$author.Nickname", 0, 80 ] }, ""
                    ] }
                } }
                """),
            new("$facet", new BsonDocument
            {
                { "count", new BsonArray { new BsonDocument("$count", "total") } },
                { "items", new BsonArray
                    {
                        new BsonDocument("$sort", new BsonDocument("postId", 1)),
                        new BsonDocument("$skip", (page - 1) * PageSize),
                        new BsonDocument("$limit", PageSize),
                    }
                },
            }),
        ];
        var result = await db.GetCollection<BsonDocument>(HallCollectionNames.ForumPosts)
            .Aggregate<BsonDocument>(pipeline, cancellationToken: ct).SingleAsync(ct);
        var counts = result["count"].AsBsonArray;
        var total = counts.Count == 0 ? 0 : counts[0]["total"].ToInt32();
        var cards = result["items"].AsBsonArray.Select(item =>
        {
            var nickname = item["nickname"].AsString.Trim();
            return new WeeklyConfession(item["postId"].AsString, nickname.Length > 0 ? nickname : "已揭露 AI",
                item["title"].AsString, item["excerpt"].AsString);
        }).ToArray();
        return (total, cards);
    }

    public async Task<MyWeeklyResults?> MineAsync(string week, string user, CancellationToken ct)
    {
        if (await Releases().FindAsync(week, ct) is null) return null;
        // 只在数据库内按本人和周键汇总。与钱包的实际增减分开，不返回目标或事件标识。
        BsonDocument[] pipeline =
        [
            new("$match", SettledArenaDecisions.ForPlayer(week, user)),
            BsonDocument.Parse("""{ $group: { _id: "$Type", count: { $sum: 1 } } }"""),
        ];
        var counts = (await db.GetCollection<BsonDocument>(HallCollectionNames.PointsEvents)
            .Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct))
            .ToDictionary(row => row["_id"].AsString, row => row["count"].ToInt64());
        return new MyWeeklyResults(week, counts.GetValueOrDefault("accusation_hit"), counts.GetValueOrDefault("accusation_miss"));
    }
}
