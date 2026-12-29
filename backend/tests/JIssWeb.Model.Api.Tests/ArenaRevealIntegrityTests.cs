using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Moq;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public partial class ArenaRevealPipelineTests
{
    [Fact]
    public async Task Unapproved_template_preserves_the_private_batch_and_its_original_quarter_for_the_next_reveal()
    {
        await SetUpRecoveryAsync();
        SeedTally(RecoveryWeek, "human", 3);
        SeedAccusations(RecoveryWeek, "human", "one", "two", "three");
        var filter = new Mock<IForumBlockedWordFilter>();
        filter.Setup(f => f.Evaluate(It.IsAny<string>(), It.IsAny<string>())).Returns(BlockedWordEvaluation.Reject);
        var service = CreateService(blockedWords: filter.Object);
        var next = ArenaRevealSchedule.ComputeNextRunUtc(DateTimeOffset.UtcNow, 22, "Asia/Shanghai").UtcDateTime;
        Assert.Equal(RevealOutcome.Skipped, await service.RevealWeekAsync(RecoveryWeek));
        var deferred = await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync();
        Assert.Null(deferred.PublishedAtUtc);
        Assert.NotNull(deferred.Deliveries);
        Assert.Null(deferred.RunId);
        Assert.Equal(next, deferred.LeaseUntilUtc);
        Assert.Empty(await service.PendingWeeksAsync());
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.False(await Events.Find(e => e.WeekId == RecoveryWeek).AnyAsync());
        Assert.False(await Notices.Find(n => n.BatchId == deferred.Id).AnyAsync());
        Assert.False(await Posts.Find(p => p.AuthorSubId == RecoveryTarget).AnyAsync());
        var tally = await Db().GetCollection<ArenaTargetTallyRecord>(ArenaMongoSetup.TalliesCollectionName)
            .Find(t => t.TargetUserId == RecoveryTarget).SingleAsync();
        Assert.Equal("pending_reveal", tally.Status);
        Assert.Equal(AgentPersonaState.Active, (await Personas.Find(p => p.AgentUserId == RecoveryTarget).SingleAsync()).State);
        var original = new DateTime(2024, 12, 27, 14, 0, 0, DateTimeKind.Utc);
        await Jobs.UpdateOneAsync(j => j.Id == deferred.Id, Builders<ArenaRevealJobRecord>.Update
            .Set(j => j.CreatedAtUtc, original).Set(j => j.LeaseUntilUtc, original.AddDays(7)));
        Assert.Equal(RevealOutcome.Processed, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Equal(6, await Events.CountDocumentsAsync(e => e.WeekId == RecoveryWeek && e.OccurredAt == original));
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.BatchId == deferred.Id && n.ReleasedAtUtc != null));
        Assert.Equal(1, await Posts.CountDocumentsAsync(p => p.AuthorSubId == RecoveryTarget && p.State == "published"));
    }

    [Fact]
    public async Task A_failed_template_filter_after_moderation_is_not_a_pass()
    {
        await SetUpRecoveryAsync();
        var gate = new FixedModerationGate { Decision = new ModerationDecision("pending_review", false) };
        var filter = new Mock<IForumBlockedWordFilter>();
        filter.SetupSequence(f => f.Evaluate(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(BlockedWordEvaluation.Pass).Throws(new InvalidOperationException("filter unavailable"));
        var service = CreateService(blockedWords: filter.Object, testModeration: gate);
        Assert.Equal(RevealOutcome.Skipped, await service.RevealWeekAsync(RecoveryWeek));
        Assert.False(await Posts.Find(p => p.AuthorSubId == RecoveryTarget).AnyAsync());
        Assert.False(await Events.Find(e => e.WeekId == RecoveryWeek).AnyAsync());
        Assert.Equal(RecoveryWeek, Assert.Single(await service.PendingWeeksAsync()));
    }

    [Fact]
    public async Task A_missing_reserved_confession_with_partial_rewards_cannot_be_regenerated()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ForumMongoSetup.NotificationsCollectionName,
            new BsonDocument("RecipientSubId", new BsonDocument("$ne", "two")));
        await Posts.DeleteOneAsync(p => p.AuthorSubId == RecoveryTarget);
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.False(await Posts.Find(p => p.AuthorSubId == RecoveryTarget).AnyAsync());
        Assert.Null((await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync()).PublishedAtUtc);
    }

    [Fact]
    public async Task A_threshold_without_any_original_accusations_cannot_expose_a_target()
    {
        await SetUpRecoveryAsync();
        await Db().GetCollection<ArenaAccusationRecord>(ArenaMongoSetup.AccusationsCollectionName)
            .DeleteManyAsync(a => a.WeekKey == RecoveryWeek);
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Null((await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync()).PublishedAtUtc);
        Assert.False(await Posts.Find(p => p.AuthorSubId == RecoveryTarget).AnyAsync());
    }

    [Fact]
    public async Task A_settled_batch_has_frozen_its_recipients_and_bounty_before_any_private_writes()
    {
        await SetUpRecoveryAsync();
        var bounty = new Mock<IArenaBountyService>();
        bounty.SetupSequence(b => b.GetBountyAsync(RecoveryTarget, RecoveryWeek, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArenaBountyReward(95, false)).ReturnsAsync(new ArenaBountyReward(50, false));
        var service = CreateService(testBounty: bounty.Object);
        await InterruptAsync(ArenaMongoSetup.RevealJobsCollectionName, new BsonDocument("State", new BsonDocument("$ne", "revealing")), service);
        var settled = await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync();
        Assert.Equal("settled", settled.State);
        Assert.False(await Events.Find(e => e.WeekId == RecoveryWeek).AnyAsync());
        Assert.False(await Posts.Find(p => p.AuthorSubId == RecoveryTarget).AnyAsync());
        SeedAccusations(RecoveryWeek, RecoveryTarget, "late");
        Assert.Equal(RevealOutcome.Processed, await service.RevealWeekAsync(RecoveryWeek));
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.Delta == 95));
        Assert.False(await Events.Find(e => e.UserId == "late").AnyAsync());
        bounty.Verify(b => b.GetBountyAsync(RecoveryTarget, RecoveryWeek, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Legacy_week_with_an_orphaned_event_is_not_published()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ArenaMongoSetup.RevealJobsCollectionName, new BsonDocument("State", new BsonDocument("$ne", "completed")));
        await Jobs.UpdateOneAsync(j => j.WeekKey == RecoveryWeek, Builders<ArenaRevealJobRecord>.Update.Unset(j => j.Deliveries));
        await Db().GetCollection<ArenaAccusationRecord>(ArenaMongoSetup.AccusationsCollectionName)
            .DeleteOneAsync(a => a.AccuserId == "one");
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Null((await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync()).PublishedAtUtc);
        Assert.Equal(3, await Events.CountDocumentsAsync(e => e.WeekId == RecoveryWeek));
        Assert.False(await Notices.Find(n => n.ReleasedAtUtc != null).AnyAsync());
    }

    [Fact]
    public async Task Delivery_does_not_release_a_notice_for_a_missing_or_reassigned_post()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ForumMongoSetup.PostsCollectionName, new BsonDocument("State", new BsonDocument("$ne", "published")));
        var post = await Posts.Find(p => p.State == "arena_pending").SingleAsync();
        var job = await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync();
        Assert.Equal("completed", job.State);
        await Posts.UpdateOneAsync(p => p.Id == post.Id, Builders<ForumPostRecord>.Update.Set(p => p.AuthorSubId, "other"));
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.False(await Notices.Find(n => n.ReleasedAtUtc != null).AnyAsync());
        Assert.Equal("arena_pending", (await Posts.Find(p => p.Id == post.Id).SingleAsync()).State);
        await Posts.UpdateOneAsync(p => p.Id == post.Id, Builders<ForumPostRecord>.Update.Set(p => p.AuthorSubId, RecoveryTarget));
        Assert.Equal(RevealOutcome.Processed, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.ReleasedAtUtc != null));
        Assert.Equal(job.PublishedAtUtc, (await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync()).PublishedAtUtc);
    }

    [Fact]
    public async Task Conflicting_reward_is_not_a_successful_replay()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ArenaMongoSetup.RevealJobsCollectionName, new BsonDocument("State", new BsonDocument("$ne", "completed")));
        await Events.UpdateOneAsync(e => e.UserId == "one", Builders<ArenaPointsEventRecord>.Update.Set(e => e.Delta, 5));
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Null((await Jobs.Find(j => j.WeekKey == RecoveryWeek).SingleAsync()).PublishedAtUtc);
        Assert.False(await Notices.Find(n => n.ReleasedAtUtc != null).AnyAsync());
        Assert.Equal(5, (await Events.Find(e => e.UserId == "one").SingleAsync()).Delta);
    }

    [Fact]
    public async Task Delivery_rechecks_the_original_recipient_and_ignores_unrelated_receipts_on_the_same_post()
    {
        await SetUpRecoveryAsync();
        await InterruptAsync(ForumMongoSetup.NotificationsCollectionName,
            new BsonDocument("ReleasedAtUtc", new BsonDocument("$exists", false)));
        var first = await Notices.Find(n => n.RecipientSubId == "one").SingleAsync();
        await Notices.UpdateOneAsync(n => n.Id == first.Id, Builders<InAppNotificationRecord>.Update.Set(n => n.RecipientSubId, "stranger"));
        await Notices.InsertOneAsync(new InAppNotificationRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), RecipientSubId = "extra", BatchId = first.BatchId,
            EventId = "unrelated", PostId = first.PostId, Type = InAppNotificationTypes.ArenaRevealHit,
        });
        Assert.Equal(RevealOutcome.Skipped, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.False(await Notices.Find(n => (n.RecipientSubId == "stranger" || n.RecipientSubId == "extra") && n.ReleasedAtUtc != null).AnyAsync());
        await Notices.UpdateOneAsync(n => n.Id == first.Id, Builders<InAppNotificationRecord>.Update.Set(n => n.RecipientSubId, "one"));
        Assert.Equal(RevealOutcome.Processed, await CreateService().RevealWeekAsync(RecoveryWeek));
        Assert.Equal(3, await Notices.CountDocumentsAsync(n => n.ReleasedAtUtc != null));
        Assert.Null((await Notices.Find(n => n.RecipientSubId == "extra").SingleAsync()).ReleasedAtUtc);
    }
}
