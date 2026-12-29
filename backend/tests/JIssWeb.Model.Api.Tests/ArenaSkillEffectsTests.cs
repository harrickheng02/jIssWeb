using JIssWeb.Common;
using JIssWeb.Model.Api.Models;
using MongoDB.Driver;
using Xunit;

namespace JIssWeb.Model.Api.Tests;

[Collection("ArenaSkills")]
public class ArenaSkillEffectsTests(ArenaSkillsIntegrationFixture fx)
{
    private IMongoCollection<SkillInventoryRecord> Inventory()
        => fx.GetDatabase().GetCollection<SkillInventoryRecord>("user_skill_inventory");

    private async Task SeedInventoryAsync(string userId, string skillId, bool consumed = false)
    {
        await Inventory().InsertOneAsync(new SkillInventoryRecord { UserId = userId, SkillId = skillId, Consumed = consumed });
    }

    [Fact]
    public async Task HasUnconsumedSkill_true_when_unconsumed_record_present()
    {
        await fx.ClearAsync();
        await SeedInventoryAsync("u1", DetectiveSkillCatalog.BehaviorScan);
        var svc = fx.CreateService();
        Assert.True(await svc.HasUnconsumedSkillAsync("u1", DetectiveSkillCatalog.BehaviorScan));
    }

    [Fact]
    public async Task HasUnconsumedSkill_false_when_consumed_or_absent()
    {
        await fx.ClearAsync();
        await SeedInventoryAsync("u1", DetectiveSkillCatalog.BehaviorScan, consumed: true);
        var svc = fx.CreateService();
        Assert.False(await svc.HasUnconsumedSkillAsync("u1", DetectiveSkillCatalog.BehaviorScan));
        Assert.False(await svc.HasUnconsumedSkillAsync("u2", DetectiveSkillCatalog.BehaviorScan));
    }

    [Fact]
    public async Task ConsumeSkill_marks_one_record_consumed()
    {
        await fx.ClearAsync();
        await SeedInventoryAsync("u1", DetectiveSkillCatalog.PublicInquiry);
        var svc = fx.CreateService();
        await svc.ConsumeSkillAsync("u1", DetectiveSkillCatalog.PublicInquiry);

        var after = await Inventory().Find(Builders<SkillInventoryRecord>.Filter.Eq(x => x.UserId, "u1")).FirstAsync();
        Assert.True(after.Consumed);
        Assert.False(await svc.HasUnconsumedSkillAsync("u1", DetectiveSkillCatalog.PublicInquiry));
    }

    [Fact]
    public async Task BehaviorScan_aggregates_recent_published_content_into_word_cloud()
    {
        await fx.ClearAsync();
        var posts = fx.GetDatabase().GetCollection<ForumPostRecord>(JIssWeb.Model.Api.Mongo.ForumMongoSetup.PostsCollectionName);
        var replies = fx.GetDatabase().GetCollection<ForumReplyRecord>(JIssWeb.Model.Api.Mongo.ForumMongoSetup.RepliesCollectionName);
        var now = DateTime.UtcNow;
        await posts.InsertOneAsync(new ForumPostRecord
        {
            Id = "p1",
            Title = "alpha beta alpha",
            Body = "gamma alpha",
            AuthorSubId = "target",
            State = "published",
            CreatedAtUtc = now.AddDays(-1),
        });
        await replies.InsertOneAsync(new ForumReplyRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            PostId = "p1",
            Body = "beta alpha",
            AuthorSubId = "target",
            State = "published",
            CreatedAtUtc = now.AddDays(-2),
        });

        var cloud = await fx.CreateService().BehaviorScanAsync("target");
        var alpha = cloud.FirstOrDefault(x => x.Word == "alpha");
        Assert.NotNull(alpha);
        Assert.Equal(4, alpha!.Count); // 标题2 + 正文1 + 回复1
        var beta = cloud.FirstOrDefault(x => x.Word == "beta");
        Assert.NotNull(beta);
        Assert.Equal(2, beta!.Count);
    }

    [Fact]
    public async Task Scan_ignores_missing_deleted_draft_and_pending_parents_but_keeps_other_public_threads()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var posts = db.GetCollection<ForumPostRecord>("forum_posts");
        var replies = db.GetCollection<ForumReplyRecord>("forum_replies");
        foreach (var state in new[] { "missing", "deleted", "draft", "pending_review", "published" })
        {
            if (state != "missing")
                await posts.InsertOneAsync(new ForumPostRecord
                {
                    Id = state, State = state, AuthorSubId = "another", CreatedAtUtc = DateTime.UtcNow.AddMonths(-1),
                });
            await replies.InsertOneAsync(new ForumReplyRecord
            {
                Id = state + "-reply", PostId = state, Body = state == "published" ? "publicword" : "privateword",
                AuthorSubId = "target", State = "published", CreatedAtUtc = DateTime.UtcNow,
            });
        }
        var word = Assert.Single(await fx.CreateService().BehaviorScanAsync("target"));
        Assert.Equal("publicword", word.Word);
    }

    [Fact]
    public async Task BehaviorScanHonorsTheReleaseOfAReplyParent()
    {
        await fx.ClearAsync();
        var posts = fx.GetDatabase().GetCollection<ForumPostRecord>(JIssWeb.Model.Api.Mongo.ForumMongoSetup.PostsCollectionName);
        var replies = fx.GetDatabase().GetCollection<ForumReplyRecord>(JIssWeb.Model.Api.Mongo.ForumMongoSetup.RepliesCollectionName);
        const string id = "private-parent";
        await posts.InsertOneAsync(new ForumPostRecord
        {
            Id = id, AuthorSubId = "other", State = "arena_pending", CreatedAtUtc = DateTime.UtcNow,
        });
        await replies.InsertOneAsync(new ForumReplyRecord
        {
            Id = "private-reply", PostId = id, Body = "secretword secretword",
            AuthorSubId = "target", State = "published", CreatedAtUtc = DateTime.UtcNow,
        });

        var service = fx.CreateService();
        Assert.DoesNotContain(await service.BehaviorScanAsync("target"), x => x.Word == "secretword");
        await posts.UpdateOneAsync(x => x.Id == id, Builders<ForumPostRecord>.Update.Set(x => x.State, "published"));
        Assert.Contains(await service.BehaviorScanAsync("target"), x => x.Word == "secretword" && x.Count == 2);
    }

    [Fact]
    public async Task Scan_counts_chinese_terms_across_posts_and_replies_and_filters_noise_and_identifiers()
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        const string target = "675870a85bbeea94ce1949b0";
        var now = DateTime.UtcNow;
        await db.GetCollection<ForumPostRecord>("forum_posts").InsertOneAsync(new ForumPostRecord
        {
            Id = "discussion", State = "published", AuthorSubId = target, CreatedAtUtc = now,
            Title = "读者提交的第一条回复", Body = $"读者讨论开源软件，开源社区分享软件。Vue3 vue3 12345678 {target}",
        });
        await db.GetCollection<ForumReplyRecord>("forum_replies").InsertOneAsync(new ForumReplyRecord
        {
            Id = "answer", PostId = "discussion", AuthorSubId = target, State = "published", CreatedAtUtc = now,
            Body = "开源社区的读者，讨论心得！",
        });

        var cloud = await fx.CreateService().BehaviorScanAsync(target);
        Assert.Contains(cloud, w => w.Word == "读者" && w.Count == 3);
        Assert.Contains(cloud, w => w.Word == "开源" && w.Count == 3);
        Assert.Contains(cloud, w => w.Word == "社区" && w.Count == 2);
        Assert.Contains(cloud, w => w.Word == "vue3" && w.Count == 2);
        Assert.DoesNotContain(cloud, w => w.Word.Length == 1 || w.Word == target || w.Word == "12345678");
        Assert.Equal(cloud.OrderByDescending(w => w.Count).ThenBy(w => w.Word, StringComparer.Ordinal), cloud);
    }

    [Fact]
    public async Task BehaviorScan_excludes_content_older_than_7_days()
    {
        await fx.ClearAsync();
        var posts = fx.GetDatabase().GetCollection<ForumPostRecord>(JIssWeb.Model.Api.Mongo.ForumMongoSetup.PostsCollectionName);
        await posts.InsertOneAsync(new ForumPostRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Title = "oldword",
            Body = "",
            AuthorSubId = "target",
            State = "published",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-10),
        });
        var cloud = await fx.CreateService().BehaviorScanAsync("target");
        Assert.DoesNotContain(cloud, x => x.Word == "oldword");
    }

    [Fact]
    public async Task BehaviorScan_excludes_unpublished_content()
    {
        await fx.ClearAsync();
        var posts = fx.GetDatabase().GetCollection<ForumPostRecord>(JIssWeb.Model.Api.Mongo.ForumMongoSetup.PostsCollectionName);
        await posts.InsertOneAsync(new ForumPostRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Title = "hiddenword",
            Body = "",
            AuthorSubId = "target",
            State = "draft",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
        });
        var cloud = await fx.CreateService().BehaviorScanAsync("target");
        Assert.DoesNotContain(cloud, x => x.Word == "hiddenword");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Confirmed_post_write_rejection_restores_the_exact_inventory_and_removes_the_task(bool legacy)
    {
        await fx.ClearAsync();
        var db = fx.GetDatabase();
        var posts = db.GetCollection<ForumPostRecord>("forum_posts");
        var tasks = db.GetCollection<ArenaInquiryTaskRecord>("arena_inquiry_tasks");
        var caller = new SkillInventoryRecord { UserId = "caller", SkillId = DetectiveSkillCatalog.PublicInquiry };
        if (legacy) caller.Id = "old-inventory";
        await Inventory().InsertOneAsync(caller);
        await SeedInventoryAsync("caller", DetectiveSkillCatalog.PublicInquiry, consumed: true);
        await posts.InsertOneAsync(new ForumPostRecord { Id = "existing", Title = "公开质询" });
        var index = await posts.Indexes.CreateOneAsync(new CreateIndexModel<ForumPostRecord>(
            Builders<ForumPostRecord>.IndexKeys.Ascending(p => p.Title), new CreateIndexOptions { Unique = true }));
        try
        {
            await Assert.ThrowsAsync<MongoWriteException>(() =>
                fx.CreateService().PublicInquiryAsync("caller", "recipient", "这条帖子写入失败"));
            var remaining = await Inventory().Find(i => !i.Consumed).SingleAsync();
            Assert.Equal(caller.Id, remaining.Id);
            Assert.False(await tasks.Find(t => t.TargetUserId == "recipient").AnyAsync());
            Assert.Equal(1, await posts.CountDocumentsAsync(FilterDefinition<ForumPostRecord>.Empty));
        }
        finally
        {
            await posts.Indexes.DropOneAsync(index);
        }
    }

    [Fact]
    public async Task PublicInquiry_creates_post_and_task_and_consumes_skill()
    {
        await fx.ClearAsync();
        await SeedInventoryAsync("caller", DetectiveSkillCatalog.PublicInquiry);
        var svc = fx.CreateService();
        var postId = (await svc.PublicInquiryAsync("caller", "target", "你是人类还是 AI？"))!.PostId;

        var posts = fx.GetDatabase().GetCollection<ForumPostRecord>(JIssWeb.Model.Api.Mongo.ForumMongoSetup.PostsCollectionName);
        var post = await posts.Find(Builders<ForumPostRecord>.Filter.Eq(x => x.Id, postId)).FirstOrDefaultAsync();
        Assert.NotNull(post);
        Assert.Equal("caller", post!.AuthorSubId);
        Assert.Equal("你是人类还是 AI？", post.Body);
        Assert.Equal("published", post.State);

        var tasks = fx.GetDatabase().GetCollection<ArenaInquiryTaskRecord>("arena_inquiry_tasks");
        var task = await tasks.Find(Builders<ArenaInquiryTaskRecord>.Filter.Eq(x => x.InquiryPostId, postId)).FirstOrDefaultAsync();
        Assert.NotNull(task);
        Assert.Equal("target", task!.TargetUserId); // 内部集合，不进响应
        Assert.True(task.RespondByUtc > task.CreatedAtUtc);
        Assert.Equal(TimeSpan.FromHours(24), task.RespondByUtc - task.CreatedAtUtc);

        Assert.False(await svc.HasUnconsumedSkillAsync("caller", DetectiveSkillCatalog.PublicInquiry));
    }
}
