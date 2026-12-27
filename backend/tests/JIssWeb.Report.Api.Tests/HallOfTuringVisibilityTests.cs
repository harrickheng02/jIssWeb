using JIssWeb.Report.Api.Models;
using JIssWeb.Report.Api.Services;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Report.Api.Tests;

[Collection("HallOfTuring")]
public sealed class HallOfTuringVisibilityTests(HallOfTuringFixture fixture)
{
    private static async Task<ArenaHallOfTuringService> SeedAsync(IMongoDatabase db)
    {
        const string author = "revealed-user";
        var now = DateTime.UtcNow;
        await db.GetCollection<BsonDocument>("agent_personas").InsertOneAsync(new BsonDocument
        {
            { "_id", author }, { "AgentUserId", author }, { "PersonaId", "revealed" },
            { "State", "eliminated" }, { "CreatedAtUtc", now.AddDays(-60) },
        });
        await db.GetCollection<BsonDocument>("arena_bounty_states").InsertOneAsync(new BsonDocument
        {
            { "_id", author }, { "AgentUserId", author }, { "MedalAwardedAtUtc", now.AddDays(-5) },
        });

        BsonDocument Post(string id, string state, string user = author) => new()
        {
            { "_id", id }, { "AuthorSubId", user }, { "State", state }, { "Board", "综合" },
            { "Body", id }, { "Tags", new BsonArray { state } }, { "CreatedAtUtc", now.AddDays(-1) },
            { "LikeCount", 1 }, { "FavoriteCount", 2 }, { "CommentCount", 3 }, { "ViewCount", 4 },
        };
        BsonDocument Reply(string id, string parent, string state = "published") => new()
        {
            { "_id", id }, { "PostId", parent }, { "AuthorSubId", author }, { "Body", id },
            { "State", state }, { "CreatedAtUtc", now },
        };
        await db.GetCollection<BsonDocument>("forum_posts").InsertManyAsync(new[]
        {
            Post("ordinary", "published"), Post("another", "published", "other-author"),
            Post("unreleased", "arena_pending"), Post("draft", "draft"),
            Post("review", "pending_review"), Post("removed", "deleted"),
        });
        await db.GetCollection<BsonDocument>("forum_replies").InsertManyAsync(new[]
        {
            Reply("visible", "another"), Reply("private-parent", "unreleased"),
            Reply("review-parent", "review"), Reply("removed-parent", "removed"),
            Reply("draft-parent", "draft"), Reply("missing-parent", "gone"),
            Reply("under-review", "ordinary", "pending_review"), Reply("removed-reply", "ordinary", "deleted"),
        });
        return new ArenaHallOfTuringService(db, new MaskedHunterNameResolver());
    }

    private Task<ArenaHallOfTuringService> CreateAsync() =>
        SeedAsync(fixture.Database().Client.GetDatabase("hall_visibility_" + Guid.NewGuid().ToString("N")));

    [Fact]
    public async Task Public_timeline_requires_both_a_published_reply_and_a_published_parent_of_any_author()
    {
        var service = await CreateAsync();
        var profile = await service.ProfileAsync("revealed");
        Assert.NotNull(profile);
        Assert.Equal(new[] { "ordinary", "visible" }, profile.Timeline.Select(item => item.Body));
        Assert.Null(profile.Confession);
        Assert.Null(profile.TriggerPost);
    }

    [Fact]
    public async Task Only_published_posts_contribute_to_topics_and_both_interaction_summaries()
    {
        var service = await CreateAsync();
        var card = Assert.Single((await service.HallAsync()).Items);
        Assert.Equal("published", Assert.Single(card.TopTopics).Tag);
        var profile = await service.ProfileAsync("revealed");
        Assert.NotNull(profile);
        AssertSummary(card.InteractionSummary);
        AssertSummary(profile.InteractionSummary);

        static void AssertSummary(InteractionSummary value) =>
            Assert.Equal((1, 2, 3, 4), (value.Likes, value.Favorites, value.Comments, value.Views));
    }
}
