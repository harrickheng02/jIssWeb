using System.Globalization;
using System.Text;
using JIssWeb.Infrastructure;
using JIssWeb.Report.Api.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Report.Api.Services;

/// <summary>只读已公开周结算与账号键，按周核对真实样本并抑制小样本。</summary>
public sealed class ResearchWeeklyExportService(
    [FromKeyedServices("arena-dashboard-model")] IMongoDatabase db,
    [FromKeyedServices("arena-dashboard-user")] IMongoDatabase accountsDb)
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

    private sealed class Cohort
    {
        private readonly Dictionary<string, int> _outcomes = new(StringComparer.Ordinal);
        private long _hits;
        private long _misses;
        private int _hitAccounts;
        private int _missAccounts;

        public void Include(string id, bool hit)
        {
            var bit = hit ? 1 : 2;
            var prior = _outcomes.GetValueOrDefault(id);
            if (hit) _hits++; else _misses++;
            if ((prior & bit) != 0) return;
            _outcomes[id] = prior | bit;
            if (hit) _hitAccounts++; else _missAccounts++;
        }

        public Counts Snapshot() => new(_outcomes.Count, _hits, _misses, _hitAccounts, _missAccounts);
    }

    private async Task<Dictionary<(string, string), Counts>> CountAsync(string[] weeks, CancellationToken ct)
    {
        // 指认时不查询目标。下载时才分批核实两个角色的账号键，不读取身份资料或账号类型。
        // 按周流式处理，跨批去重只保留当前周的两个集合，换周后仅保留计数。
        BsonDocument[] pipeline =
        [
            new("$match", SettledArenaDecisions.ForResearch(weeks)),
            new("$sort", new BsonDocument("WeekId", 1)),
            new("$project", new BsonDocument
            {
                { "_id", 0 }, { "WeekId", 1 }, { "UserId", 1 }, { "TargetUserId", 1 }, { "Type", 1 },
            }),
        ];
        using var cursor = await db.GetCollection<BsonDocument>(HallCollectionNames.PointsEvents)
            .AggregateAsync<BsonDocument>(pipeline, new AggregateOptions { AllowDiskUse = true, BatchSize = 256 }, ct);
        var accounts = accountsDb.GetCollection<DashboardUser>(DashboardCollectionNames.Users);
        var counts = new Dictionary<(string, string), Counts>();
        var participants = new Cohort();
        var targets = new Cohort();
        string? week = null;
        void CloseWeek()
        {
            if (week is null) return;
            counts[(week, "participants")] = participants.Snapshot();
            counts[(week, "targets")] = targets.Snapshot();
        }

        while (await cursor.MoveNextAsync(ct))
        {
            var rows = cursor.Current.ToList();
            if (rows.Count == 0) continue;
            var ids = rows.SelectMany(r => new[] { r["UserId"].AsString, r["TargetUserId"].AsString })
                .Distinct(StringComparer.Ordinal).ToArray();
            var matches = await accounts.Find(a => ids.Contains(a.Id)).Project(a => a.Id).ToListAsync(ct);
            var known = matches.ToHashSet(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                var actor = row["UserId"].AsString;
                var target = row["TargetUserId"].AsString;
                if (actor == target || !known.Contains(actor) || !known.Contains(target)) continue;
                if (row["WeekId"].AsString != week)
                {
                    CloseWeek();
                    week = row["WeekId"].AsString;
                    participants = new Cohort();
                    targets = new Cohort();
                }
                var hit = row["Type"] == "accusation_hit";
                participants.Include(actor, hit);
                targets.Include(target, hit);
            }
        }
        CloseWeek();
        return counts;
    }
}
