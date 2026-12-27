using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Mongo;

internal static class ForumTrendingQuery
{
    internal static readonly TimeSpan MaxTime = TimeSpan.FromSeconds(5);

    internal static Task<List<ForumPostRecord>> ReadPageAsync(
        IMongoCollection<ForumPostRecord> posts, FilterDefinition<ForumPostRecord> filter,
        ForumTrendingOptions settings, int skip, int limit, CancellationToken cancellationToken)
    {
        var rank = new BsonDocument
        {
            { "_sticky", new BsonDocument("$ifNull", new BsonArray { "$IsSticky", false }) },
            { "_rank", Score(settings) }
        };
        var sort = new BsonDocument { { "_sticky", -1 }, { "_rank", -1 }, { "CreatedAtUtc", -1 }, { "_id", 1 } };

        return posts.Aggregate(new AggregateOptions { MaxTime = MaxTime, AllowDiskUse = true })
            .Match(filter)
            .AppendStage<BsonDocument>(new BsonDocument("$project", new BsonDocument("Body", 0)))
            .AppendStage<BsonDocument>(new BsonDocument("$addFields", rank))
            .Sort(sort)
            .Skip(skip)
            .Limit(limit)
            .AppendStage<ForumPostRecord>(new BsonDocument("$unset", new BsonArray { "_sticky", "_rank" }))
            .ToListAsync(cancellationToken);
    }

    // Ranking by log2(engagement) - age / halfLife is equivalent to exponential decay.
    // Drop the common -now / halfLife term to keep the same order across page requests.
    private static BsonDocument Score(ForumTrendingOptions settings)
    {
        static BsonDocument Weighted(string field, double weight) =>
            new("$multiply", new BsonArray
            {
                weight, new BsonDocument("$max", new BsonArray { 0, "$" + field })
            });

        var engagement = new BsonDocument("$add", new BsonArray
        {
            1,
            Weighted(nameof(ForumPostRecord.LikeCount), settings.LikeWeight),
            Weighted(nameof(ForumPostRecord.CommentCount), settings.CommentWeight),
            Weighted(nameof(ForumPostRecord.ViewCount), settings.ViewWeight)
        });
        var milliseconds = new BsonDocument("$toLong", "$CreatedAtUtc");
        var halfLife = TimeSpan.FromHours(settings.HalfLifeHours).TotalMilliseconds;
        return new BsonDocument("$add", new BsonArray
        {
            new BsonDocument("$log", new BsonArray { engagement, 2 }),
            new BsonDocument("$divide", new BsonArray { milliseconds, halfLife })
        });
    }
}
