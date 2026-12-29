using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using JIssWeb.Common.Security;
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

[CollectionDefinition("DiscussionReminders", DisableParallelization = true)]
public sealed class DiscussionReminderCollection : ICollectionFixture<DiscussionReminderFixture>;

public sealed class DiscussionReminderFixture : IAsyncLifetime
{
    private MongoDbRunner _runner = null!;
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;
    public IMongoDatabase Db { get; private set; } = null!;
    public Mock<IContentModerator> Classifier { get; } = new();
    public Mock<IUserSanctionClient> Sanctions { get; } = new();
    public IMongoCollection<ForumPostRecord> Posts => Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
    public IMongoCollection<ForumReplyRecord> Replies => Db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
    public IMongoCollection<InAppNotificationRecord> Notices => Db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);
    public static string NewId() => ObjectId.GenerateNewId().ToString();

    public Task InitializeAsync()
    {
        _runner = MongoDbRunner.Start();
        Db = new MongoClient(_runner.ConnectionString).GetDatabase("reminders_" + NewId());
        Sanctions.Setup(s => s.GetForumSanctionStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ForumSanctionStatusResult { IsMuted = false });
        Classifier.Setup(c => c.ClassifyAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string? _, string body, CancellationToken _) => body switch
            {
                "普通正文" => ModerationVerdict.Ok,
                "待审正文" => new ModerationVerdict("spam", 0.98, "广告"),
                _ => new ModerationVerdict(body.StartsWith("语气") ? "heated_language" : "personal_attack",
                    0.94, "private-upstream-text", "private-profile"),
            });
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("Mongo:ConnectionString", _runner.ConnectionString);
            b.UseSetting("Mongo:DatabaseName", Db.DatabaseNamespace.DatabaseName);
            b.UseSetting("Forum:Boards:0:Id", "general");
            b.UseSetting("Forum:Boards:0:Title", "综合");
            b.UseSetting("Forum:Boards:1:Id", "other");
            b.UseSetting("Forum:Boards:1:Title", "其他");
            b.UseSetting("Forum:Boards:2:Id", "alias1");
            b.UseSetting("Forum:Boards:2:Title", "同名");
            b.UseSetting("Forum:Boards:3:Id", "alias2");
            b.UseSetting("Forum:Boards:3:Title", "同名");
            b.UseSetting("Forum:PostRateLimit:MaxPosts", "500");
            b.UseSetting("Forum:PostRateLimit:MaxReplies", "500");
            b.UseSetting("Forum:RateLimit:UseRedis", "false");
            b.UseSetting("Forum:ContentModeration:Enabled", "true");
            b.UseSetting("Forum:ContentModeration:RemindersEnabled", "true");
            b.ConfigureTestServices(services =>
            {
                services.RemoveAll<IConnectionMultiplexer>();
                services.AddSingleton(Mock.Of<IConnectionMultiplexer>());
                services.RemoveAll<IUserSanctionClient>();
                services.AddSingleton(Sanctions.Object);
                services.RemoveAll<IContentModerator>();
                services.AddSingleton(Classifier.Object);
            });
        });
        Client = Factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        _runner.Dispose();
    }

    public async Task<JsonElement> Send(string sub, string url, object? body = null, HttpMethod? method = null,
        HttpStatusCode status = HttpStatusCode.OK, string role = ForumRoleClaim.Member, string[]? boards = null)
    {
        using var req = new HttpRequestMessage(method ?? (body is null ? HttpMethod.Get : HttpMethod.Post), url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (sub.Length > 0)
        {
            var token = boards is null ? JwtTestTokens.CreateAccessToken(sub, role) : JwtTestTokens.CreateAccessToken(sub, role, boards);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        using var response = await Client.SendAsync(req);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode, $"{url} expected {status}, got {response.StatusCode}: {text}");
        if (string.IsNullOrEmpty(text)) return default;
        using var doc = JsonDocument.Parse(text);
        if (status != HttpStatusCode.OK) return doc.RootElement.Clone();
        Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
        return doc.RootElement.GetProperty("data").Clone();
    }

    public async Task<HttpStatusCode> Status(string sub, string url, object body,
        string role = ForumRoleClaim.Member, string[]? boards = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        var token = boards is null ? JwtTestTokens.CreateAccessToken(sub, role) : JwtTestTokens.CreateAccessToken(sub, role, boards);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await Client.SendAsync(req);
        return res.StatusCode;
    }

    public async Task<string> Post(string author, string text = "提醒正文", string boardId = "general")
    {
        var result = await Send(author, "/api/forum/posts", new { title = "主题", body = text, boardId });
        Assert.Equal("published", result.GetProperty("state").GetString());
        return result.GetProperty("id").GetString()!;
    }

    public Task<InAppNotificationRecord> Notice(string author) =>
        Notices.Find(n => n.RecipientSubId == author && n.Type == "DiscussionReminder").SingleAsync();

    public Task Validate(string collection, BsonDocument rule) => Db.RunCommandAsync<BsonDocument>(
        new BsonDocument { { "collMod", collection }, { "validator", rule } });
}
