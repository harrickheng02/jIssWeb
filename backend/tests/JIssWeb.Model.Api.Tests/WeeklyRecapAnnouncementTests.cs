using System.Net;
using System.Text.Json;
using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

// 使用独立临时库，不污染既有空公告和个人中心测试的固定数据。
public sealed class WeeklyRecapAnnouncementTests(ForumAnnouncementsEmptyIntegrationFixture fixture) :
    IClassFixture<ForumAnnouncementsEmptyIntegrationFixture>, IAsyncLifetime
{
    private const string Week = "2024-12-16";
    private IMongoDatabase Db => fixture.Factory.Services.GetRequiredService<IMongoClient>().GetDatabase(fixture.DatabaseName);
    private IMongoCollection<BsonDocument> Jobs => Db.GetCollection<BsonDocument>(ArenaMongoSetup.RevealJobsCollectionName);
    private IMongoCollection<ForumAnnouncementRecord> Announcements =>
        Db.GetCollection<ForumAnnouncementRecord>(ForumMongoSetup.AnnouncementsCollectionName);
    private static readonly DateTime Published = new(2024, 12, 27, 14, 0, 0, DateTimeKind.Utc);

    public async Task InitializeAsync()
    {
        await Jobs.DeleteManyAsync(new BsonDocument());
        await Announcements.DeleteManyAsync(Builders<ForumAnnouncementRecord>.Filter.Empty);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task Seed(string week = Week, DateTime? date = null, string state = "completed", bool delivering = false)
    {
        var job = new BsonDocument
        {
            { "_id", Guid.NewGuid().ToString("N") }, { "WeekKey", week }, { "State", state },
            { "PublishedAtUtc", date ?? Published }, { "ProcessedCount", 312 },
            { "ConfessionPostIds", new BsonArray { "private-post" } },
        };
        if (delivering) job["Deliveries"] = new BsonArray { "private-recipient" };
        return Jobs.InsertOneAsync(job);
    }

    private async Task<JsonElement[]> List(int limit = 5)
    {
        using var response = await fixture.Client.GetAsync("/api/forum/announcements?limit=" + limit);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromSeconds(60), response.Headers.CacheControl?.MaxAge);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private-", json);
        Assert.DoesNotContain("312", json);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("data").EnumerateArray().Select(x => x.Clone()).ToArray();
    }

    [Fact]
    public async Task ReleaseIsVisibleOnlyAfterDeliveryAndDoesNotWriteAnnouncementsOnRead()
    {
        await Seed(delivering: true);
        await Seed("2024-12-23", state: "revealing");
        await Seed("2024-12-30", date: DateTime.UtcNow.AddHours(1));
        await Seed("2024-12-31"); // 日期并非周一
        await Seed("2999-12-30");
        Assert.Empty(await List());
        await Jobs.UpdateOneAsync(new BsonDocument("WeekKey", Week), new BsonDocument("$unset", new BsonDocument("Deliveries", 1)));
        var notice = Assert.Single(await List());
        Assert.Equal("/arena/weekly?week=" + Week, notice.GetProperty("linkUrl").GetString());
        Assert.Contains("图灵场周报", notice.GetProperty("title").GetString());
        Assert.False(notice.GetProperty("pinned").GetBoolean());
        Assert.Equal(Published, notice.GetProperty("publishedAtUtc").GetDateTime());
        Assert.Equal(notice.GetRawText(), Assert.Single(await List()).GetRawText());
        Assert.Equal(0, await Announcements.CountDocumentsAsync(Builders<ForumAnnouncementRecord>.Filter.Empty));
    }

    [Fact]
    public async Task A_legacy_batch_with_unreleased_notices_cannot_replace_an_earlier_announcement()
    {
        await Seed();
        await Seed("2024-12-23");
        var newest = await Jobs.Find(new BsonDocument("WeekKey", "2024-12-23")).SingleAsync();
        var notices = Db.GetCollection<BsonDocument>(ForumMongoSetup.NotificationsCollectionName);
        var pending = new BsonDocument("BatchId", newest["_id"]);
        await notices.InsertOneAsync(pending);
        try
        {
            Assert.Equal("/arena/weekly?week=" + Week, Assert.Single(await List()).GetProperty("linkUrl").GetString());
        }
        finally { await notices.DeleteOneAsync(new BsonDocument("_id", pending["_id"])); }
    }

    [Fact]
    public async Task OptionalRecapFailureDoesNotReplaceForumNotices()
    {
        await Announcements.InsertOneAsync(new ForumAnnouncementRecord { Id = "kept", PublishedAtUtc = Published });
        var client = new Mock<IMongoClient>();
        var database = new Mock<IMongoDatabase>();
        database.Setup(db => db.GetCollection<ForumAnnouncementRecord>(ForumMongoSetup.AnnouncementsCollectionName, null))
            .Returns(Announcements);
        database.Setup(db => db.GetCollection<BsonDocument>(ArenaMongoSetup.RevealJobsCollectionName, null))
            .Throws(new MongoException("unavailable"));
        client.Setup(c => c.GetDatabase(fixture.DatabaseName, null)).Returns(database.Object);
        var controller = new ForumAnnouncementsController(client.Object,
            Microsoft.Extensions.Options.Options.Create(new MongoSettings { DatabaseName = fixture.DatabaseName }))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var action = await controller.List();
        var json = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(action.Result).Value);
        Assert.Contains("kept", json);
        Assert.DoesNotContain("unavailable", json);
        database.Verify(db => db.GetCollection<BsonDocument>(ArenaMongoSetup.RevealJobsCollectionName, null), Times.Once);
    }

    [Fact]
    public async Task PinnedAndNewerEntriesKeepPriorityAndEarlierBackfillsDoNotReplaceTheLatestReport()
    {
        await Seed();
        await Seed("2024-12-09", date: Published.AddDays(5));
        await Announcements.InsertManyAsync([
            new() { Id = "pinned", Pinned = true, PublishedAtUtc = Published.AddDays(-1) },
            new() { Id = "old", PublishedAtUtc = Published.AddDays(-2) },
            new() { Id = "new", PublishedAtUtc = Published.AddDays(1) },
        ]);
        var all = await List();
        Assert.Equal(4, all.Length);
        Assert.Equal("pinned", all[0].GetProperty("id").GetString());
        Assert.Equal("new", all[1].GetProperty("id").GetString());
        Assert.Equal("/arena/weekly?week=" + Week, all[2].GetProperty("linkUrl").GetString());
        Assert.Equal("old", all[3].GetProperty("id").GetString());
        foreach (var limit in new[] { 1, 2, 3 })
            Assert.Equal(all.Take(limit).Select(x => x.GetRawText()), (await List(limit)).Select(x => x.GetRawText()));
    }
}
