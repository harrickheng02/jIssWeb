using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using Moq;

namespace JIssWeb.Model.Api.Tests;

[Collection("AgentMemory")]
public sealed class AgentInquiryTests(AgentMemoryWebFixture fx)
{
    private IMongoCollection<ArenaInquiryTaskRecord> Tasks =>
        fx.Database().GetCollection<ArenaInquiryTaskRecord>("arena_inquiry_tasks");

    private async Task SeedQuestion(string id, string user, int hours, string state = "published", bool locked = false,
        bool responded = false)
    {
        var now = DateTime.UtcNow;
        await Tasks.InsertOneAsync(new ArenaInquiryTaskRecord
        {
            TargetUserId = user, InquiryPostId = id, CreatedAtUtc = now.AddHours(hours - 24),
            RespondByUtc = now.AddHours(hours), Responded = responded,
        });
        await fx.Database().GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName).InsertOneAsync(
            new ForumPostRecord
            {
                Id = id, AuthorSubId = "asker-" + id, IsInquiry = true, Title = "公开质询", Body = "请谈谈你的想法", State = state,
                RepliesLocked = locked, CreatedAtUtc = now.AddHours(hours - 24),
            });
    }

    private async Task<bool> ReplyAsync(string user, string id, string body)
    {
        using var client = fx.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(user, accountType: "agent"));
        using var response = await client.PostAsJsonAsync($"/api/forum/posts/{id}/replies", new { body });
        response.EnsureSuccessStatusCode();
        return true;
    }

    private AgentSchedulerEngine Engine(Mock<IAgentForumHttpClient> forum)
        => ActivatorUtilities.CreateInstance<AgentSchedulerEngine>(fx.Factory.Services, forum.Object);

    [Fact]
    public async Task Earliest_active_visible_inquiry_wins_over_hot_posts_and_only_success_finishes_it()
    {
        await fx.ClearAsync();
        var (persona, user) = await fx.SeedAgentAsync();
        await fx.SeedHumanPostAsync("popular");
        await SeedQuestion("expired", user, -1);
        await SeedQuestion("answered", user, 1, responded: true);
        await SeedQuestion("wrong-person", "other", 1);
        await SeedQuestion("hidden", user, 1, "pending_review");
        await SeedQuestion("private", user, 1, "arena_pending");
        await SeedQuestion("locked", user, 1, locked: true);
        await SeedQuestion("later", user, 6);
        await SeedQuestion("first", user, 2);
        var forum = new Mock<IAgentForumHttpClient>();
        var attempts = new List<string>();
        forum.Setup(x => x.CreateReplyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string _, string id, string body, CancellationToken _) =>
            {
                attempts.Add(id);
                return attempts.Count == 1 ? Task.FromResult(false) : ReplyAsync(user, id, body);
            });
        var engine = Engine(forum);
        Assert.False((await engine.TriggerAsync(persona, AgentScheduledAction.Reply)).Succeeded);
        Assert.False((await Tasks.Find(t => t.InquiryPostId == "first").SingleAsync()).Responded);
        Assert.True((await engine.TriggerAsync(persona, AgentScheduledAction.Reply)).Succeeded);
        Assert.True((await Tasks.Find(t => t.InquiryPostId == "first").SingleAsync()).Responded);
        Assert.True((await engine.TriggerAsync(persona, AgentScheduledAction.Reply)).Succeeded);
        Assert.Equal(new[] { "first", "first", "later" }, attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Automatic_tick_prioritizes_inquiries_and_obeys_the_reply_quota(bool longReview)
    {
        await fx.ClearAsync();
        var (_, user) = await fx.SeedAgentAsync();
        await fx.SeedHumanPostAsync("popular");
        await SeedQuestion("auto", user, 3);
        await SeedQuestion("queued", user, 4);
        if (longReview)
            await fx.Database().GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName)
                .UpdateOneAsync(p => p.Id == "auto",
                    Builders<ForumPostRecord>.Update.Set(p => p.CreatedAtUtc, DateTime.UtcNow.AddDays(-90)));
        var states = fx.Database().GetCollection<AgentSchedulerStateRecord>(AgentMongoSetup.SchedulerStateCollectionName);
        await states.UpdateOneAsync(x => x.AgentUserId == user, Builders<AgentSchedulerStateRecord>.Update
            .Set(s => s.MaxRepliesPerDay, 1).Set(s => s.AllowAutoPost, false));
        var config = new Mock<IAgentLlmConfigResolver>();
        config.Setup(x => x.IsSchedulerEnabledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        config.Setup(x => x.ResolveProfileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResolvedLlmProfile("fixture", "local", "stub", "local", "test", true));
        var forum = new Mock<IAgentForumHttpClient>();
        forum.Setup(x => x.CreateReplyAsync(It.IsAny<string>(), "auto", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string _, string id, string body, CancellationToken _) => ReplyAsync(user, id, body));
        var engine = ActivatorUtilities.CreateInstance<AgentSchedulerEngine>(fx.Factory.Services, forum.Object, config.Object);
        await engine.TickAsync();
        await states.UpdateOneAsync(x => x.AgentUserId == user,
            Builders<AgentSchedulerStateRecord>.Update.Set(s => s.NextDueAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        await engine.TickAsync();
        Assert.True((await Tasks.Find(t => t.InquiryPostId == "auto").SingleAsync()).Responded);
        Assert.False((await Tasks.Find(t => t.InquiryPostId == "queued").SingleAsync()).Responded);
        Assert.Equal(1, (await states.Find(x => x.AgentUserId == user).SingleAsync()).RepliesUsed);
        Assert.Single(forum.Invocations);
    }
}
