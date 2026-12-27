using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Mongo2Go;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public sealed class ForumPostsTrendingTests(ForumMeIntegrationFixture fixture)
    : IClassFixture<ForumMeIntegrationFixture>, IAsyncLifetime
{
    private const string List = "/api/forum/posts?boardId=general&tag=ranking";
    private readonly IMongoCollection<ForumPostRecord> _posts = fixture.Factory.Services
        .GetRequiredService<IMongoClient>().GetDatabase(fixture.DatabaseName)
        .GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);

    public Task InitializeAsync()
    {
        var time = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        ForumPostRecord Post(string id, int hours, int likes = 0, int comments = 0,
            int views = 0, bool sticky = false, int? featured = null, string state = "published",
            string board = "综合", string tag = "ranking") => new()
        {
            Id = id, Title = "TrendSample " + id, Body = "not returned", Excerpt = id, Board = board,
            AuthorSubId = "user-a", Tags = [tag], IsSticky = sticky, State = state,
            CreatedAtUtc = time.AddHours(-hours), IsFeatured = featured.HasValue,
            FeaturedAtUtc = featured.HasValue ? time.AddHours(featured.Value) : null, LikeCount = likes,
            CommentCount = comments, ViewCount = views
        };

        return _posts.InsertManyAsync([
            Post("sticky", 100, sticky: true),
            Post("old", 48, likes: 2, featured: 2),
            Post("new", 0, likes: 1, featured: 1),
            Post("reply", 0, comments: 1),
            Post("views", 0, views: 20),
            Post("tie-b", 0),
            Post("tie-a", 0),
            Post("other-board", 0, likes: 100, board: "技术"),
            Post("other-tag", 0, likes: 100, tag: "other"),
            Post("draft", 0, likes: 100, state: "draft"),
            Post("pending", 0, likes: 100, state: "pending_review"),
            Post("deleted", 0, likes: 100, state: "deleted"),
            Post("local", 0, likes: 100, state: "local"),
            Post("arena", 0, likes: 100, state: "arena_pending")
        ]);
    }

    public Task DisposeAsync() => _posts.DeleteManyAsync(p => p.Title.StartsWith("TrendSample "));

    private static async Task<string[]> Ids(HttpClient client, string query, int total = 7)
    {
        var response = await client.GetFromJsonAsync<JsonElement>(List + query);
        Assert.True(response.GetProperty("success").GetBoolean());
        var data = response.GetProperty("data");
        Assert.Equal(total, data.GetProperty("totalCount").GetInt32());
        return data.GetProperty("items").EnumerateArray().Select(item =>
        {
            Assert.False(item.TryGetProperty("body", out _));
            Assert.Equal("published", item.GetProperty("state").GetString());
            return item.GetProperty("id").GetString()!;
        }).ToArray();
    }

    [Fact]
    public async Task Trending_DecaysWithinStickyGroups_FiltersBeforeStablePagination()
    {
        string[] expected = ["sticky", "new", "reply", "old", "views", "tie-a", "tie-b"];
        Assert.Equal(expected, await Ids(fixture.Client, "&sort=%20TrEnDiNg%20"));
        var pages = new List<string>();
        for (var page = 1; page <= 5; page++)
            pages.AddRange(await Ids(fixture.Client, $"&sort=trending&pageSize=2&page={page}"));
        Assert.Equal(expected, pages);
    }

    [Theory]
    [InlineData("")]
    [InlineData("&sort=")]
    [InlineData("&sort=%20%20")]
    [InlineData("&sort=LATEST")]
    public async Task EmptySortAndLatest_UseIdForSameTime(string query) =>
        Assert.Equal(["sticky", "new", "reply", "tie-a", "tie-b", "views", "old"],
            await Ids(fixture.Client, query));

    [Fact]
    public async Task Trending_HonorsSearchAndFeaturedPriority()
    {
        Assert.Equal(["new", "reply", "tie-a", "tie-b", "views", "old", "sticky"],
            await Ids(fixture.Client, "&sort=trending&q=TrendSample"));
        Assert.Equal(["old", "new"],
            await Ids(fixture.Client, "&sort=trending&featured=true", 2));
        Assert.Equal(["new", "old"],
            await Ids(fixture.Client, "&sort=trending&featured=true&q=TrendSample", 2));
        Assert.Equal(["sticky", "reply", "views", "tie-a", "tie-b"],
            await Ids(fixture.Client, "&sort=trending&featured=false", 5));
    }

    [Theory]
    [InlineData("HalfLifeHours", "96", "old")]
    [InlineData("ViewWeight", "1", "views")]
    [InlineData("CommentWeight", "5", "reply")]
    [InlineData("LikeWeight", "0", "reply")]
    public async Task Configuration_OnlyChangesTrending(string key, string value, string firstNonsticky)
    {
        await using var app = fixture.Factory.WithWebHostBuilder(b => b.UseSetting("Forum:Trending:" + key, value));
        using var client = app.CreateClient();
        Assert.Equal(firstNonsticky, (await Ids(client, "&sort=trending"))[1]);
        Assert.Equal(["sticky", "old", "new", "reply", "views", "tie-a", "tie-b"],
            await Ids(client, "&sort=hot"));
    }

    [Theory]
    [InlineData("HalfLifeHours", "0")]
    [InlineData("ViewWeight", "-1")]
    [InlineData("LikeWeight", "NaN")]
    [InlineData("CommentWeight", "101")]
    public async Task InvalidConfiguration_BlocksStartup(string key, string value)
    {
        await using var app = fixture.Factory.WithWebHostBuilder(b => b.UseSetting("Forum:Trending:" + key, value));
        Assert.Throws<OptionsValidationException>(() => app.CreateClient());
    }

    [Fact]
    public async Task AllWeightsZero_BlocksStartup()
    {
        await using var app = fixture.Factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Forum:Trending:LikeWeight", "0");
            b.UseSetting("Forum:Trending:CommentWeight", "0");
            b.UseSetting("Forum:Trending:ViewWeight", "0");
        });
        Assert.Throws<OptionsValidationException>(() => app.CreateClient());
    }

    [Fact]
    public async Task MissingOrNegativeEngagement_ContributesZero()
    {
        await _posts.UpdateOneAsync(p => p.Id == "tie-a", Builders<ForumPostRecord>.Update
            .Unset(p => p.ViewCount).Set(p => p.LikeCount, -1).Unset(p => p.IsSticky));
        Assert.Equal(["sticky", "new", "reply", "old", "views", "tie-a", "tie-b"],
            await Ids(fixture.Client, "&sort=trending"));
    }

    [Fact]
    public async Task ExcessivePageOffset_ReturnsValidationError()
    {
        var response = await fixture.Client.GetAsync(List + "&sort=trending&page=2147483647");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("INVALID_PAGINATION", result.GetProperty("code").GetString());
    }

    [Fact]
    public async Task BoardAndVisibilityHaveACompoundIndex()
    {
        using var cursor = await _posts.Indexes.ListAsync();
        Assert.Contains(await cursor.ToListAsync(), item => item["key"].Equals(
            new BsonDocument { { "Board", 1 }, { "State", 1 } }));
    }

    [Theory]
    [InlineData(0)] // CountDocuments uses the first aggregate command.
    [InlineData(1)] // Let the count succeed, then time out the ranking pipeline.
    public async Task DatabaseTimeout_Returns503_AndNextRequestRecovers(int skip)
    {
        using var mongo = MongoDbRunner.Start(additionalMongodArguments: "--setParameter enableTestCommands=1");
        var client = new MongoClient(mongo.ConnectionString);
        var db = client.GetDatabase("trending_timeout");
        await using var app = TrendingTestHost.Create(db);
        using var http = app.CreateClient();
        await db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName)
            .InsertOneAsync(new ForumPostRecord
            {
                Id = "only", Title = "Only", AuthorSubId = "author", CreatedAtUtc = DateTime.UtcNow
            });
        const string path = "/api/forum/posts?sort=trending";
        var admin = client.GetDatabase("admin");
        await admin.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "configureFailPoint", "failCommand" },
            { "mode", skip == 0 ? new BsonDocument("times", 1) : new BsonDocument("skip", skip) },
            { "data", new BsonDocument
                {
                    { "failCommands", new BsonArray { "aggregate" } },
                    { "errorCode", 50 } // MaxTimeMSExpired
                }
            }
        });
        try
        {
            using var response = await http.GetAsync(path);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.False(result.GetProperty("success").GetBoolean());
            Assert.Equal("TRENDING_TIMEOUT", result.GetProperty("code").GetString());
        }
        finally
        {
            await admin.RunCommandAsync<BsonDocument>(
                new BsonDocument { { "configureFailPoint", "failCommand" }, { "mode", "off" } });
        }
        var recovery = await http.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("only", Assert.Single(recovery.GetProperty("data").GetProperty("items").EnumerateArray())
            .GetProperty("id").GetString());
    }

    [Fact]
    public async Task UnknownSort_EvenOnSearchIsRejected()
    {
        var response = await fixture.Client.GetAsync(List + "&q=TrendSample&sort=unknown");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("INVALID_SORT", result.GetProperty("code").GetString());
    }
}
