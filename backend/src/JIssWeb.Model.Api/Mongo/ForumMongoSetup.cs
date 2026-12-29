using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Mongo;

public static class ForumMongoSetup
{
    private static readonly object BsonRegistrationLock = new();

    public const string PostsCollectionName = "forum_posts";
    public const string RepliesCollectionName = "forum_replies";
    public const string NotificationsCollectionName = "forum_in_app_notifications";
    public const string LikesCollectionName = "forum_post_likes";
    public const string FavoritesCollectionName = "forum_post_favorites";
    public const string AnnouncementsCollectionName = "forum_announcements";
    public const string ModerationAuditCollectionName = "forum_moderation_audit";
    public const string ReportsCollectionName = "forum_reports";
    public const string ReportEvidenceSnapshotsCollectionName = "forum_report_evidence_snapshots";
    public const string TagsCollectionName = "forum_tags";
    public const string ModerationQueueCollectionName = "forum_moderation_queue";
    public const string ContentHashesCollectionName = "forum_content_hashes";
    public const string ModerationDailyCallsCollectionName = "forum_moderation_daily_calls";
    public const string BlockedWordsCollectionName = "forum_blocked_words";
    public const string MigrationsCollectionName = "forum_migrations";

    private static readonly Lazy<(string Title, string AuthorSubId)> PostSearchBsonFields = new(() =>
    {
        lock (BsonRegistrationLock)
        {
            if (!BsonClassMap.IsClassMapRegistered(typeof(ForumPostRecord)))
                BsonClassMap.RegisterClassMap<ForumPostRecord>(cm => cm.AutoMap());
        }
        var map = BsonClassMap.LookupClassMap(typeof(ForumPostRecord));
        return (
            map.GetMemberMap(nameof(ForumPostRecord.Title)).ElementName,
            map.GetMemberMap(nameof(ForumPostRecord.AuthorSubId)).ElementName);
    });

    public static (string Title, string AuthorSubId) GetPostSearchBsonFields() => PostSearchBsonFields.Value;

    public static void EnsureIndexes(IServiceProvider services)
    {
        lock (BsonRegistrationLock)
        {
            if (!BsonClassMap.IsClassMapRegistered(typeof(ForumAnnouncementRecord)))
                BsonClassMap.RegisterClassMap<ForumAnnouncementRecord>(cm => cm.AutoMap());
            if (!BsonClassMap.IsClassMapRegistered(typeof(ForumReportRecord)))
                BsonClassMap.RegisterClassMap<ForumReportRecord>(cm => cm.AutoMap());
            if (!BsonClassMap.IsClassMapRegistered(typeof(ForumReportEvidenceSnapshotRecord)))
                BsonClassMap.RegisterClassMap<ForumReportEvidenceSnapshotRecord>(cm => cm.AutoMap());
        }

        using var scope = services.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IMongoClient>();
        var mongo = scope.ServiceProvider.GetRequiredService<IOptions<MongoSettings>>().Value;
        var db = client.GetDatabase(mongo.DatabaseName);

        var posts = db.GetCollection<ForumPostRecord>(PostsCollectionName);
        posts.Indexes.CreateOne(new CreateIndexModel<ForumPostRecord>(
            Builders<ForumPostRecord>.IndexKeys.Ascending(x => x.Reminder!.Pending),
            new CreateIndexOptions<ForumPostRecord>
            {
                Name = "pending_reminder",
                PartialFilterExpression = Builders<ForumPostRecord>.Filter.Eq(x => x.Reminder!.Pending, true),
            }));
        var created = Builders<ForumPostRecord>.IndexKeys.Descending(x => x.CreatedAtUtc);
        posts.Indexes.CreateOne(new CreateIndexModel<ForumPostRecord>(created));
        var byAuthorPosts = Builders<ForumPostRecord>.IndexKeys.Ascending(x => x.AuthorSubId)
            .Descending(x => x.CreatedAtUtc).Descending(x => x.Id);
        posts.Indexes.CreateOne(new CreateIndexModel<ForumPostRecord>(byAuthorPosts));
        var byTitle = Builders<ForumPostRecord>.IndexKeys.Ascending(x => x.Title);
        posts.Indexes.CreateOne(new CreateIndexModel<ForumPostRecord>(byTitle));
        var featuredIdx = Builders<ForumPostRecord>.IndexKeys.Ascending(x => x.IsFeatured).Descending(x => x.FeaturedAtUtc);
        posts.Indexes.CreateOne(new CreateIndexModel<ForumPostRecord>(featuredIdx));

        var replies = db.GetCollection<ForumReplyRecord>(RepliesCollectionName);
        replies.Indexes.CreateOne(new CreateIndexModel<ForumReplyRecord>(
            Builders<ForumReplyRecord>.IndexKeys.Ascending(x => x.Reminder!.Pending),
            new CreateIndexOptions<ForumReplyRecord>
            {
                Name = "pending_reminder",
                PartialFilterExpression = Builders<ForumReplyRecord>.Filter.Eq(x => x.Reminder!.Pending, true),
            }));
        var replyKeys = Builders<ForumReplyRecord>.IndexKeys.Ascending(x => x.PostId).Ascending(x => x.CreatedAtUtc);
        replies.Indexes.CreateOne(new CreateIndexModel<ForumReplyRecord>(replyKeys));
        var byAuthorReplies = Builders<ForumReplyRecord>.IndexKeys.Ascending(x => x.AuthorSubId)
            .Descending(x => x.CreatedAtUtc).Descending(x => x.Id);
        replies.Indexes.CreateOne(new CreateIndexModel<ForumReplyRecord>(byAuthorReplies));

        var notifications = db.GetCollection<InAppNotificationRecord>(NotificationsCollectionName);
        var byRecipientTime = Builders<InAppNotificationRecord>.IndexKeys.Ascending(x => x.RecipientSubId).Descending(x => x.CreatedAtUtc);
        notifications.Indexes.CreateOne(new CreateIndexModel<InAppNotificationRecord>(byRecipientTime));
        // 按收件人聚合未读分类，避免为徽标扫描本人全部已读历史。
        var notificationKeys = Builders<InAppNotificationRecord>.IndexKeys;
        notifications.Indexes.CreateOne(new CreateIndexModel<InAppNotificationRecord>(
            notificationKeys.Ascending(x => x.RecipientSubId).Ascending(x => x.ReadAtUtc).Ascending(x => x.Type)));
        notifications.Indexes.CreateOne(new CreateIndexModel<InAppNotificationRecord>(notificationKeys.Ascending(n => n.PostId)));
        var reminderOnly = Builders<InAppNotificationRecord>.Filter.Eq(n => n.Type, InAppNotificationTypes.DiscussionReminder);
        notifications.Indexes.CreateOne(new CreateIndexModel<InAppNotificationRecord>(
            notificationKeys.Descending(n => n.CreatedAtUtc).Descending(n => n.Id),
            new CreateIndexOptions<InAppNotificationRecord> { Name = "reminder_created", PartialFilterExpression = reminderOnly }));
        notifications.Indexes.CreateOne(new CreateIndexModel<InAppNotificationRecord>(
            notificationKeys.Ascending(n => n.Reminder!.Status).Descending(n => n.CreatedAtUtc).Descending(n => n.Id),
            new CreateIndexOptions<InAppNotificationRecord> { Name = "reminder_status_created", PartialFilterExpression = reminderOnly }));
        notifications.Indexes.CreateOne(new CreateIndexModel<InAppNotificationRecord>(
            notificationKeys.Ascending(n => n.Reminder!.Board).Descending(n => n.CreatedAtUtc).Descending(n => n.Id),
            new CreateIndexOptions<InAppNotificationRecord> { Name = "reminder_board_created", PartialFilterExpression = reminderOnly }));
        notifications.Indexes.CreateOne(new CreateIndexModel<InAppNotificationRecord>(
            notificationKeys.Ascending("Reminder.Decisions.Pending"),
            new CreateIndexOptions<InAppNotificationRecord>
            {
                Name = "pending_reminder_results",
                PartialFilterExpression = Builders<InAppNotificationRecord>.Filter.Eq("Reminder.Decisions.Pending", true),
            }));
        notifications.Indexes.CreateOne(new CreateIndexModel<InAppNotificationRecord>(
            notificationKeys.Ascending(n => n.Reminder!.ReplyId),
            new CreateIndexOptions { Name = "reminder_reply", Sparse = true }));
        var byReplyId = Builders<InAppNotificationRecord>.IndexKeys.Ascending(x => x.ReplyId);
        notifications.Indexes.CreateOne(
            new CreateIndexModel<InAppNotificationRecord>(byReplyId, new CreateIndexOptions { Unique = true, Sparse = true }));
        const string reportIdTypeIndexName = "uniq_reportId_type";
        try { notifications.Indexes.DropOne("ReportId_1"); }
        catch { /* legacy index may be absent */ }
        try { notifications.Indexes.DropOne(reportIdTypeIndexName); }
        catch { /* re-create on startup */ }
        var byReportIdType = Builders<InAppNotificationRecord>.IndexKeys
            .Ascending(x => x.ReportId).Ascending(x => x.Type);
        var reportIdExists = Builders<InAppNotificationRecord>.Filter.Exists(x => x.ReportId);
        notifications.Indexes.CreateOne(
            new CreateIndexModel<InAppNotificationRecord>(
                byReportIdType,
                new CreateIndexOptions<InAppNotificationRecord>
                {
                    Unique = true,
                    Name = reportIdTypeIndexName,
                    PartialFilterExpression = reportIdExists,
                }));

        // 图灵场揭露 +50 通知幂等（D9）：uniq_eventId 唯一索引（仅 EventId 存在时生效）。
        const string eventIdIndexName = "uniq_eventId";
        try { notifications.Indexes.DropOne(eventIdIndexName); }
        catch { /* re-create on startup */ }
        var eventIdExists = Builders<InAppNotificationRecord>.Filter.Exists(x => x.EventId);
        notifications.Indexes.CreateOne(
            new CreateIndexModel<InAppNotificationRecord>(
                Builders<InAppNotificationRecord>.IndexKeys.Ascending(x => x.EventId),
                new CreateIndexOptions<InAppNotificationRecord>
                {
                    Unique = true,
                    Name = eventIdIndexName,
                    PartialFilterExpression = eventIdExists,
                }));
        // 门禁查询（D6）：按批次隐藏未发布通知。BatchId 存在时建索引，避免全表扫。
        var batchIdExists = Builders<InAppNotificationRecord>.Filter.Exists(x => x.BatchId);
        notifications.Indexes.CreateOne(
            new CreateIndexModel<InAppNotificationRecord>(
                Builders<InAppNotificationRecord>.IndexKeys.Ascending(x => x.BatchId),
                new CreateIndexOptions<InAppNotificationRecord>
                {
                    Name = "batchId",
                    PartialFilterExpression = batchIdExists,
                }));

        var likes = db.GetCollection<ForumPostLikeRecord>(LikesCollectionName);
        var likeUnique = Builders<ForumPostLikeRecord>.IndexKeys.Ascending(x => x.PostId).Ascending(x => x.UserSubId);
        likes.Indexes.CreateOne(new CreateIndexModel<ForumPostLikeRecord>(likeUnique, new CreateIndexOptions { Unique = true }));

        var favorites = db.GetCollection<ForumPostFavoriteRecord>(FavoritesCollectionName);
        var favUnique = Builders<ForumPostFavoriteRecord>.IndexKeys.Ascending(x => x.PostId).Ascending(x => x.UserSubId);
        favorites.Indexes.CreateOne(new CreateIndexModel<ForumPostFavoriteRecord>(favUnique, new CreateIndexOptions { Unique = true }));

        var savedByUser = Builders<ForumPostFavoriteRecord>.IndexKeys.Ascending(x => x.UserSubId)
            .Descending(x => x.CreatedAtUtc).Descending(x => x.Id);
        favorites.Indexes.CreateOne(new CreateIndexModel<ForumPostFavoriteRecord>(savedByUser));

        var announcements = db.GetCollection<ForumAnnouncementRecord>(AnnouncementsCollectionName);
        var annList = Builders<ForumAnnouncementRecord>.IndexKeys.Descending(x => x.Pinned).Descending(x => x.PublishedAtUtc);
        announcements.Indexes.CreateOne(new CreateIndexModel<ForumAnnouncementRecord>(annList));

        var moderationAudit = db.GetCollection<ForumModerationAuditRecord>(ModerationAuditCollectionName);
        var auditKeys = Builders<ForumModerationAuditRecord>.IndexKeys
            .Ascending(x => x.TargetType)
            .Ascending(x => x.TargetId)
            .Descending(x => x.OccurredAtUtc);
        moderationAudit.Indexes.CreateOne(new CreateIndexModel<ForumModerationAuditRecord>(auditKeys));
        var auditFeedKeys = Builders<ForumModerationAuditRecord>.IndexKeys
            .Descending(x => x.OccurredAtUtc)
            .Ascending("Metadata.boardId");
        moderationAudit.Indexes.CreateOne(new CreateIndexModel<ForumModerationAuditRecord>(auditFeedKeys));

        var reports = db.GetCollection<ForumReportRecord>(ReportsCollectionName);
        var personalReports = Builders<ForumReportRecord>.IndexKeys.Ascending(x => x.ReporterSub)
            .Descending(x => x.CreatedAtUtc).Descending(x => x.Id);
        reports.Indexes.CreateOne(new CreateIndexModel<ForumReportRecord>(personalReports));
        var reportListKeys = Builders<ForumReportRecord>.IndexKeys.Ascending(x => x.Status).Descending(x => x.CreatedAtUtc);
        reports.Indexes.CreateOne(new CreateIndexModel<ForumReportRecord>(reportListKeys));
        var reportBoardKeys = Builders<ForumReportRecord>.IndexKeys.Ascending(x => x.BoardId).Descending(x => x.CreatedAtUtc);
        reports.Indexes.CreateOne(new CreateIndexModel<ForumReportRecord>(reportBoardKeys));
        var reportDupKeys = Builders<ForumReportRecord>.IndexKeys
            .Ascending(x => x.ReporterSub)
            .Ascending(x => x.TargetType)
            .Ascending(x => x.TargetId);
        var reportDupOpts = new CreateIndexOptions<ForumReportRecord>
        {
            Unique = true,
            Name = "uniq_pending_reporter_target",
            PartialFilterExpression = Builders<ForumReportRecord>.Filter.Eq(r => r.Status, ForumReportStatuses.Pending),
        };
        reports.Indexes.CreateOne(new CreateIndexModel<ForumReportRecord>(reportDupKeys, reportDupOpts));
        var reportsClosedHandled = Builders<ForumReportRecord>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.HandledAtUtc);
        reports.Indexes.CreateOne(new CreateIndexModel<ForumReportRecord>(reportsClosedHandled));

        var evidenceSnapshots = db.GetCollection<ForumReportEvidenceSnapshotRecord>(ReportEvidenceSnapshotsCollectionName);
        var evidenceReportHandled = Builders<ForumReportEvidenceSnapshotRecord>.IndexKeys
            .Ascending(x => x.ReportId)
            .Ascending(x => x.HandledAtUtc);
        evidenceSnapshots.Indexes.CreateOne(new CreateIndexModel<ForumReportEvidenceSnapshotRecord>(
            evidenceReportHandled,
            new CreateIndexOptions<ForumReportEvidenceSnapshotRecord>
            {
                Unique = true,
                Name = "uniq_report_handled",
            }));
        var evidenceHandledPurge = Builders<ForumReportEvidenceSnapshotRecord>.IndexKeys.Ascending(x => x.HandledAtUtc);
        evidenceSnapshots.Indexes.CreateOne(new CreateIndexModel<ForumReportEvidenceSnapshotRecord>(
            evidenceHandledPurge,
            new CreateIndexOptions { Name = "handled_at_purge" }));

        lock (BsonRegistrationLock)
        {
            if (!BsonClassMap.IsClassMapRegistered(typeof(ForumTagRecord)))
                BsonClassMap.RegisterClassMap<ForumTagRecord>(cm => cm.AutoMap());
        }

        var tags = db.GetCollection<ForumTagRecord>(TagsCollectionName);
        var tagSlugUnique = Builders<ForumTagRecord>.IndexKeys.Ascending(x => x.Slug);
        tags.Indexes.CreateOne(new CreateIndexModel<ForumTagRecord>(tagSlugUnique, new CreateIndexOptions { Unique = true, Name = "uniq_slug" }));
        var tagStatusUseCount = Builders<ForumTagRecord>.IndexKeys.Ascending(x => x.Status).Descending(x => x.UseCount);
        tags.Indexes.CreateOne(new CreateIndexModel<ForumTagRecord>(tagStatusUseCount, new CreateIndexOptions { Name = "status_usecount" }));
        var tagNameText = Builders<ForumTagRecord>.IndexKeys.Ascending(x => x.Name);
        tags.Indexes.CreateOne(new CreateIndexModel<ForumTagRecord>(tagNameText, new CreateIndexOptions { Name = "name_asc" }));

        // 屏蔽词运营注册表（#29）：规范化 word 唯一索引。
        var blockedWords = db.GetCollection<ForumBlockedWordRecord>(BlockedWordsCollectionName);
        blockedWords.Indexes.CreateOne(new CreateIndexModel<ForumBlockedWordRecord>(
            Builders<ForumBlockedWordRecord>.IndexKeys.Ascending(x => x.Word),
            new CreateIndexOptions { Unique = true, Name = "uniq_blocked_word" }));

        var stateCreated = Builders<ForumPostRecord>.IndexKeys.Ascending(x => x.State).Descending(x => x.CreatedAtUtc);
        posts.Indexes.CreateOne(new CreateIndexModel<ForumPostRecord>(stateCreated, new CreateIndexOptions { Name = "state_created" }));
        // Board-scoped feeds can count from the index and rank only matching published posts.
        var boardState = Builders<ForumPostRecord>.IndexKeys.Ascending(x => x.Board).Ascending(x => x.State);
        posts.Indexes.CreateOne(new CreateIndexModel<ForumPostRecord>(boardState, new CreateIndexOptions { Name = "board_state" }));
        var authorState = Builders<ForumPostRecord>.IndexKeys.Ascending(x => x.AuthorSubId).Ascending(x => x.State);
        posts.Indexes.CreateOne(new CreateIndexModel<ForumPostRecord>(authorState, new CreateIndexOptions { Name = "author_state" }));

        var replyStatePost = Builders<ForumReplyRecord>.IndexKeys.Ascending(x => x.State).Ascending(x => x.PostId);
        replies.Indexes.CreateOne(new CreateIndexModel<ForumReplyRecord>(replyStatePost, new CreateIndexOptions { Name = "reply_state_post" }));

        // AI 版主阶段一：复审队列 + 重复内容指纹。
        EnsureModerationIndexes(db);

        AgentMongoSetup.EnsureIndexes(db);
        ArenaMongoSetup.EnsureIndexes(db);
    }

    /// <summary>AI 版主阶段一的集合索引；独立方法便于集成测试在隔离库中复用。</summary>
    public static void EnsureModerationIndexes(IMongoDatabase db)
    {
        var moderationQueue = db.GetCollection<ForumModerationQueueRecord>(ModerationQueueCollectionName);
        var queueUnique = Builders<ForumModerationQueueRecord>.IndexKeys
            .Ascending(x => x.TargetType)
            .Ascending(x => x.TargetId)
            .Ascending(x => x.Source);
        moderationQueue.Indexes.CreateOne(new CreateIndexModel<ForumModerationQueueRecord>(
            queueUnique, new CreateIndexOptions { Unique = true, Name = "uniq_target_source" }));
        var queueStatusCreated = Builders<ForumModerationQueueRecord>.IndexKeys
            .Ascending(x => x.Status)
            .Descending(x => x.CreatedAtUtc);
        moderationQueue.Indexes.CreateOne(new CreateIndexModel<ForumModerationQueueRecord>(
            queueStatusCreated, new CreateIndexOptions { Name = "status_created" }));
        var queueAuthor = Builders<ForumModerationQueueRecord>.IndexKeys
            .Ascending(x => x.AuthorSubId)
            .Descending(x => x.CreatedAtUtc);
        moderationQueue.Indexes.CreateOne(new CreateIndexModel<ForumModerationQueueRecord>(
            queueAuthor, new CreateIndexOptions { Name = "author_created" }));

        var contentHashes = db.GetCollection<ForumContentHashRecord>(ContentHashesCollectionName);
        var hashWindow = Builders<ForumContentHashRecord>.IndexKeys
            .Ascending(x => x.AuthorSubId)
            .Ascending(x => x.Hash)
            .Descending(x => x.CreatedAtUtc);
        contentHashes.Indexes.CreateOne(new CreateIndexModel<ForumContentHashRecord>(
            hashWindow, new CreateIndexOptions { Name = "author_hash_created" }));
        var hashCreated = Builders<ForumContentHashRecord>.IndexKeys.Descending(x => x.CreatedAtUtc);
        contentHashes.Indexes.CreateOne(new CreateIndexModel<ForumContentHashRecord>(
            hashCreated, new CreateIndexOptions { Name = "created_desc" }));

        var dailyCalls = db.GetCollection<ForumModerationDailyCallRecord>(ModerationDailyCallsCollectionName);
        var dailyDay = Builders<ForumModerationDailyCallRecord>.IndexKeys.Ascending(x => x.Day);
        dailyCalls.Indexes.CreateOne(new CreateIndexModel<ForumModerationDailyCallRecord>(
            dailyDay, new CreateIndexOptions { Unique = true, Name = "uniq_day" }));
    }

    public static async Task EnsureStateFieldAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IMongoClient>();
        var mongo = scope.ServiceProvider.GetRequiredService<IOptions<MongoSettings>>().Value;
        var db = client.GetDatabase(mongo.DatabaseName);

        var missingStateFilter = new MongoDB.Bson.BsonDocument("State", new MongoDB.Bson.BsonDocument("$exists", false));
        var setPublished = new MongoDB.Bson.BsonDocument("$set", new MongoDB.Bson.BsonDocument("State", "published"));

        var posts = db.GetCollection<MongoDB.Bson.BsonDocument>(PostsCollectionName);
        await posts.UpdateManyAsync(missingStateFilter, setPublished);

        var replies = db.GetCollection<MongoDB.Bson.BsonDocument>(RepliesCollectionName);
        await replies.UpdateManyAsync(missingStateFilter, setPublished);
    }

    // 官方初始标签：name → (slug, 可选说明)
    private static readonly (string Name, string Slug, string? Description)[] InitialTags =
    [
        ("问答",    "问答",    "提问与解答"),
        ("分享",    "分享",    "经验、资源与心得分享"),
        ("讨论",    "讨论",    "话题讨论与观点交流"),
        ("求助",    "求助",    "遇到问题？来这里求助"),
        ("公告",    "公告",    "官方公告与重要通知"),
        ("活动",    "活动",    "社区活动与赛事"),
        ("资源",    "资源",    "学习资源、工具与推荐"),
        ("教程",    "教程",    "入门教程与实战指南"),
        ("技术",    "技术",    "技术话题"),
        ("前端",    "前端",    "前端开发相关"),
        ("后端",    "后端",    "后端开发相关"),
        ("移动开发", "移动开发", "iOS / Android / 跨端"),
        ("开源",    "开源",    "开源项目与贡献"),
        ("工具",    "工具",    "效率工具与开发环境"),
        ("职场",    "职场",    "求职、晋升、职业发展"),
        ("新手",    "新手",    "新人友好，欢迎提问"),
        ("项目展示", "项目展示", "展示你的作品与项目"),
        ("反馈",    "反馈",    "对本社区的建议与反馈"),
    ];

    public static async Task SeedInitialTagsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IMongoClient>();
        var mongo = scope.ServiceProvider.GetRequiredService<IOptions<MongoSettings>>().Value;
        var db = client.GetDatabase(mongo.DatabaseName);
        var tags = db.GetCollection<ForumTagRecord>(TagsCollectionName);

        // 若集合已有数据则跳过，避免重复 seed
        if (await tags.CountDocumentsAsync(FilterDefinition<ForumTagRecord>.Empty) > 0)
            return;

        var now = DateTime.UtcNow;
        var records = InitialTags.Select(t => new ForumTagRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Name = t.Name,
            Slug = t.Name.Trim().ToLowerInvariant(),
            Description = t.Description,
            Status = ForumTagStatuses.Active,
            UseCount = 0,
            CreatedAtUtc = now,
            CreatedBySub = "system",
        }).ToList();

        try
        {
            await tags.InsertManyAsync(records);
        }
        catch (Exception ex)
        {
            var loggerFactory = services.GetService<ILoggerFactory>();
            loggerFactory?.CreateLogger(nameof(ForumMongoSetup))
                .LogWarning(ex, "初始标签 seed 失败，已跳过（可在下次启动时重试）");
        }
    }

    /// <summary>
    /// #29 静态屏蔽词一次性迁移：逐词 $setOnInsert，全部成功后才写迁移 marker；
    /// 失败会阻止启动并在下次重试，运营已有记录/停用状态不被覆盖，删除后也不会被重启复活。
    /// </summary>
    public static async Task SeedBlockedWordsFromConfigAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var opts = scope.ServiceProvider.GetRequiredService<IOptions<ForumBlockedWordsOptions>>().Value;
        if (!opts.UseRegistry || opts.Words is null || opts.Words.Count == 0)
            return;

        var words = opts.Words
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Select(w => w.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (words.Count == 0)
            return;

        var client = scope.ServiceProvider.GetRequiredService<IMongoClient>();
        var mongo = scope.ServiceProvider.GetRequiredService<IOptions<MongoSettings>>().Value;
        var db = client.GetDatabase(mongo.DatabaseName);
        const string markerId = "blocked_words_static_seed_v1";
        var migrations = db.GetCollection<BsonDocument>(MigrationsCollectionName);
        if (await migrations.Find(x => x["_id"] == markerId).AnyAsync())
            return;

        var col = db.GetCollection<ForumBlockedWordRecord>(BlockedWordsCollectionName);
        var now = DateTime.UtcNow;
        foreach (var word in words)
        {
            var update = Builders<ForumBlockedWordRecord>.Update
                .SetOnInsert(x => x.Id, ObjectId.GenerateNewId().ToString())
                .SetOnInsert(x => x.Word, word)
                .SetOnInsert(x => x.CreatedBy, "config-seed")
                .SetOnInsert(x => x.CreatedAtUtc, now)
                .SetOnInsert(x => x.IsEnabled, true);
            try
            {
                await col.UpdateOneAsync(
                    Builders<ForumBlockedWordRecord>.Filter.Eq(x => x.Word, word),
                    update,
                    new UpdateOptions { IsUpsert = true });
            }
            catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                // 多实例同时首次启动：另一实例已插入同一个词；继续核对其余词后写 marker。
            }
        }

        try
        {
            await migrations.InsertOneAsync(new BsonDocument
            {
                ["_id"] = markerId,
                ["completedAtUtc"] = now,
                ["wordCount"] = words.Count,
            });
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // 另一实例已成功完成并写入 marker。
        }
    }
}
