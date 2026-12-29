using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using JIssWeb.Report.Api.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;

namespace JIssWeb.Report.Api.Tests;

// 每个用例仍使用独立库。整组共用一个命令监听器，避免为每次导出另起一组连接和监视线程。
public sealed class ResearchExportClients : IDisposable
{
    public MongoClient Setup { get; }
    public MongoClient Reader { get; }
    public event Action? Aggregating;

    public ResearchExportClients(ReportDashboardFixture fixture)
    {
        Setup = new MongoClient(fixture.ConnectionString);
        var settings = MongoClientSettings.FromConnectionString(fixture.ConnectionString);
        settings.ClusterConfigurator = cb => cb.Subscribe<CommandStartedEvent>(ev =>
        {
            if (ev.CommandName == "aggregate" && ev.Command["aggregate"] == "arena_points_events")
                Aggregating?.Invoke();
        });
        Reader = new MongoClient(settings);
    }

    public void Dispose()
    {
        Reader.Dispose();
        Setup.Dispose();
    }
}

[Collection("ReportDashboard")]
public sealed class ResearchWeeklyExportTests : IClassFixture<ResearchExportClients>, IAsyncLifetime
{
    private const string Path = "/api/report/research/weekly.csv";
    private const string Header = "week_start,participants,targets,settled_decisions,hits,misses\r\n";
    private const string Week = "2026-04-06";
    private const string Person = "a-private-researcher";
    private static readonly DateTimeOffset Now = new(2026, 5, 31, 16, 0, 0, TimeSpan.Zero); // 上海周一 00:00
    private readonly string _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly WebApplicationFactory<AdminArenaDashboardController> _app;
    private readonly HttpClient _client;
    private readonly ResearchExportClients _clients;
    private readonly IMongoDatabase _db;
    private Action? _beforeAggregate;
    private int _aggregations;
    private IMongoCollection<BsonDocument> Accounts => _db.GetCollection<BsonDocument>("users");
    private IMongoCollection<BsonDocument> Grants => _db.GetCollection<BsonDocument>("research_access");
    private IMongoCollection<BsonDocument> Jobs => _db.GetCollection<BsonDocument>("arena_reveal_jobs");
    private IMongoCollection<BsonDocument> Events => _db.GetCollection<BsonDocument>("arena_points_events");

    public ResearchWeeklyExportTests(ReportDashboardFixture fx, ResearchExportClients clients)
    {
        var databaseName = "weekly_" + Guid.NewGuid().ToString("N");
        _clients = clients;
        _db = clients.Setup.GetDatabase(databaseName);
        _app = new WebApplicationFactory<AdminArenaDashboardController>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Mongo:ConnectionString", fx.ConnectionString);
            b.UseSetting("Mongo:ModelDatabaseName", databaseName);
            b.UseSetting("Jwt:Issuer", "research");
            b.UseSetting("Jwt:Audience", "research");
            b.UseSetting("Jwt:Key", _key);
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<TimeProvider>(new FrozenTime());
                s.AddKeyedSingleton("arena-dashboard-user", clients.Reader.GetDatabase(databaseName));
                s.AddKeyedSingleton("arena-dashboard-model", clients.Reader.GetDatabase(databaseName));
            });
        });
        _client = _app.CreateClient();
        _clients.Aggregating += BeforeAggregate;
    }

    private void BeforeAggregate()
    {
        Interlocked.Increment(ref _aggregations);
        Interlocked.Exchange(ref _beforeAggregate, null)?.Invoke();
    }

    public Task InitializeAsync() => Accounts.InsertManyAsync(
        new[] { "private-agent-", "private-user-", "private-human-" }
            .SelectMany(prefix => Enumerable.Range(0, 100).Select(i => new BsonDocument("_id", prefix + i))));
    public async Task DisposeAsync()
    {
        _clients.Aggregating -= BeforeAggregate;
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private sealed class FrozenTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private async Task<HttpResponseMessage> Get(string query = "", string? role = "member", string type = "human",
        string sub = Person)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Path + query);
        if (role is not null)
        {
            var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_key)), SecurityAlgorithms.HmacSha256);
            var claims = new List<Claim> { new("sub", sub), new("forumRole", role) };
            if (type.Length > 0) claims.Add(new("accountType", type));
            var token = new JwtSecurityToken("research", "research", claims, expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: credentials);
            req.Headers.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        }
        return await _client.SendAsync(req);
    }

    private Task Grant(string status = "approved", string sub = Person) => Grants.InsertOneAsync(new BsonDocument
    {
        { "_id", sub }, { "RequestId", Guid.NewGuid().ToString("N") }, { "Status", status },
        { "ApprovedAtUtc", Now.AddDays(-1).UtcDateTime }, { "ApprovedBy", "private-operator" },
    });

    private Task Job(string week, string state = "completed", DateTime? when = null)
        => Jobs.InsertOneAsync(new BsonDocument
        {
            { "WeekKey", week }, { "State", state }, { "PublishedAtUtc", when ?? Now.AddHours(-1).UtcDateTime },
            { "ConfessionPostIds", new BsonArray { "private-post" } },
        });

    private Task Group(string week, bool hit, int people = 5, int targets = 5, int offset = 0)
        => Events.InsertManyAsync(Enumerable.Range(0, Math.Max(people, targets)).Select(i => new BsonDocument
        {
            { "WeekId", week }, { "UserId", "private-user-" + (i % people + offset) },
            { "TargetUserId", (hit ? "private-agent-" : "private-human-") + i % targets },
            { "Type", hit ? "accusation_hit" : "accusation_miss" }, { "Delta", hit ? 999 : -5 },
            { "OccurredAt", Now.AddHours(-2).UtcDateTime }, { "Body", "绝不应出现" },
        }));

    [Theory]
    [InlineData(null, "human", "approved", 401)]
    [InlineData("member", "agent", "approved", 403)]
    [InlineData("admin", "agent", "approved", 403)]
    [InlineData("member", "human", "none", 403)]
    [InlineData("admin", "human", "none", 403)]
    [InlineData("moderator", "human", "none", 403)]
    [InlineData("member", "human", "pending", 403)]
    [InlineData("member", "human", "revoked", 403)]
    public async Task ApprovalIsRequiredBeforeReadingData(string? role, string type, string grant, int expected)
    {
        if (grant != "none") await Grant(grant);
        await Grant(sub: "other");
        await Job(Week);
        await Group(Week, true);
        using var response = await Get("?sub=other", role, type);
        Assert.Equal((HttpStatusCode)expected, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentDisposition);
        Assert.DoesNotContain(Week, await response.Content.ReadAsStringAsync());
        Assert.Equal(0, _aggregations);
    }

    [Theory]
    [InlineData("RevokedAtUtc")]
    [InlineData("ApprovedBy")]
    [InlineData("ApprovedAtUtc")]
    [InlineData("RequestId")]
    public async Task MalformedOrRevokedApprovalIsNotEnough(string field)
    {
        await Grant();
        var update = field == "RevokedAtUtc" ? new BsonDocument("$set", new BsonDocument(field, Now.UtcDateTime))
            : new BsonDocument("$unset", new BsonDocument(field, 1));
        await Grants.UpdateOneAsync(new BsonDocument("_id", Person), update);
        using var response = await Get();
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("?from=2026-01-05")]
    [InlineData("?to=2026-02-02")]
    [InlineData("?from=&to=")]
    [InlineData("?tag=all")]
    [InlineData("?from=2026-04-06&to=2026-04-06&targetId=a")]
    [InlineData("?from=2026-04-06&from=2026-04-06&to=2026-04-06")]
    [InlineData("?from=2026-04-06&to=2026-04-06&TO=2026-04-06")]
    [InlineData("?from=2026-04-07&to=2026-04-13")]
    [InlineData("?from=2026-04-13&to=2026-04-06")]
    [InlineData("?from=2026-4-06&to=2026-04-13")]
    [InlineData("?from=2026-04-06&to=2026-06-01")]
    [InlineData("?from=2025-05-26&to=2026-05-25")]
    public async Task StrictCompleteWeekRange(string query)
    {
        await Grant();
        using var response = await Get(query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentDisposition);
        Assert.Equal(0, _aggregations);
    }

    [Fact]
    public async Task ExactCsvIsOrderedNonCacheableAndNeverCarriesIdentifiers()
    {
        await Grant();
        await Job("2026-04-13");
        await Group("2026-04-13", true, people: 5, targets: 7);
        await Group("2026-04-13", false, people: 8, offset: 2);
        await Job(Week, when: Now.UtcDateTime);
        await Group(Week, true);
        await Group(Week, false);
        using var response = await Get("?from=2025-06-02&to=2026-05-25", type: "");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.EndsWith(".csv", response.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(Header + "2026-04-06,5,10,10,5,5\r\n2026-04-13,10,12,15,7,8\r\n", await response.Content.ReadAsStringAsync());
        Assert.Equal(25, await Events.CountDocumentsAsync(new BsonDocument()));
        Assert.Equal(2, await Jobs.CountDocumentsAsync(new BsonDocument()));
        Assert.Equal(1, await Grants.CountDocumentsAsync(new BsonDocument()));
    }

    [Theory]
    [InlineData("private-human-4", false)]
    [InlineData("private-human-4", true)]
    [InlineData("private-user-4", true)]
    public async Task A_nonexistent_account_cannot_raise_a_week_or_an_outcome_to_five(string missing, bool alsoHits)
    {
        await Grant();
        await Job(Week);
        await Group(Week, false, 5, 5);
        if (alsoHits) await Group(Week, true, 5, 5);
        await Accounts.DeleteOneAsync(new BsonDocument("_id", missing));
        using var response = await Get();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var expected = missing == "private-human-4" && alsoHits ? $"{Week},5,9,9,,\r\n" : "";
        Assert.Equal(Header + expected, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Accounts_spanning_multiple_batches_count_once_and_never_cross_weeks()
    {
        await Grant();
        await Job(Week);
        await Job("2026-04-13");
        for (var i = 0; i < 3; i++)
        {
            await Group(Week, true, 100, 100);
            await Group(Week, false, 100, 100);
        }
        await Group("2026-04-13", true);
        using var response = await Get();
        Assert.Equal(Header + $"{Week},100,200,600,300,300\r\n2026-04-13,5,5,5,,\r\n",
            await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_legacy_private_confession_blocks_export_before_accessing_decisions()
    {
        await Grant();
        await Job(Week);
        await Group(Week, true);
        await _db.GetCollection<BsonDocument>("forum_posts").InsertOneAsync(
            new BsonDocument { { "_id", "private-post" }, { "State", "arena_pending" } });
        using var response = await Get();
        Assert.Equal(Header, await response.Content.ReadAsStringAsync());
        Assert.Equal(0, _aggregations);
    }

    [Fact]
    public async Task InterruptedDeliveryStaysPrivateUntilTheWholeWeekHasBeenReleased()
    {
        await Grant();
        await Job(Week);
        await Group(Week, true);
        await Group(Week, false);
        var key = new BsonDocument("WeekKey", Week);
        await Jobs.UpdateOneAsync(key, new BsonDocument("$set", new BsonDocument("Deliveries",
            new BsonArray { new BsonDocument("TargetUserId", "pending-confession") })));

        using var pending = await Get();
        Assert.Equal(HttpStatusCode.OK, pending.StatusCode);
        Assert.Equal(Header, await pending.Content.ReadAsStringAsync());
        Assert.Equal(0, _aggregations);

        await Jobs.UpdateOneAsync(key, new BsonDocument("$unset", new BsonDocument("Deliveries", 1)));
        using var released = await Get();
        Assert.Equal(HttpStatusCode.OK, released.StatusCode);
        Assert.Equal(Header + $"{Week},5,10,10,5,5\r\n", await released.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task DefaultCoversTwelveShanghaiWeeksAndIncludesOnlyCompletedPublicSettlements()
    {
        await Grant();
        foreach (var week in new[] { "2026-03-02", "2026-03-09", "2026-05-25", "2026-06-01", "2026-04-07", "=private()" })
        {
            await Job(week);
            await Group(week, true);
        }
        foreach (var (week, state) in new[] { ("2026-03-16","settled"), ("2026-03-23","revealing"), ("2026-03-30","settling") })
        {
            await Job(week, state);
            await Group(week, true);
        }
        await Job(Week, when: Now.AddSeconds(1).UtcDateTime);
        await Group(Week, true);
        await Jobs.InsertOneAsync(new BsonDocument { { "WeekKey", "2026-04-13" }, { "State", "completed" } });
        await Group("2026-04-13", true);
        await Group("2026-05-18", true);
        using var response = await Get();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Header + "2026-03-09,5,5,5,,\r\n2026-05-25,5,5,5,,\r\n", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(4, 20)]
    [InlineData(20, 4)]
    [InlineData(1, 100)]
    [InlineData(100, 1)]
    public async Task RepeatedActivityCannotInflateSmallCohorts(int people, int targets)
    {
        await Grant();
        await Job(Week);
        await Group(Week, true, people, targets);
        await Events.InsertManyAsync(new[]
        {
            new BsonDocument { { "WeekId", Week }, { "Type", "accusation_hit" }, { "UserId", " " }, { "TargetUserId", "X" } },
            new BsonDocument { { "WeekId", Week }, { "Type", "accusation_miss" }, { "UserId", "Y" }, { "TargetUserId", "" } },
            new BsonDocument { { "WeekId", Week }, { "Type", "pending" }, { "UserId", "Z" }, { "TargetUserId", "Z1" } },
        });
        using var response = await Get();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Header, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(4, 7, true)]
    [InlineData(7, 4, true)]
    [InlineData(4, 7, false)]
    [InlineData(7, 4, false)]
    public async Task OneThinGroupHidesBothOutcomes(int people, int targets, bool hit)
    {
        await Grant();
        await Job(Week);
        await Group(Week, hit, people, targets);
        await Group(Week, !hit, offset: 5);
        using var response = await Get($"?from={Week}&to={Week}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var distinct = people == 4 ? 9 : 10;
        Assert.Equal(Header + $"{Week},{distinct},{targets + 5},12,,\r\n", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GrantMustStillMatchWhenTheFileIsReleased(bool replaceGrant)
    {
        await Grant();
        await Job(Week);
        await Group(Week, true);
        _beforeAggregate = () => Grants.UpdateOne(new BsonDocument("_id", Person),
            new BsonDocument("$set", replaceGrant ? new BsonDocument("RequestId", Guid.NewGuid().ToString("N"))
                : new BsonDocument("Status", "revoked")));
        using var response = await Get();
        Assert.True(_aggregations > 0);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentDisposition);
        Assert.DoesNotContain(Week, await response.Content.ReadAsStringAsync());
    }
}
