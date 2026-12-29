using JIssWeb.Infrastructure;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public partial class ArenaRevealPipelineTests
{
    private const string RecoveryWeek = "2024-12-16";
    private const string RecoveryTarget = "pending-agent";
    private IMongoCollection<ArenaRevealJobRecord> Jobs => Db().GetCollection<ArenaRevealJobRecord>(ArenaMongoSetup.RevealJobsCollectionName);
    private IMongoCollection<InAppNotificationRecord> Notices => Db().GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);
    private IMongoCollection<ForumPostRecord> Posts => Db().GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
    private IMongoCollection<ArenaPointsEventRecord> Events => Db().GetCollection<ArenaPointsEventRecord>(ArenaMongoSetup.PointsEventsCollectionName);
    private IMongoCollection<AgentPersonaRecord> Personas => Db().GetCollection<AgentPersonaRecord>(AgentMongoSetup.PersonasCollectionName);

    private async Task SetUpRecoveryAsync()
    {
        await _fx.ClearAsync();
        SeedPersona(RecoveryTarget);
        SeedTally(RecoveryWeek, RecoveryTarget, 3);
        SeedAccusations(RecoveryWeek, RecoveryTarget, "one", "two", "three");
        // 此夹具只创建了竞技场索引。按实际论坛配置建立事件通知唯一键。
        await Notices.Indexes.CreateOneAsync(new CreateIndexModel<InAppNotificationRecord>(
            Builders<InAppNotificationRecord>.IndexKeys.Ascending(n => n.EventId),
            new CreateIndexOptions<InAppNotificationRecord>
            {
                Name = "uniq_eventId", Unique = true,
                PartialFilterExpression = Builders<InAppNotificationRecord>.Filter.Exists(n => n.EventId),
            }));
    }

    private async Task InterruptAsync(string collection, BsonDocument rule, ArenaRevealService? service = null)
    {
        Task Validate(BsonDocument validator) => Db().RunCommandAsync<BsonDocument>(
            new BsonDocument { { "collMod", collection }, { "validator", validator } });
        await Validate(rule);
        try
        {
            Assert.Equal(RevealOutcome.Skipped, await (service ?? CreateService()).RevealWeekAsync(RecoveryWeek));
        }
        finally
        {
            await Validate(new BsonDocument());
        }
    }

    [Fact]
    public async Task Failed_publication_does_not_disclose_identity_and_concurrent_retries_release_the_same_post_once()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ArenaMongoSetup.RevealJobsCollectionName, new BsonDocument("State", new BsonDocument("$ne", "completed")));
        var job = await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync();
        Assert.Equal("revealing", job.State);
        Assert.Null(job.PublishedAtUtc);
        Assert.Equal(AgentPersonaState.Active, (await Personas.Find(a => a.AgentUserId == RecoveryTarget).SingleAsync()).State);
        var pending = await Posts.Find(p => p.State == "arena_pending").SingleAsync();
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.BatchId == job.Id && n.ReleasedAtUtc == null));
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.WeekId == RecoveryWeek));
        SeedAccusations(RecoveryWeek, RecoveryTarget, "not-in-the-original-plan");

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            CreateService(new StubConfessionGenerator("重复自白")).RevealWeekAsync(RecoveryWeek)));
        Assert.Single(outcomes, o => o == RevealOutcome.Processed);
        var published = await Posts.Find(p => p.AuthorSubId == RecoveryTarget).SingleAsync();
        Assert.Equal(pending.Id, published.Id);
        Assert.Equal(pending.Body, published.Body);
        Assert.Equal("published", published.State);
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.PostId == pending.Id && n.ReleasedAtUtc != null));
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.WeekId == RecoveryWeek));
        Assert.Equal(AgentPersonaState.Eliminated, (await Personas.Find(a => a.AgentUserId == RecoveryTarget).SingleAsync()).State);
        Assert.Equal("completed", (await Jobs.Find(j => j.Id == job.Id).SingleAsync()).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Archived_or_missing_target_keeps_the_reserved_confession_and_rewards_private(bool delete)
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ArenaMongoSetup.RevealJobsCollectionName, new BsonDocument("State", new BsonDocument("$ne", "completed")));
        var original = await Personas.Find(p => p.AgentUserId == RecoveryTarget).SingleAsync();
        if (delete) await Personas.DeleteOneAsync(p => p.Id == original.Id);
        else await Personas.UpdateOneAsync(p => p.Id == original.Id,
            Builders<AgentPersonaRecord>.Update.Set(p => p.State, AgentPersonaState.Archived));
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Equal("arena_pending", (await Posts.Find(p => p.AuthorSubId == RecoveryTarget).SingleAsync()).State);
        Assert.NotNull((await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync()).Deliveries);
        Assert.False(await Notices.Find(n => n.ReleasedAtUtc != null).AnyAsync());
        await Personas.ReplaceOneAsync(p => p.Id == original.Id, original, new ReplaceOptions { IsUpsert = true });
        Assert.Equal(RevealOutcome.Processed, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.ReleasedAtUtc != null));
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.WeekId == RecoveryWeek));
    }

    [Fact]
    public async Task Interrupted_notification_insert_resumes_with_original_recipients_including_the_missing_recipient()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ForumMongoSetup.NotificationsCollectionName,
            new BsonDocument("RecipientSubId", new BsonDocument("$ne", "two")));
        var post = await Posts.Find(p => p.State == "arena_pending").SingleAsync();
        var original = await Events.Find(e => e.UserId == "two").SingleAsync();
        var claims = Db().GetCollection<ArenaAccusationRecord>(ArenaMongoSetup.AccusationsCollectionName);
        await claims.DeleteOneAsync(c => c.AccuserId == "two");
        SeedAccusations(RecoveryWeek, RecoveryTarget, "four");

        Assert.Equal(RevealOutcome.Processed, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.WeekId == RecoveryWeek));
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.PostId == post.Id && n.ReleasedAtUtc != null));
        var reward = await Notices.Find(n => n.RecipientSubId == "two").SingleAsync();
        Assert.Equal(original.EventId, reward.EventId);
        Assert.Equal(post.Id, (await Posts.Find(p => p.AuthorSubId == RecoveryTarget).SingleAsync()).Id);
        Assert.False(await Events.Find(e => e.UserId == "four").AnyAsync());
        Assert.True(await claims.Find(c => c.AccuserId == "four" && c.Status == "pending").AnyAsync());
    }

    [Fact]
    public async Task After_completion_retry_only_finishes_pending_deliveries_and_keeps_original_release_times()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ForumMongoSetup.NotificationsCollectionName,
            new BsonDocument("ReleasedAtUtc", new BsonDocument("$exists", false)));
        var before = await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync();
        Assert.Equal("completed", before.State);
        Assert.NotNull(before.PublishedAtUtc);
        var released = before.PublishedAtUtc!.Value.AddSeconds(1);
        await Notices.UpdateOneAsync(n => n.RecipientSubId == "one", Builders<InAppNotificationRecord>.Update
            .Set(n => n.ReleasedAtUtc, released).Set(n => n.ReadAtUtc, released));

        Assert.Equal(RevealOutcome.Processed, await CreateService().RevealWeekAsync(RecoveryWeek));
        var after = await Jobs.Find(j => j.Id == before.Id).SingleAsync();
        Assert.Equal(before.PublishedAtUtc, after.PublishedAtUtc);
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.ReleasedAtUtc != null));
        var read = await Notices.Find(n => n.RecipientSubId == "one").SingleAsync();
        Assert.Equal(released, read.ReadAtUtc);
        Assert.Equal(released, read.ReleasedAtUtc);
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.WeekId == RecoveryWeek));
        Assert.Equal(1, await Posts.CountDocumentsAsync(p => p.AuthorSubId == RecoveryTarget));
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
    }

    [Fact]
    public async Task Mixed_batch_looks_up_targets_and_accusers_once_and_keeps_each_personal_award()
    {
        await SetUpRecoveryAsync();
        for (var i = 0; i < 5; i++)
        {
            SeedTally(RecoveryWeek, "human" + i, 3);
            SeedAccusations(RecoveryWeek, "human" + i, "one", "two", "three");
        }

        var reads = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var settings = MongoClientSettings.FromConnectionString(_fx.ConnectionString);
        settings.ClusterConfigurator = builder => builder.Subscribe<MongoDB.Driver.Core.Events.CommandStartedEvent>(command =>
        {
            if (command.CommandName is "find" or "aggregate")
                reads.Enqueue(command.Command.GetElement(0).Value.AsString);
        });
        using var client = new MongoClient(settings);
        var service = CreateService(testClient: client);
        Assert.Equal(RevealOutcome.Processed, await service.RevealWeekAsync(RecoveryWeek));
        Assert.Equal(1, reads.Count(c => c == ArenaMongoSetup.AccusationsCollectionName));
        // 一次批量判定，另一次读取唯一需要撰写自白的人设。
        Assert.Equal(2, reads.Count(c => c == AgentMongoSetup.PersonasCollectionName));
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.Type == "accusation_hit"));
        Assert.Equal(15, await Events.CountDocumentsAsync(e => e.Type == "accusation_miss"));
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.ReleasedAtUtc != null));
    }

    [Fact]
    public async Task Mid_batch_retry_keeps_the_original_bounty_and_waits_for_publication_to_issue_badges()
    {
        await SetUpRecoveryAsync();
        var bounty = new Mock<IArenaBountyService>();
        bounty.SetupSequence(b => b.GetBountyAsync(RecoveryTarget, RecoveryWeek, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArenaBountyReward(120, true)).ReturnsAsync(new ArenaBountyReward(55, false));
        var service = CreateService(testBounty: bounty.Object);
        await InterruptAsync(ForumMongoSetup.NotificationsCollectionName,
            new BsonDocument("RecipientSubId", new BsonDocument("$ne", "two")), service);
        bounty.Verify(b => b.RecordHunterBadgeAsync(It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(RevealOutcome.Processed, await service.RevealWeekAsync(RecoveryWeek));
        bounty.Verify(b => b.GetBountyAsync(RecoveryTarget, RecoveryWeek, It.IsAny<CancellationToken>()), Times.Once);
        bounty.Verify(b => b.RecordHunterBadgeAsync(It.IsAny<string>(), RecoveryWeek, 120,
            It.IsAny<CancellationToken>()), Times.Exactly(3));
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.Delta == 120));
        var batch = await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync();
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.OccurredAt == batch.CreatedAtUtc));
    }

    private sealed class PausedGenerator : IArenaConfessionGenerator
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ArenaConfessionGeneration> GenerateAsync(AgentPersonaRecord persona, CancellationToken ct)
        {
            Started.TrySetResult();
            await Continue.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            return new ArenaConfessionGeneration("过期实例的正文", ArenaConfessionGeneration.Llm);
        }
    }

    [Fact]
    public async Task Live_owner_is_not_displaced_but_a_late_generator_cannot_undo_a_completed_takeover()
    {
        await SetUpRecoveryAsync();
        var slow = new PausedGenerator();
        var original = CreateService(slow).RevealWeekAsync(RecoveryWeek);
        try
        {
            await slow.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
            Assert.Empty(await CreateService().PendingWeeksAsync());
            await Jobs.UpdateOneAsync(j => j.WeekKey == RecoveryWeek,
                Builders<ArenaRevealJobRecord>.Update.Set(j => j.LeaseUntilUtc, DateTime.UtcNow.AddSeconds(-1)));
            Assert.Equal(RecoveryWeek, Assert.Single(await CreateService().PendingWeeksAsync()));
            Assert.Equal(RevealOutcome.Processed,
                await CreateService(new StubConfessionGenerator("接手后的正文")).RevealWeekAsync(RecoveryWeek));
        }
        finally
        {
            slow.Continue.TrySetResult();
        }
        Assert.Equal(RevealOutcome.Skipped, await original);
        Assert.Equal("接手后的正文", (await Posts.Find(p => p.AuthorSubId == RecoveryTarget).SingleAsync()).Body);
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.ReleasedAtUtc != null));
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.WeekId == RecoveryWeek));
        Assert.Empty(await CreateService().PendingWeeksAsync());
        var done = await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync();
        Assert.Equal("completed", done.State);
        Assert.Null(done.RunId);
        Assert.Null(done.Deliveries);
        Assert.Null(done.LeaseUntilUtc);
    }

    [Fact]
    public async Task Legacy_revealing_job_recovers_the_post_referenced_by_its_own_notification_only()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ForumMongoSetup.NotificationsCollectionName,
            new BsonDocument("RecipientSubId", new BsonDocument("$ne", "two")));
        var pending = await Posts.Find(p => p.AuthorSubId == RecoveryTarget).SingleAsync();
        var unrelated = new ForumPostRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), AuthorSubId = RecoveryTarget, Title = "不属于本批", Body = "私有", State = "arena_pending",
        };
        await Posts.InsertOneAsync(unrelated);
        await Jobs.UpdateOneAsync(j => j.WeekKey == RecoveryWeek, Builders<ArenaRevealJobRecord>.Update
            .Unset(j => j.Deliveries).Unset(j => j.LeaseUntilUtc).Set(j => j.UpdatedAtUtc, DateTime.UtcNow.AddDays(-1)));
        Assert.Equal(RevealOutcome.Processed, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Equal(pending.Id, (await Posts.Find(p => p.State == "published").SingleAsync()).Id);
        Assert.Equal(unrelated.Id, (await Posts.Find(p => p.State == "arena_pending").SingleAsync()).Id);
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.ReleasedAtUtc != null && n.PostId == pending.Id));
    }

    [Fact]
    public async Task Legacy_missing_confession_cannot_be_replaced_by_a_new_post_on_retry()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ForumMongoSetup.NotificationsCollectionName,
            new BsonDocument("RecipientSubId", new BsonDocument("$ne", "two")));
        await Jobs.UpdateOneAsync(j => j.WeekKey == RecoveryWeek, Builders<ArenaRevealJobRecord>.Update.Unset(j => j.Deliveries));
        await Posts.DeleteOneAsync(p => p.AuthorSubId == RecoveryTarget);
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.False(await Posts.Find(p => p.AuthorSubId == RecoveryTarget).AnyAsync());
        Assert.False(await Notices.Find(n => n.ReleasedAtUtc != null).AnyAsync());
        Assert.Null((await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync()).PublishedAtUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Legacy_completed_batch_uses_only_proven_links_to_finish_delivery(bool wrongRecipient)
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ForumMongoSetup.NotificationsCollectionName,
            new BsonDocument("ReleasedAtUtc", new BsonDocument("$exists", false)));
        var before = await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync();
        await Jobs.UpdateOneAsync(j => j.Id == before.Id, Builders<ArenaRevealJobRecord>.Update
            .Unset(j => j.Deliveries).Unset(j => j.LeaseUntilUtc).Set(j => j.UpdatedAtUtc, DateTime.UtcNow.AddDays(-2)));
        await Posts.UpdateOneAsync(p => p.AuthorSubId == RecoveryTarget, Builders<ForumPostRecord>.Update.Set(p => p.State, "arena_pending"));
        if (wrongRecipient)
            await Notices.UpdateOneAsync(n => n.RecipientSubId == "two", Builders<InAppNotificationRecord>.Update.Set(n => n.RecipientSubId, "stranger"));
        var index = new PublishedArenaWeeks(Db(), DateTime.UtcNow, "2025-01-06");
        Assert.Null(await index.FindAsync(RecoveryWeek, default));
        Assert.Empty(await index.AvailableAsync([RecoveryWeek], default));
        var result = await CreateService().RevealWeekAsync(RecoveryWeek);
        Assert.Equal(wrongRecipient ? RevealOutcome.Skipped : RevealOutcome.Processed, result);
        var after = new PublishedArenaWeeks(Db(), DateTime.UtcNow, "2025-01-06");
        Assert.Equal(!wrongRecipient, await after.FindAsync(RecoveryWeek, default) is not null);
        Assert.Equal(wrongRecipient ? 0 : 3, await Notices.CountDocumentsAsync(n => n.ReleasedAtUtc != null));
        Assert.Equal(wrongRecipient ? "arena_pending" : "published", (await Posts.Find(p => p.AuthorSubId == RecoveryTarget).SingleAsync()).State);
        Assert.Equal(before.PublishedAtUtc, (await Jobs.Find(j => j.Id == before.Id).SingleAsync()).PublishedAtUtc);
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.WeekId == RecoveryWeek));
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
    }

    [Theory]
    [InlineData("delivered")]
    [InlineData("private")]
    [InlineData("pending")]
    [InlineData("empty")]
    public async Task Recovery_only_certifies_completed_legacy_weeks_without_private_work(string scenario)
    {
        await SetUpRecoveryAsync();
        var service = CreateService();
        Assert.Equal(RevealOutcome.Processed, await service.RevealWeekAsync(RecoveryWeek));
        var job = await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync();
        var published = job.PublishedAtUtc;
        var update = Builders<ArenaRevealJobRecord>.Update.Unset(j => j.DeliveredAtUtc)
            .Set(j => j.UpdatedAtUtc, DateTime.UtcNow.AddDays(-2));
        if (scenario == "private")
            await Posts.UpdateOneAsync(p => p.AuthorSubId == RecoveryTarget,
                Builders<ForumPostRecord>.Update.Set(p => p.State, "arena_pending"));
        if (scenario == "pending")
            await Notices.UpdateOneAsync(n => n.BatchId == job.Id,
                Builders<InAppNotificationRecord>.Update.Unset(n => n.ReleasedAtUtc));
        if (scenario == "empty")
            update = update.Set(j => j.ConfessionPostIds, new List<string>());
        await Jobs.UpdateOneAsync(j => j.Id == job.Id, update);
        var pending = await service.PendingWeeksAsync();
        var after = await Jobs.Find(j => j.Id == job.Id).SingleAsync();
        Assert.Equal(scenario is "delivered" or "empty", after.DeliveredAtUtc.HasValue);
        Assert.Equal(published, after.PublishedAtUtc);
        Assert.Equal(scenario == "pending", pending.Contains(RecoveryWeek));
        if (scenario == "pending")
        {
            Assert.Equal(RevealOutcome.Processed, await service.RevealWeekAsync(RecoveryWeek));
            Assert.NotNull((await Jobs.Find(j => j.Id == job.Id).SingleAsync()).DeliveredAtUtc);
        }
        if (scenario == "private") Assert.Equal("arena_pending",
            (await Posts.Find(p => p.AuthorSubId == RecoveryTarget).SingleAsync()).State);
    }

    [Fact]
    public async Task Unlinked_private_post_and_a_missing_original_plan_are_not_authority_to_publish()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ForumMongoSetup.NotificationsCollectionName,
            new BsonDocument("RecipientSubId", new BsonDocument("$ne", "one")));
        await Jobs.UpdateOneAsync(j => j.WeekKey == RecoveryWeek, Builders<ArenaRevealJobRecord>.Update.Unset(j => j.Deliveries));
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        await Db().GetCollection<ArenaSettlementPlanRecord>(ArenaMongoSetup.SettlementPlansCollectionName)
            .DeleteOneAsync(p => p.WeekKey == RecoveryWeek);
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.False(await Notices.Find(n => n.ReleasedAtUtc != null).AnyAsync());
        Assert.Equal("arena_pending", (await Posts.Find(p => p.AuthorSubId == RecoveryTarget).SingleAsync()).State);
        Assert.Null((await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync()).PublishedAtUtc);
    }

    [Fact]
    public async Task Scheduler_recovers_started_work_only_when_enabled_even_without_starting_new_missed_weeks()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ArenaMongoSetup.RevealJobsCollectionName, new BsonDocument("State", new BsonDocument("$ne", "completed")));
        var recovered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rotation = new Mock<IAgentRotationService>();
        rotation.Setup(s => s.EnsureAfterRevealAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((key, _) => recovered.TrySetResult(key))
            .ReturnsAsync((AgentRotationRunRecord?)null);
        using var services = new ServiceCollection()
            .AddSingleton(rotation.Object)
            .AddScoped<IArenaRevealService>(_ => CreateService())
            .BuildServiceProvider();
        ArenaRevealBackgroundService Scheduler(bool enabled) => new(services.GetRequiredService<IServiceScopeFactory>(),
            new OptionsStub<ArenaRevealOptions>(new() { Enabled = enabled, CatchUpEnabled = false }),
            NullLogger<ArenaRevealBackgroundService>.Instance);
        using (var disabled = Scheduler(false))
        {
            await disabled.StartAsync(default);
            await disabled.StopAsync(default);
            Assert.False(recovered.Task.IsCompleted);
        }
        using (var enabled = Scheduler(true))
        {
            await enabled.StartAsync(default);
            Assert.Equal(RecoveryWeek, await recovered.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            await enabled.StopAsync(default);
        }
        Assert.Empty(await CreateService().PendingWeeksAsync());
        Assert.Equal(1, await Jobs.CountDocumentsAsync(FilterDefinition<ArenaRevealJobRecord>.Empty));
        rotation.Verify(s => s.EnsureAfterRevealAsync(RecoveryWeek, It.IsAny<CancellationToken>()), Times.Once);
    }
}
