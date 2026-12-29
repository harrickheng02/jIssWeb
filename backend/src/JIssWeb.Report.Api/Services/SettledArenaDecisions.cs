using MongoDB.Bson;

namespace JIssWeb.Report.Api.Services;

/// <summary>已公开周的判定事件。排除无明确归属的旧行，以及会被 Mongo 等值查询匹配到的数组。</summary>
internal static class SettledArenaDecisions
{
    public static BsonDocument ForPlayer(string week, string user) => Match(week, user);

    public static BsonDocument ForResearch(string[] weeks) =>
        Match(new BsonDocument("$in", new BsonArray(weeks)), new BsonRegularExpression(@"\S"));

    private static BsonDocument Match(BsonValue weeks, BsonValue users) =>
        new()
        {
            { "WeekId", weeks },
            { "Type", new BsonDocument("$in", new BsonArray { "accusation_hit", "accusation_miss" }) },
            { "UserId", users },
            { "TargetUserId", new BsonRegularExpression(@"\S") },
            { "$expr", new BsonDocument("$and", new BsonArray(
                new[] { "WeekId", "UserId", "TargetUserId", "Type" }.Select(field =>
                    new BsonDocument("$eq", new BsonArray { new BsonDocument("$type", "$" + field), "string" })))) },
        };
}
