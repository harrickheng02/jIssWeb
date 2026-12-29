using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

// 个人查询与治理队列的权限不同。仅从当前举报人的工单派生进度和可公开的链接。
internal sealed class ReporterHistory(IMongoDatabase db)
{
    private readonly IMongoCollection<ForumReportRecord> _reports =
        db.GetCollection<ForumReportRecord>(ForumMongoSetup.ReportsCollectionName);
    private readonly IMongoCollection<ForumPostRecord> _posts =
        db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
    private readonly IMongoCollection<ForumReplyRecord> _replies =
        db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
    private static readonly FilterDefinitionBuilder<ForumReportRecord> Filter = Builders<ForumReportRecord>.Filter;

    internal sealed record PublicTarget(string PostId, string Title);
    internal sealed record Entry(ForumReportRecord Report, PublicTarget? Target);
    private sealed record Reference(ForumReportRecord Report, string? ReplyId);
    private sealed record WithReply(ForumReportRecord Report, ForumReplyRecord[] Replies);
    private sealed record Parents(ForumReportRecord Report, string[] PostIds, string? LinkId);
    private sealed record WithPosts(ForumReportRecord Report, string? LinkId, ForumPostRecord[] Posts);

    private static readonly FilterDefinitionBuilder<Entry> Stage = Builders<Entry>.Filter;
    private static readonly FilterDefinition<Entry> Pending =
        Stage.Eq(r => r.Report.Status, ForumReportStatuses.Pending);
    private static readonly Dictionary<string, FilterDefinition<Entry>> Stages = new(StringComparer.Ordinal)
    {
        ["all"] = Stage.Empty,
        ["pending"] = Pending & Stage.Eq(r => r.Report.AcknowledgedAtUtc, null),
        ["processing"] = Pending & Stage.Ne(r => r.Report.AcknowledgedAtUtc, null),
        ["closed"] = Stage.Ne(r => r.Report.Status, ForumReportStatuses.Pending),
    };

    internal static bool IsStage(string stage) => Stages.ContainsKey(stage);

    private static FilterDefinition<ForumReportRecord> Own(string sub) =>
        Filter.Eq(r => r.ReporterSub, sub) & Filter.In(r => r.TargetType, new[] { "post", "reply" })
        & Filter.In(r => r.Status, new[]
        {
            ForumReportStatuses.Pending, ForumReportStatuses.Resolved, ForumReportStatuses.Rejected,
            ForumReportStatuses.Acknowledged, ForumReportStatuses.Dismissed,
        });

    private IAggregateFluent<Entry> Visible(FilterDefinition<ForumReportRecord> filter,
        bool ordered = false, bool includeReason = false)
    {
        var source = _reports.Aggregate(new AggregateOptions { MaxTime = TimeSpan.FromSeconds(10) })
            .Match(filter);
        if (ordered) source = source.SortByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id);
        var fields = Builders<ForumReportRecord>.Projection
            .Include(r => r.Id).Include(r => r.Status).Include(r => r.PostId)
            .Include(r => r.TargetType).Include(r => r.TargetId).Include(r => r.CreatedAtUtc)
            .Include(r => r.AcknowledgedAtUtc).Include(r => r.HandledAtUtc);
        if (includeReason) fields = fields.Include(r => r.Reason);

        // 帖子和回复可能同号。只有回复举报需要查询实际父帖，未公开的回复也要核对。
        return source.Project<ForumReportRecord>(fields)
            .Project(r => new Reference(r, r.TargetType == "reply" ? r.TargetId : null))
            .Lookup<Reference, ForumReplyRecord, WithReply>(
                _replies, x => x.ReplyId, reply => reply.Id, x => x.Replies)
            .Project(x => new Parents(x.Report, new[]
            {
                x.Report.PostId, x.Report.TargetType == "post" ? x.Report.TargetId : x.Replies[0].PostId,
            }, x.Report.TargetType == "post" ? x.Report.TargetId :
                x.Replies[0].State == ForumContentStates.Published ? x.Replies[0].PostId : null))
            .Lookup<Parents, ForumPostRecord, WithPosts>(
                _posts, x => x.PostIds, post => post.Id, x => x.Posts)
            // 记录中的父帖或实际父帖尚未揭露时整条排除。普通不可用内容仍保留进度。
            .Match(x => !x.Posts.Any(p => p.State == ForumContentStates.ArenaPending))
            .Project(x => new Entry(x.Report, x.Posts
                .Where(p => p.Id == x.LinkId && p.State == ForumContentStates.Published &&
                    ((x.Report.PostId ?? "") == "" || p.Id == x.Report.PostId))
                .Select(p => new PublicTarget(p.Id, p.Title)).FirstOrDefault()));
    }

    internal async Task<(IReadOnlyList<Entry> Rows, Dictionary<string, int> Counts)> ListAsync(
        string sub, string stage, int page, int pageSize, CancellationToken ct)
    {
        var scope = new EmptyPipelineDefinition<Entry>();
        var result = await Visible(Own(sub), ordered: true)
            .Facet(
                AggregateFacet.Create("items", scope.Match(Stages[stage]).Skip((page - 1) * pageSize).Limit(pageSize)),
                AggregateFacet.Create("pending", scope.Match(Stages["pending"]).Count()),
                AggregateFacet.Create("processing", scope.Match(Stages["processing"]).Count()),
                AggregateFacet.Create("closed", scope.Match(Stages["closed"]).Count()))
            .SingleAsync(ct);

        var counts = result.Facets.Skip(1).ToDictionary(f => f.Name,
            f => checked((int)(f.Output<AggregateCountResult>().FirstOrDefault()?.Count ?? 0)), StringComparer.Ordinal);
        counts["all"] = counts.Values.Sum();
        return (result.Facets[0].Output<Entry>(), counts);
    }

    internal async Task<Entry?> FindAsync(string sub, string id, CancellationToken ct, bool includeReason = false) =>
        await Visible(Own(sub) & Filter.Eq(r => r.Id, id), includeReason: includeReason).FirstOrDefaultAsync(ct);

    internal async Task<HashSet<string>> VisibleIdsAsync(string sub, List<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var found = await Visible(Own(sub) & Filter.In(r => r.Id, ids)).Project(r => r.Report.Id).ToListAsync(ct);
        return found.ToHashSet(StringComparer.Ordinal);
    }
}
