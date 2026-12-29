using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Accounting.Api.Services;

/// <summary>账务及指标只读周任务的投递状态，不接触通知或投递名单。</summary>
internal static class SettlementPublication
{
    internal static async Task<HashSet<string>> ReadAsync(
        IMongoCollection<BsonDocument> jobs, IEnumerable<string> keys, CancellationToken ct)
    {
        var weeks = keys.Where(w => !string.IsNullOrWhiteSpace(w)).Distinct(StringComparer.Ordinal).ToArray();
        if (weeks.Length == 0) return [];
        var f = Builders<BsonDocument>.Filter;
        var now = DateTime.UtcNow;
        var projection = Builders<BsonDocument>.Projection.Include("WeekKey").Include("State")
            .Include("PublishedAtUtc").Include("DeliveredAtUtc").Exclude("_id");
        var rows = await jobs.Find(f.In("WeekKey", weeks) & f.Eq("State", "completed")
                & f.Lte("PublishedAtUtc", now) & f.Exists("Deliveries", false))
            .Project(projection).ToListAsync(ct);
        return rows.Where(r => r["WeekKey"].IsString && r["State"] == "completed" && r["PublishedAtUtc"].IsBsonDateTime
                && (!r.TryGetValue("DeliveredAtUtc", out var released) || released.IsBsonDateTime && released.ToUniversalTime() <= now))
            .Select(r => r["WeekKey"].AsString).ToHashSet(StringComparer.Ordinal);
    }
}
