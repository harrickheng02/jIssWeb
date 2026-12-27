using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using JIssWeb.Common.Security;
using JIssWeb.Report.Api.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Report.Api.Tests;

[Collection("ReportDashboard")]
public sealed class CommunityPeriodReportTests : IAsyncLifetime
{
    private const string Path = "/api/report/community/posts";
    private const string Window = "?fromUtc=2026-01-01T00:00:00Z&toUtc=2026-02-01T00:00:00Z";
    private readonly ReportDashboardFixture _fixture;
    private readonly WebApplicationFactory<AdminArenaDashboardController> _factory;
    private readonly string _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly HttpClient _client;

    public CommunityPeriodReportTests(ReportDashboardFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<AdminArenaDashboardController>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Mongo:ConnectionString", fixture.ConnectionString);
            builder.UseSetting("Mongo:ModelDatabaseName", fixture.DatabaseName);
            builder.UseSetting("Mongo:UserDatabaseName", fixture.UserDatabaseName);
            builder.UseSetting("Jwt:Key", _key);
            builder.UseSetting("Jwt:Issuer", "test");
            builder.UseSetting("Jwt:Audience", "test");
        });
        _client = _factory.CreateClient();
    }

    public Task InitializeAsync() => _fixture.ClearAsync();

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    private async Task<HttpResponseMessage> GetAsync(string query, string? role = "admin")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Path + query);
        if (role is not null)
        {
            var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_key)), SecurityAlgorithms.HmacSha256);
            var claims = new[] { new Claim("sub", "test"), new Claim(ForumRoleClaim.Name, role),
                new Claim(ForumBoardIdsClaim.Name, "[\"general\"]") };
            var jwt = new JwtSecurityToken("test", "test", claims, expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: credentials);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
        }
        return await _client.SendAsync(request);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("member", HttpStatusCode.Forbidden)]
    [InlineData("moderator", HttpStatusCode.Forbidden)]
    public async Task DeniesNonAdmins(string? role, HttpStatusCode expected)
    {
        using var response = await GetAsync(Window, role);
        Assert.Equal(expected, response.StatusCode);
        Assert.DoesNotContain("postsTotal", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?fromUtc=2026-01-01T00:00:00Z")]
    [InlineData(Window + "&toUtc=2026-01-02T00:00:00Z")]
    [InlineData("?fromUtc=2026-01-01T00:00:00&toUtc=2026-01-02T00:00:00Z")]
    [InlineData("?fromUtc=2026-01-01T00:00:00.1234Z&toUtc=2026-01-02T00:00:00Z")]
    [InlineData("?fromUtc=2026-01-01T00:00:00Z&toUtc=2026-02-01T00:00:00.001Z")]
    [InlineData("?fromUtc=2026-01-02T00:00:00Z&toUtc=2026-01-01T00:00:00Z")]
    [InlineData("?fromUtc=2026-01-02T00:00:00Z&toUtc=2026-01-02T00:00:00Z")]
    public async Task RejectsInvalidWindow(string query)
    {
        using var response = await GetAsync(query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("INVALID_REPORT_PERIOD", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task EmptyWindowReturnsEmptyArray()
    {
        using var response = await GetAsync(Window);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CountsOnlyPublishedPostsOnceAcrossAdjacentWindowsAndLeavesSourceUnchanged()
    {
        var db = _fixture.Database();
        var posts = db.GetCollection<BsonDocument>("forum_posts");
        var agents = db.GetCollection<BsonDocument>("agent_personas");
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddDays(31);
        BsonDocument Post(string id, string author, DateTime created, string state = "published") =>
            new() { { "_id", id }, { "CreatedAtUtc", created }, { "State", state }, { "AuthorSubId", author }, { "Body", "private" } };
        await posts.InsertManyAsync(new[]
        {
            Post("1", "bot", start.AddMilliseconds(-1)), Post("2", "bot", start),
            Post("3", "human", end.AddMilliseconds(-1)), Post("4", "human", end),
            Post("5", "human", start, "draft"), Post("6", "bot", start, "pending_review"),
            Post("7", "bot", start, "deleted"), Post("8", "bot", start.AddDays(4)),
            new BsonDocument { { "_id", "9" }, { "CreatedAtUtc", start } }
        });
        await agents.InsertManyAsync(new[] { new BsonDocument("AgentUserId", "bot"), new BsonDocument("AgentUserId", "bot") });
        async Task<List<BsonDocument>> Snapshot(IMongoCollection<BsonDocument> c) =>
            await c.Find(FilterDefinition<BsonDocument>.Empty).SortBy(x => x["_id"]).ToListAsync();
        var originalPosts = await Snapshot(posts);
        var originalAgents = await Snapshot(agents);

        using var response = await GetAsync(Window);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var row = Assert.Single(doc.RootElement.EnumerateArray());
        Assert.Equal(5, row.EnumerateObject().Count());
        Assert.Equal(start, row.GetProperty("fromUtc").GetDateTime());
        Assert.Equal(end, row.GetProperty("toUtc").GetDateTime());
        Assert.Equal(3, row.GetProperty("postsTotal").GetInt64());
        Assert.Equal(2, row.GetProperty("postsAi").GetInt64());
        Assert.Equal(1, row.GetProperty("postsHuman").GetInt64());

        using var next = await GetAsync("?fromUtc=2026-02-01T00:00:00Z&toUtc=2026-02-01T00:00:00.001Z");
        next.EnsureSuccessStatusCode();
        using var nextDoc = JsonDocument.Parse(await next.Content.ReadAsStringAsync());
        Assert.Equal(1, Assert.Single(nextDoc.RootElement.EnumerateArray()).GetProperty("postsHuman").GetInt64());
        Assert.Equal(originalPosts, await Snapshot(posts));
        Assert.Equal(originalAgents, await Snapshot(agents));
    }
}
