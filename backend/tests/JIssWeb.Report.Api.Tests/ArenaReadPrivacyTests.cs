using System.Net;
using System.Text.Json;
using JIssWeb.Report.Api.Services;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Report.Api.Tests;

[Collection("ReportDashboard")]
public sealed class ArenaReadPrivacyTests(ReportDashboardFixture fixture) : ArenaReportTestBase(fixture)
{
    private const string Hall = "/api/report/arena/hall-of-turing";
    private const string Profile = "/api/report/arena/profile/public-ai";
    private const string Dashboard = "/api/report/arena-dashboard";

    private IMongoCollection<BsonDocument> Rows(string collection) => Db.GetCollection<BsonDocument>(collection);

    private async Task ReleasedAgent()
    {
        await Rows("agent_personas").InsertOneAsync(new BsonDocument
        {
            { "_id", "agent" }, { "AgentUserId", "agent" }, { "PersonaId", "public-ai" },
            { "Nickname", "月色" }, { "State", "eliminated" }, { "SurvivalDays", 19 },
            { "CreatedAtUtc", Now.AddDays(-45).UtcDateTime },
        });
        await Rows("arena_bounty_states").InsertOneAsync(new BsonDocument
        {
            { "_id", "medal" }, { "AgentUserId", "agent" }, { "MedalAwardedAtUtc", Now.UtcDateTime },
        });
    }

    private Task AddResult(string id, BsonValue player) =>
        Rows("arena_points_events").InsertOneAsync(new BsonDocument
        {
            { "_id", id }, { "UserId", player }, { "Type", "accusation_hit" }, { "TargetUserId", "agent" },
        });

    private async Task<JsonElement> Read(string path, string? sub = null, string role = "member")
    {
        using var response = await Request(path, sub, role);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        foreach (var value in new[] { "private-", "侦探#", "discoveredBy", "accuserId", "topDetectives", "hunterId" })
            Assert.DoesNotContain(value, raw, StringComparison.OrdinalIgnoreCase);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var json = JsonDocument.Parse(raw);
        return json.RootElement.Clone();
    }

    [Theory]
    [InlineData(Hall)]
    [InlineData(Profile)]
    public async Task PublicResponsesAreIndependentOfWhoAndHowManyIdentifiedTheAgent(string url)
    {
        await ReleasedAgent();
        var initial = await Read(url);
        var card = url == Hall ? Assert.Single(initial.GetProperty("items").EnumerateArray()) : initial;
        Assert.Equal("月色", card.GetProperty("nickname").GetString());
        if (url == Hall)
            Assert.Equal(new[] { "discovered", "drivingModel", "externalAttribution", "finalBounty", "generation",
                "interactionSummary", "lineage", "nickname", "personaId", "survivalDays", "topTopics" },
                card.EnumerateObject().Select(p => p.Name).Order());

        await AddResult("one", "private-first");
        Assert.Equal(initial.GetRawText(), (await Read(url, "private-first")).GetRawText());
        await AddResult("two", "private-second");
        Assert.Equal(initial.GetRawText(), (await Read(url, "operator", "admin")).GetRawText());
        // 即使历史事件无法按旧的姓名模型读取，公开页也不应依赖该集合。
        await AddResult("invalid", new BsonDocument("legacyIdentity", "private-unreadable"));
        Assert.Equal(initial.GetRawText(), (await Read(url)).GetRawText());
    }

    [Fact]
    public async Task PublicLineageNeverIdentifiesAnUnreleasedSource()
    {
        await ReleasedAgent();
        await Rows("agent_personas").UpdateOneAsync(new BsonDocument("_id", "agent"),
            new BsonDocument("$set", new BsonDocument("InheritedFrom", new BsonArray { "source-ai", "private-parent" })));
        await Rows("agent_personas").InsertOneAsync(new BsonDocument
        {
            { "_id", "private-parent" }, { "AgentUserId", "private-parent" }, { "PersonaId", "source-ai" },
            { "State", "active" }, { "Nickname", "private-nickname" }, { "CreatedAtUtc", Now.AddMonths(-1).UtcDateTime },
        });
        var hidden = (await Read(Hall)).GetProperty("items")[0].GetProperty("lineage");
        Assert.All(hidden.EnumerateArray(), item => Assert.Equal("来源未知", item.GetString()));
        await Rows("agent_personas").UpdateOneAsync(new BsonDocument("_id", "private-parent"),
            new BsonDocument("$set", new BsonDocument { { "State", "eliminated" }, { "Nickname", "星光" } }));
        var visible = (await Read(Hall)).GetProperty("items")[0].GetProperty("lineage");
        Assert.Equal("星光", visible[0].GetString());
        Assert.Equal("星光", visible[1].GetString());
    }

    [Theory]
    [InlineData("moderator")]
    [InlineData("admin")]
    public async Task OperatorsOnlyReceiveTotalsAndRevealTimeEvenWhenTheyAreTheTopPlayer(string role)
    {
        var week = ArenaDashboardSchedule.For(DateTimeOffset.UtcNow);
        foreach (var (key, user) in new[] { (week, "private-operator"), (week, "private-operator"),
            (week, "private-other"), ("2001-01-01", "private-outside") })
            await Rows("arena_accusations").InsertOneAsync(new BsonDocument
            {
                { "_id", Guid.NewGuid().ToString("N") }, { "WeekKey", key }, { "AccuserId", user },
                { "TargetUserId", "private-target" },
            });
        foreach (var (id, eligible) in new[] { ("a", true), ("b", false), ("c", true) })
            await Rows("arena_bounty_states").InsertOneAsync(new BsonDocument
            {
                { "_id", id }, { "AgentUserId", "private-prey-" + id }, { "IsLegendaryPrey", eligible },
                { "CurrentBounty", 4321 }, { "SurvivedWeeks", 43 },
            });

        var game = (await Read(Dashboard, "private-operator", role)).GetProperty("gameplay");
        Assert.Equal(new[] { "legendaryPreyCount", "nextRevealAtUtc", "weeklyAccusations" },
            game.EnumerateObject().Select(x => x.Name).Order());
        Assert.Equal(3, game.GetProperty("weeklyAccusations").GetInt32());
        Assert.Equal(2, game.GetProperty("legendaryPreyCount").GetInt32());
        Assert.True(game.GetProperty("nextRevealAtUtc").GetDateTime() > DateTime.UtcNow);
    }

    [Theory]
    [InlineData(null, 401)]
    [InlineData("member", 403)]
    public async Task AggregateOnlyDoesNotOpenTheDashboard(string? sub, int expected)
    {
        using var response = await Request(Dashboard, sub);
        Assert.Equal((HttpStatusCode)expected, response.StatusCode);
        Assert.DoesNotContain("weeklyAccusations", await response.Content.ReadAsStringAsync());
    }
}
