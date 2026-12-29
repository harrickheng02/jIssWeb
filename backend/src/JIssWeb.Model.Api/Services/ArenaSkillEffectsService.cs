using JIssWeb.Common;
using JIssWeb.Model.Api.Options;
using MongoDB.Driver.Linq;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Models;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

/// <summary>
/// 图灵场技能效果服务（论坛域，#35）。购买/扣费/库存登记在 Accounting.Api；本服务只负责「效果」：
/// - 行为扫描：校验调用者持有未核销 behavior_scan，聚合目标近 7 日帖/回复成词云。
/// - 公开质询：校验调用者持有未核销 public_inquiry，生成公开帖 + 24h 回应任务（agent 调度感知）+ 核销技能。
/// 通过共享 Mongo 库直接读取 user_skill_inventory（本地常量名，避免反向依赖 Accounting.Api）。
/// </summary>
public sealed class ArenaSkillEffectsService
{
    // 与 Accounting.Api.Mongo.AccountingMongoSetup.SkillInventoryCollectionName 保持一致（同库同集合）。
    private const string InventoryCollection = "user_skill_inventory";
    internal const string InquiryTitle = "公开质询";

    private readonly IMongoCollection<SkillInventoryRecord> _inventory;
    private readonly IMongoCollection<ForumPostRecord> _posts;
    private readonly IMongoCollection<ForumReplyRecord> _replies;
    private readonly IMongoCollection<ArenaInquiryTaskRecord> _inquiryTasks;
    private readonly ArenaInquiryTasks _inquiries;
    private readonly DiscussionReminderDelivery? _reminders;
    private readonly IContentModerationGate? _moderation;

    private readonly string _board;

    public ArenaSkillEffectsService(IMongoDatabase db, IContentModerationGate? moderation = null,
        ForumBoardsOptions? boards = null, ILogger<ArenaSkillEffectsService>? logger = null,
        DiscussionReminderDelivery? reminders = null)
    {
        _inventory = db.GetCollection<SkillInventoryRecord>(InventoryCollection);
        _posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        _replies = db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
        _inquiryTasks = db.GetCollection<ArenaInquiryTaskRecord>(ArenaMongoSetup.InquiryTasksCollectionName);
        _reminders = reminders;
        _inquiries = new ArenaInquiryTasks(db, logger);
        _board = boards?.DefaultTitle() ?? "综合";
        _moderation = moderation;
    }

    /// <summary>调用者是否持有指定技能且未核销。</summary>
    public async Task<bool> HasUnconsumedSkillAsync(string userId, string skillId, CancellationToken ct = default)
    {
        var f = Builders<SkillInventoryRecord>.Filter;
        return await _inventory.Find(
                f.Eq(x => x.UserId, userId) & f.Eq(x => x.SkillId, skillId) & f.Eq(x => x.Consumed, false))
            .AnyAsync(ct);
    }

    /// <summary>核销调用者的一条指定技能记录（一次性消耗品）。</summary>
    public async Task<SkillInventoryRecord?> ConsumeSkillAsync(string userId, string skillId, CancellationToken ct = default)
    {
        var f = Builders<SkillInventoryRecord>.Filter;
        return await _inventory.FindOneAndUpdateAsync(
            f.Eq(x => x.UserId, userId) & f.Eq(x => x.SkillId, skillId) & f.Eq(x => x.Consumed, false),
            Builders<SkillInventoryRecord>.Update.Set(x => x.Consumed, true),
            cancellationToken: ct);
    }

    /// <summary>
    /// 行为扫描：聚合目标近 7 日已发布帖/回复文本成词云（Top 20）。
    /// 不含 targetUserId / eventId（隐私红线）。
    /// </summary>
    public async Task<List<WordCloudItem>> BehaviorScanAsync(
        string targetUserId, CancellationToken ct = default)
    {
        var since = DateTime.UtcNow.AddDays(-7);
        var cloud = new BehaviorWordCloud(targetUserId);
        await _posts.Find(p => p.AuthorSubId == targetUserId
                && p.State == ForumContentStates.Published && p.CreatedAtUtc >= since)
            .Project(p => new { p.Title, p.Body })
            .ForEachAsync(post =>
            {
                cloud.Add(post.Title, ct);
                cloud.Add(post.Body, ct);
            }, ct);

        // 回复可以来自其他作者的旧帖，但父帖必须仍对公众可见。
        var replies = (
            from reply in _replies.AsQueryable()
            where reply.AuthorSubId == targetUserId && reply.State == ForumContentStates.Published
                && reply.CreatedAtUtc >= since
            join parent in _posts.AsQueryable() on reply.PostId equals parent.Id
            where parent.State == ForumContentStates.Published
            select reply.Body);

        using var cursor = await replies.ToCursorAsync(ct);
        await cursor.ForEachAsync(body => cloud.Add(body, ct), ct);
        return cloud.Top();
    }

    /// <summary>按收件人和公开原帖共同限定可见范围。列表不触发阅读计数或通知回执。</summary>
    public async Task<MyInquiryPage?> ReceivedInquiriesAsync(
        string userId, string scope, string? after, int size, CancellationToken ct = default)
    {
        if (size is < 1 or > 50 || scope is not ("active" or "answered" or "expired")) return null;
        var now = DateTime.UtcNow;
        var mine = _inquiryTasks.AsQueryable().Where(t => t.TargetUserId == userId && !t.AwaitingPublication);
        var active = scope == "active";
        var rows = scope switch
        {
            "active" => mine.Where(t => !t.Responded && t.RespondByUtc > now),
            "answered" => mine.Where(t => t.Responded),
            _ => mine.Where(t => !t.Responded && t.RespondByUtc <= now),
        };
        if (after is not null)
        {
            // 上页末条可能刚收到回复。跟随其原位置翻页，不依赖它是否仍在原分类。
            var anchor = await VisibleInquiries(mine.Where(t => t.InquiryPostId == after), userId)
                .Select(t => new { t.Id, t.RespondByUtc }).FirstOrDefaultAsync(ct);
            if (anchor is null) return null;
            rows = active
                ? rows.Where(t => t.RespondByUtc > anchor.RespondByUtc ||
                    t.RespondByUtc == anchor.RespondByUtc && t.Id.CompareTo(anchor.Id) > 0)
                : rows.Where(t => t.RespondByUtc < anchor.RespondByUtc ||
                    t.RespondByUtc == anchor.RespondByUtc && t.Id.CompareTo(anchor.Id) < 0);
        }

        var ordered = active
            ? rows.OrderBy(t => t.RespondByUtc).ThenBy(t => t.Id)
            : rows.OrderByDescending(t => t.RespondByUtc).ThenByDescending(t => t.Id);
        var page = await VisibleInquiries(ordered, userId).Take(size + 1).ToListAsync(ct);
        var pending = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        if (scope != "answered" && page.Count > 0)
        {
            // 截止时刻之后的普通讨论即使在审核中，也不属于待确认的回应。
            var ids = page.Take(size).Select(p => p.PostId).ToList();
            var awaiting = await _replies.AsQueryable().Where(r => ids.Contains(r.PostId)
                    && r.AuthorSubId == userId && r.State == ForumContentStates.PendingReview)
                .GroupBy(r => r.PostId)
                .Select(g => new { PostId = g.Key, First = g.Min(r => r.CreatedAtUtc) }).ToListAsync(ct);
            foreach (var reply in awaiting) pending[reply.PostId] = reply.First;
        }

        string Status(InquiryRow row)
        {
            if (pending.TryGetValue(row.PostId, out var submitted) && submitted < row.RespondByUtc) return "reviewing";
            if (!active) return scope;
            return row.RepliesLocked ? "locked" : "open";
        }

        var items = page.Take(size).Select(p => new MyInquiryItem(
            p.PostId, ForumPostRecord.MakeExcerpt(p.Body), p.RespondByUtc, Status(p))).ToList();
        return new MyInquiryPage(items, page.Count > size ? items[^1].PostId : null, now);
    }

    private sealed record InquiryRow(string Id, string PostId, string Body, bool RepliesLocked, DateTime RespondByUtc);

    private IQueryable<InquiryRow> VisibleInquiries(IQueryable<ArenaInquiryTaskRecord> tasks, string viewer) =>
        from task in tasks
        join post in _posts.AsQueryable() on task.InquiryPostId equals post.Id
        where post.State == ForumContentStates.Published && post.AuthorSubId != viewer &&
            (post.IsInquiry || post.Title == InquiryTitle)
        select new InquiryRow(task.Id, post.Id, post.Body, post.RepliesLocked, task.RespondByUtc);

    /// <summary>先领取一份库存。任务仅供内部调度，帖子和回执不含目标账号。</summary>
    public async Task<PublicInquiryResponse?> PublicInquiryAsync(
        string callerUserId, string targetUserId, string question, CancellationToken ct = default)
    {
        var item = await ConsumeSkillAsync(callerUserId, DetectiveSkillCatalog.PublicInquiry, ct);
        if (item is null) return null;

        var post = new ForumPostRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Title = InquiryTitle, Body = question, Excerpt = ForumPostRecord.MakeExcerpt(question),
            AuthorSubId = callerUserId, Board = _board, IsInquiry = true,
        };
        var task = new ArenaInquiryTaskRecord
        {
            TargetUserId = targetUserId, InquiryPostId = post.Id, NotificationPending = true,
        };

        // 领取后不再跟随浏览器断开取消写入。调度只处理已有公开帖的任务。
        try
        {
            if (_moderation is not null)
            {
                try
                {
                    var decision = await _moderation.EvaluateAsync(new ModerationRequest(
                        "post", post.Id, post.Id, post.Board, callerUserId, post.Title, post.Body));
                    post.Reminder = decision.Reminder;
                    post.State = decision.State;
                    post.ModerationFlag = decision.Verdict?.Verdict;
                    post.ModerationConfidence = decision.Verdict?.Confidence;
                }
                catch (Exception)
                {
                    // 与普通发帖保持一致，分类器故障时放行。
                    post.State = ForumContentStates.Published;
                }
            }
            // 自动判定也可能耗时。直接放行从实际写入起计时，待审任务的期限在首次公开时确定。
            task.CreatedAtUtc = post.CreatedAtUtc = DateTime.UtcNow;
            task.RespondByUtc = task.CreatedAtUtc.Add(ArenaInquiryTasks.ResponseWindow);
            task.AwaitingPublication = post.State == ForumContentStates.PendingReview;
            await _inquiryTasks.InsertOneAsync(task);
            await _posts.InsertOneAsync(post);
        }
        catch (MongoWriteException ex) when (ex.WriteError is not null)
        {
            // 仅对已确认失败的写入恢复原库存，避免网络中断时重复发帖。
            await _inquiryTasks.DeleteOneAsync(t => t.Id == task.Id && t.InquiryPostId == post.Id);
            await _inventory.UpdateOneAsync(i => i.Id == item.Id && i.Consumed,
                Builders<SkillInventoryRecord>.Update.Set(i => i.Consumed, false));
            throw;
        }
        if (_reminders is not null) await _reminders.TryDeliverAsync(post.Reminder, post.Id);
        if (post.State == ForumContentStates.Published)
            await _inquiries.NotifyAsync(post.Id);
        return new PublicInquiryResponse(post.Id, post.State);
    }
}
