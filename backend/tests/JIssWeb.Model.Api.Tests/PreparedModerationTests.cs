using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Options;
using JIssWeb.Model.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public sealed class PreparedModerationTests(ContentModerationFixture fx)
    : IClassFixture<ContentModerationFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fx.ClearAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("post", 0.95, "pending_review", "pending")]
    [InlineData("reply", 0.72, "published", "flagged")]
    public async Task DiscardedEditDoesNotReserveTheQueueKey(
        string target, double confidence, string state, string status)
    {
        IContentModerationGate gate = fx.CreateGate();
        var request = ContentModerationFixture.Request("edit") with { TargetType = target };
        fx.Moderator.Verdict = new ModerationVerdict("spam", 0.98, "过期编辑");
        var discarded = await gate.PrepareEditAsync(request);
        Assert.Equal("pending_review", discarded.Decision.State);
        Assert.False(discarded.Decision.Enqueued);

        fx.Moderator.Verdict = new ModerationVerdict("spam", confidence, "生效编辑");
        var winner = await gate.PrepareEditAsync(request with { Body = "新正文" });
        Assert.Equal(state, winner.Decision.State);
        Assert.False(await fx.Queue().Find(x => x.TargetId == "edit").AnyAsync());

        var calls = fx.Moderator.Calls;
        await winner.EnqueueAsync();
        await winner.EnqueueAsync();
        Assert.True(winner.Decision.Enqueued);
        Assert.Equal(calls, fx.Moderator.Calls);
        var row = await fx.Queue().Find(x => x.TargetId == "edit").SingleAsync();
        Assert.Equal(target, row.TargetType);
        Assert.Equal(status, row.Status);
        Assert.Equal("生效编辑", row.Reason);
        Assert.Equal("llm", row.Source);
    }

    [Fact]
    public async Task DuplicateOnlyVerdictIsDeferredWithItsOriginalSource()
    {
        var mongo = new OptionsStub<MongoSettings>(new() { DatabaseName = fx.DatabaseName });
        var options = new OptionsStub<ForumContentModerationOptions>(new() { Enabled = true });
        var detector = new DuplicateContentDetector(fx.Client, mongo, options, NullLogger<DuplicateContentDetector>.Instance);
        IContentModerationGate gate = new ContentModerationGate(fx.Client, mongo, fx.Moderator, options,
            NullLogger<ContentModerationGate>.Instance, detector);
        await gate.EvaluateAsync(ContentModerationFixture.Request("original"));
        var prepared = await gate.PrepareEditAsync(ContentModerationFixture.Request("duplicate"));
        Assert.Equal("published", prepared.Decision.State);
        Assert.False(await fx.Queue().Find(x => x.TargetId == "duplicate").AnyAsync());
        await prepared.EnqueueAsync();
        var row = await fx.Queue().Find(x => x.TargetId == "duplicate").SingleAsync();
        Assert.Equal("duplicate", row.Source);
        Assert.Equal("flagged", row.Status);
    }

    [Fact]
    public async Task ClassificationFailureStillPassesWithoutAQueueWrite()
    {
        IContentModerationGate gate = fx.CreateGate();
        fx.Moderator.Throw = new InvalidOperationException("classification failed");
        var prepared = await gate.PrepareEditAsync(ContentModerationFixture.Request());
        await prepared.EnqueueAsync();
        Assert.Equal(ModerationDecision.Pass, prepared.Decision);
        Assert.False(await fx.Queue().Find(FilterDefinition<ForumModerationQueueRecord>.Empty).AnyAsync());
    }

    [Fact]
    public async Task QueueFailureSurfacesOnlyForExplicitCommit()
    {
        var db = fx.Client.GetDatabase(fx.DatabaseName + "_reject");
        await db.CreateCollectionAsync(ForumMongoSetup.ModerationQueueCollectionName,
            new CreateCollectionOptions<ForumModerationQueueRecord>
            {
                Validator = Builders<ForumModerationQueueRecord>.Filter.Eq(x => x.Status, "flagged"),
            });
        fx.Moderator.Verdict = new ModerationVerdict("spam", 0.98, "需审核");
        IContentModerationGate gate = new ContentModerationGate(fx.Client,
            new OptionsStub<MongoSettings>(new() { DatabaseName = db.DatabaseNamespace.DatabaseName }),
            fx.Moderator, new OptionsStub<ForumContentModerationOptions>(new() { Enabled = true }),
            NullLogger<ContentModerationGate>.Instance);

        var prepared = await gate.PrepareEditAsync(ContentModerationFixture.Request("edit"));
        await Assert.ThrowsAsync<MongoWriteException>(() => prepared.EnqueueAsync());
        Assert.False(prepared.Decision.Enqueued);
        Assert.Equal(ModerationDecision.Pass, await gate.EvaluateAsync(ContentModerationFixture.Request("create")));
    }
}
