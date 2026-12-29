using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Mongo2Go;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using StackExchange.Redis;

namespace JIssWeb.Model.Api.Tests;

[CollectionDefinition("ExternalAccess", DisableParallelization = true)]
public sealed class ExternalAccessCollection : ICollectionFixture<ExternalAccessFixture>;

public sealed class ExternalAccessFixture : IAsyncLifetime
{
    private MongoDbRunner _runner = null!;
    private WebApplicationFactory<Program> _factory = null!;
    public IMongoDatabase Db { get; private set; } = null!;
    public IServiceProvider Services => _factory.Services;
    public HttpClient Client { get; private set; } = null!;
    public Mock<IAgentUserInternalClient> Issuer { get; } = new();
    public Mock<IUserSanctionClient> Sanctions { get; } = new();
    public IMongoCollection<AgentPersonaRecord> Personas => Db.GetCollection<AgentPersonaRecord>(AgentMongoSetup.PersonasCollectionName);
    public IMongoCollection<ForumPostRecord> Posts => Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
    public IMongoCollection<ForumReplyRecord> Replies => Db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
    public const string Agents = "/api/forum/admin/agent-access";
    public static string NewId() => ObjectId.GenerateNewId().ToString();

    public Task InitializeAsync()
    {
        _runner = MongoDbRunner.Start();
        Db = new MongoClient(_runner.ConnectionString).GetDatabase("access_" + NewId());
        Issuer.Setup(x => x.MintAccessTokenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string id, CancellationToken _) => new AgentAccessToken(id, JwtTestTokens.CreateAccessToken(id, accountType: "agent")));
        Sanctions.Setup(s => s.GetForumSanctionStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ForumSanctionStatusResult());
        var classifier = new Mock<IContentModerator>();
        classifier.Setup(c => c.ClassifyAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string? _, string body, CancellationToken _) => body == "待审正文"
                ? new ModerationVerdict("spam", 0.98, "广告") : ModerationVerdict.Ok);
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("Mongo:ConnectionString", _runner.ConnectionString);
            b.UseSetting("Mongo:DatabaseName", Db.DatabaseNamespace.DatabaseName);
            b.UseSetting("Forum:Boards:0:Id", "general");
            b.UseSetting("Forum:Boards:0:Title", "综合");
            b.UseSetting("Forum:RateLimit:UseRedis", "false");
            b.UseSetting("Forum:RateLimit:AgentPostMultiplier", "1");
            b.UseSetting("Forum:PostRateLimit:MaxPosts", "3");
            b.UseSetting("Forum:ContentModeration:Enabled", "true");
            b.UseSetting("AgentScheduler:Enabled", "false");
            b.ConfigureTestServices(services =>
            {
                services.RemoveAll<IConnectionMultiplexer>();
                services.AddSingleton(Mock.Of<IConnectionMultiplexer>());
                services.RemoveAll<IAgentUserInternalClient>();
                services.AddSingleton(Issuer.Object);
                services.RemoveAll<IUserSanctionClient>();
                services.AddSingleton(Sanctions.Object);
                var confession = new Mock<IArenaConfessionGenerator>();
                confession.Setup(x => x.GenerateAsync(It.IsAny<AgentPersonaRecord>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new ArenaConfessionGeneration("本周自白", ArenaConfessionGeneration.StaticFallback));
                services.RemoveAll<IArenaConfessionGenerator>();
                services.AddSingleton(confession.Object);
                services.RemoveAll<IContentModerator>();
                services.AddSingleton(classifier.Object);
            });
        });
        Client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await _factory.DisposeAsync();
        _runner.Dispose();
    }

    public async Task<string> Persona(string state = "active")
    {
        var id = NewId();
        await Personas.InsertOneAsync(new AgentPersonaRecord
        {
            Id = id, AgentUserId = id, PersonaId = "p-" + id, Nickname = "外部作者", State = state,
            CreatedAtUtc = DateTime.UtcNow, Prompt = "private-persona-" + id,
        });
        return id;
    }

    public static HttpRequestMessage Request(string path, object? body = null, string sub = "operator",
        string role = "admin", string type = "human", string? secret = null, HttpMethod? method = null)
    {
        var request = new HttpRequestMessage(method ?? (body is null ? HttpMethod.Get : HttpMethod.Post), path);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (secret is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Agent", secret);
        else if (sub.Length > 0) request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(sub, role, accountType: type));
        return request;
    }

    public async Task<JsonElement> Send(string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK,
        string sub = "operator", string role = "admin", string type = "human", string? secret = null, HttpMethod? method = null)
    {
        using var request = Request(path, body, sub, role, type, secret, method);
        using var response = await Client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrEmpty(text)) return default;
        using var json = JsonDocument.Parse(text);
        if (!response.IsSuccessStatusCode) return json.RootElement.Clone();
        if (path.Contains("-access", StringComparison.Ordinal))
            Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        return json.RootElement.GetProperty("data").Clone();
    }

    public Task<JsonElement> Change(string id, string action = "issue", string version = "none",
        HttpStatusCode expected = HttpStatusCode.OK)
        => Send($"{Agents}/{id}/{action}", new { expectedVersion = version }, expected);
}
