using System.Globalization;
using System.Text;
using JIssWeb.Infrastructure;
using JIssWeb.Report.Api.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Report.Api.Services;

/// <summary>只读周结算与不可变事件。不同参与者和被指认者只在数据库内去重。</summary>
public sealed class ResearchWeeklyExportService([FromKeyedServices("arena-dashboard-model")] IMongoDatabase db)
{
    private const int Minimum = 5;
    private const string Header = "week_start,participants,targets,settled_decisions,hits,misses\r\n";
    private static readonly FilterDefinitionBuilder<BsonDocument> Filter = Builders<BsonDocument>.Filter;

    public async Task<string?> ApprovalAsync(string sub, DateTime now, CancellationToken ct)
    {
        var grant = await db.GetCollection<BsonDocument>("research_access")
            .Find(Filter.Eq("_id", sub)).FirstOrDefaultAsync(ct);
        if (grant is null || grant.GetValue("Status", "") != "approved" ||
            !grant.GetValue("ApprovedBy", BsonNull.Value).IsString || string.IsNullOrWhiteSpace(grant["ApprovedBy"].AsString)
            || !grant.GetValue("ApprovedAtUtc", BsonNull.Value).IsBsonDateTime || grant["ApprovedAtUtc"].ToUniversalTime() > now
            || !grant.GetValue("RevokedAtUtc", BsonNull.Value).IsBsonNull || !grant.GetValue("RevokedBy", BsonNull.Value).IsBsonNull
            || !grant.GetValue("RequestId", BsonNull.Value).IsString) return null;
        var requestId = grant["RequestId"].AsString;
        return Guid.TryParseExact(requestId, "N", out _) ? requestId : null;
    }

    public async Task<byte[]> ExportAsync(DateOnly from, DateOnly to, DateTime now, CancellationToken ct)
    {
        var keys = Enumerable.Range(0, (to.DayNumber - from.DayNumber) / 7 + 1)
            .Select(i => from.AddDays(i * 7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray();
        var releases = new PublishedArenaWeeks(db, now, ArenaDashboardSchedule.For(new DateTimeOffset(now, TimeSpan.Zero)));
        var weeks = await releases.AvailableAsync(keys, ct);
        if (weeks.Length == 0) return Encoding.UTF8.GetBytes(Header);

        var result = new StringBuilder(Header);
        var totals = await CountAsync(weeks, ct);
        foreach (var week in weeks)
        {
            if (!totals.TryGetValue((week, "participants"), out var users)
                || !totals.TryGetValue((week, "targets"), out var targets)
                || users.Distinct < Minimum || targets.Distinct < Minimum) continue;

            result.Append(CultureInfo.InvariantCulture, $"{week},{users.Distinct},{targets.Distinct},{users.Hits + users.Misses},");
            if (users.CanDiscloseOutcomes && targets.CanDiscloseOutcomes)
                result.Append(CultureInfo.InvariantCulture, $"{users.Hits},{users.Misses}");
            else
                result.Append(','); // 同时隐藏互补单元格，不能由总量反推出小样本。
            result.Append("\r\n");
        }
        return Encoding.UTF8.GetBytes(result.ToString());
    }

    private sealed record Counts(long Distinct, long Hits, long Misses, long HitAccounts, long MissAccounts)
    {
        public bool CanDiscloseOutcomes => HitAccounts >= Minimum && MissAccounts >= Minimum;
    }

    private async Task<Dictionary<(string, string), Counts>> CountAsync(string[] weeks, CancellationToken ct)
    {
        // 两个方向在同一次扫描内分组。先按周、方向和账号累计，再按周和方向计人数。
        // 避免将账号列表送回应用层，也避免把整周的 ID 堆入一个超大文档。
        BsonDocument[] pipeline =
        [
            new("$match", SettledArenaDecisions.ForResearch(weeks)),
            BsonDocument.Parse("""
                { $project: {
                    WeekId: 1, Type: 1,
                    sides: [
                        { axis: "participants", account: "$UserId" },
                        { axis: "targets", account: "$TargetUserId" }
                    ]
                } }
                """),
            new("$unwind", "$sides"),
            BsonDocument.Parse("""
                { $group: {
                    _id: { week: "$WeekId", axis: "$sides.axis", account: "$sides.account" },
                    hits: { $sum: { $cond: [ { $eq: [ "$Type", "accusation_hit" ] }, 1, 0 ] } },
                    misses: { $sum: { $cond: [ { $eq: [ "$Type", "accusation_miss" ] }, 1, 0 ] } }
                } }
                """),
            BsonDocument.Parse("""
                { $group: {
                    _id: { week: "$_id.week", axis: "$_id.axis" },
                    distinct: { $sum: 1 }, hits: { $sum: "$hits" }, misses: { $sum: "$misses" },
                    hitAccounts: { $sum: { $cond: [ { $gt: [ "$hits", 0 ] }, 1, 0 ] } },
                    missAccounts: { $sum: { $cond: [ { $gt: [ "$misses", 0 ] }, 1, 0 ] } }
                } }
                """),
        ];
        var rows = await db.GetCollection<BsonDocument>(HallCollectionNames.PointsEvents)
            .Aggregate<BsonDocument>(pipeline, new AggregateOptions { AllowDiskUse = true }, ct).ToListAsync(ct);
        return rows.ToDictionary(r => (r["_id"]["week"].AsString, r["_id"]["axis"].AsString),
            r => new Counts(r["distinct"].ToInt64(), r["hits"].ToInt64(), r["misses"].ToInt64(),
                r["hitAccounts"].ToInt64(), r["missAccounts"].ToInt64()));
    }
}
