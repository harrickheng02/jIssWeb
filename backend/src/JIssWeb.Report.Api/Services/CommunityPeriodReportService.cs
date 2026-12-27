using JIssWeb.Report.Api.Models;
using MongoDB.Driver;

namespace JIssWeb.Report.Api.Services;

public sealed record CommunityPostCounts(DateTime FromUtc, DateTime ToUtc, long PostsTotal, long PostsAi, long PostsHuman);

public sealed class CommunityPeriodReportService(
    [FromKeyedServices("arena-dashboard-model")] IMongoDatabase database)
{
    public async Task<CommunityPostCounts[]> CountAsync(DateTime start, DateTime end, CancellationToken ct)
    {
        // 与周报的作者判定一致。只读智能体 ID，避免对每个作者再发一次查询。
        var agentIds = await database.GetCollection<DashboardAgentPersona>(DashboardCollectionNames.AgentPersonas)
            .Find(FilterDefinition<DashboardAgentPersona>.Empty)
            .Project(x => x.AgentUserId)
            .ToListAsync(ct);
        var agents = agentIds.Where(id => !string.IsNullOrEmpty(id)).ToHashSet(StringComparer.Ordinal);

        // 使用 Model 既有的 State + CreatedAtUtc 索引，只传回作者分组计数。
        var filter = Builders<DashboardForumPost>.Filter;
        using var cursor = await database.GetCollection<DashboardForumPost>(DashboardCollectionNames.ForumPosts)
            .Aggregate()
            .Match(filter.Eq("State", "published")
                & filter.Gte(x => x.CreatedAtUtc, start)
                & filter.Lt(x => x.CreatedAtUtc, end))
            .Group(x => x.AuthorSubId, group => new { Author = group.Key, Count = group.LongCount() })
            .ToCursorAsync(ct);

        long total = 0, ai = 0;
        while (await cursor.MoveNextAsync(ct))
        {
            foreach (var row in cursor.Current)
            {
                total += row.Count;
                if (agents.Contains(row.Author)) ai += row.Count;
            }
        }

        return total == 0 ? [] : [new CommunityPostCounts(start, end, total, ai, total - ai)];
    }
}
