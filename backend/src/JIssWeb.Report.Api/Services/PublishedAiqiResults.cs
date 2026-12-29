using JIssWeb.Infrastructure;
using JIssWeb.Report.Api.Models;
using MongoDB.Driver;

namespace JIssWeb.Report.Api.Services;

/// <summary>只读经核对的周指标。旧指标由账务批处理按原周重核，不提前发布残缺样本。</summary>
internal static class PublishedAiqiResults
{
    internal static async Task<List<DashboardAiqiResult>> LatestAsync(
        IMongoDatabase db, int count, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var releases = new PublishedArenaWeeks(db, now.UtcDateTime, ArenaDashboardSchedule.For(now));
        var metrics = db.GetCollection<DashboardAiqiResult>(DashboardCollectionNames.AiqiResults);
        var result = new List<DashboardAiqiResult>();
        using var cursor = await metrics.Find(m => m.SourceWeeks != null, new FindOptions { BatchSize = 16 })
            .SortByDescending(m => m.WeekKey).ToCursorAsync(ct);
        while (await cursor.MoveNextAsync(ct))
        {
            var page = cursor.Current.ToList();
            var keys = page.SelectMany(m => m.SourceWeeks!).Distinct(StringComparer.Ordinal).ToArray();
            var published = (await releases.AvailableAsync(keys, ct)).ToHashSet(StringComparer.Ordinal);
            foreach (var metric in page)
            {
                if (metric.SourceWeeks is not { Length: > 0 } || !metric.SourceWeeks.All(published.Contains)) continue;
                result.Add(metric);
                if (result.Count >= count) return result;
            }
        }
        return result;
    }
}
