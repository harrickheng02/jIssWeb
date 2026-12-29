using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

[Collection("ForumAntiSpam")]
public sealed class MyInquiryInboxTests(ForumAntiSpamIntegrationFixture fx)
{
    private const string Path = "/api/arena/skills/inquiries";
    private readonly string _viewer = "personal-" + ObjectId.GenerateNewId();
    private IMongoDatabase Db => fx.Factory.Services.GetRequiredService<IMongoClient>().GetDatabase(fx.DatabaseName);
    private IMongoCollection<ArenaInquiryTaskRecord> Tasks => Db.GetCollection<ArenaInquiryTaskRecord>("arena_inquiry_tasks");
    private IMongoCollection<ForumPostRecord> Posts => Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);

    private async Task<string> Add(DateTime deadline, string state = "published", bool responded = false,
        bool locked = false, bool legacy = false, string? recipient = null, string? author = null, string? body = null)
    {
        var id = ObjectId.GenerateNewId().ToString();
        await Tasks.InsertOneAsync(new ArenaInquiryTaskRecord
        {
            TargetUserId = recipient ?? _viewer, InquiryPostId = id, CreatedAtUtc = deadline.AddDays(-1),
            RespondByUtc = deadline, Responded = responded, NotificationPending = true,
        });
        if (state != "missing")
            await Posts.InsertOneAsync(new ForumPostRecord
            {
                Id = id, Title = legacy ? "公开质询" : "新标题", Body = body ?? "你怎么看？",
                State = state, RepliesLocked = locked, AuthorSubId = author ?? "sender-internal", IsInquiry = !legacy,
                CreatedAtUtc = deadline.AddDays(-1), ModerationFlag = "internal-only",
            });
        return id;
    }

    private Task AddReply(string id, string author, string state, DateTime? submitted = null) =>
        Db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName).InsertOneAsync(new ForumReplyRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), PostId = id, AuthorSubId = author, Body = "不应出现在质询列表的回复",
            CreatedAtUtc = submitted ?? DateTime.UtcNow, State = state,
        });

    private async Task<HttpResponseMessage> Read(string query = "", string? viewer = null, string role = "member")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Path + query);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(viewer ?? _viewer, role));
        return await fx.Client.SendAsync(request);
    }

    private async Task<JsonElement> Page(string query = "", string? viewer = null, string role = "member")
    {
        using var response = await Read(query, viewer, role);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(_viewer, json);
        Assert.DoesNotContain("sender-internal", json);
        Assert.DoesNotContain("internal-only", json);
        Assert.DoesNotContain("不应出现在质询列表的回复", json);
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
        var data = doc.RootElement.GetProperty("data");
        foreach (var item in data.GetProperty("items").EnumerateArray())
            Assert.Equal(new[] { "postId", "question", "respondByUtc", "status" },
                item.EnumerateObject().Select(x => x.Name).Order());
        return data.Clone();
    }

    private static string? Cursor(JsonElement page) =>
        page.TryGetProperty("nextCursor", out var cursor) ? cursor.GetString() : null;
    private static string[] Values(JsonElement page, string field = "postId") =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty(field).GetString()!).ToArray();

    [Fact]
    public async Task Only_the_recipient_can_read_the_inbox_and_reading_does_not_acknowledge_a_notice()
    {
        var deadline = DateTime.UtcNow.AddHours(1);
        var id = await Add(deadline, legacy: true);
        var task = await Tasks.Find(t => t.InquiryPostId == id).SingleAsync();
        var notices = Db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);
        await notices.InsertOneAsync(new InAppNotificationRecord
        {
            Id = task.Id, RecipientSubId = _viewer, ActorSubId = "sender-internal",
            PostId = id, Type = InAppNotificationTypes.ArenaInquiry, CreatedAtUtc = DateTime.UtcNow,
        });
        using var guest = await fx.Client.GetAsync(Path);
        Assert.Equal(HttpStatusCode.Unauthorized, guest.StatusCode);
        foreach (var role in new[] { "member", "moderator", "admin" })
        {
            var foreign = await Page("?targetUserId=" + _viewer, "other-" + _viewer, role);
            Assert.Empty(Values(foreign));
            using var cursor = await Read("?after=" + id, "other-" + _viewer, role);
            Assert.Equal(HttpStatusCode.BadRequest, cursor.StatusCode);
        }
        var mine = await Page();
        Assert.Equal(new[] { id }, Values(mine));
        Assert.DoesNotContain(task.Id, mine.GetRawText());
        Assert.Equal(deadline, mine.GetProperty("items")[0].GetProperty("respondByUtc").GetDateTime(), TimeSpan.FromMilliseconds(1));
        Assert.Null((await notices.Find(n => n.Id == task.Id).SingleAsync()).ReadAtUtc);
        Assert.Equal(0, (await Posts.Find(p => p.Id == id).SingleAsync()).ViewCount);
        Assert.True((await Tasks.Find(t => t.Id == task.Id).SingleAsync()).NotificationPending);
        await notices.UpdateOneAsync(n => n.Id == task.Id, Builders<InAppNotificationRecord>.Update.Set(n => n.ReadAtUtc, DateTime.UtcNow));
        Assert.Equal(new[] { id }, Values(await Page()));
    }

    [Fact]
    public async Task Only_public_questions_fill_each_page_and_tied_deadlines_are_stable()
    {
        var now = DateTime.UtcNow;
        var ids = new List<string>();
        foreach (var state in new[] { "draft", "pending_review", "arena_pending", "deleted", "missing" })
            ids.Add(await Add(now.AddMinutes(10), state));
        await Add(now.AddMinutes(11), recipient: "unrelated");
        await Add(now.AddMinutes(11), author: _viewer);
        var tie = now.AddHours(1);
        var firstId = await Add(tie, body: "  第一行\n第二行  ");
        var secondId = await Add(tie);
        var thirdId = await Add(tie, legacy: true);
        var lastId = await Add(now.AddHours(2));
        var first = await Page("?size=2");
        Assert.Equal(new[] { firstId, secondId }, Values(first));
        Assert.Equal("第一行 第二行", Values(first, "question")[0]);
        Assert.Equal(secondId, Cursor(first));
        await Add(now.AddMinutes(20));
        // A reply between requests moves the cursor out of the active category.
        await Tasks.UpdateOneAsync(t => t.InquiryPostId == secondId,
            Builders<ArenaInquiryTaskRecord>.Update.Set(t => t.Responded, true));
        var next = await Page("?size=2&after=" + Cursor(first));
        Assert.Equal(new[] { thirdId, lastId }, Values(next));
        Assert.Null(Cursor(next));
        foreach (var hidden in ids)
        {
            using var invalid = await Read("?after=" + hidden);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        await Posts.UpdateOneAsync(p => p.Id == thirdId, Builders<ForumPostRecord>.Update.Set(p => p.State, "deleted"));
        Assert.DoesNotContain(thirdId, Values(await Page()));
    }

    [Fact]
    public async Task Pending_own_replies_and_locked_posts_are_distinguished_from_actual_answers()
    {
        var now = DateTime.UtcNow;
        var locked = await Add(now.AddHours(2), locked: true);
        var pending = await Add(now.AddHours(1));
        var available = await Add(now.AddMinutes(30), body: new string('问', 300));
        var answered = await Add(now.AddMinutes(-30), responded: true);
        var recentAnswer = await Add(now.AddHours(3), responded: true);
        var expired = await Add(now.AddHours(-4));
        var near = await Add(now.AddMinutes(-1));
        await AddReply(available, "other", "pending_review");
        await AddReply(available, _viewer, "deleted");
        await AddReply(pending, _viewer, "pending_review");
        var active = await Page("?scope=active");
        Assert.Equal(new[] { available, pending, locked }, Values(active));
        Assert.Equal(new[] { "open", "reviewing", "locked" }, Values(active, "status"));
        Assert.Equal(201, Values(active, "question")[0].Length);
        var history = await Page("?scope=answered&size=1");
        Assert.Equal(new[] { recentAnswer }, Values(history));
        Assert.Equal("answered", Values(history, "status").Single());
        Assert.Equal(new[] { answered }, Values(await Page("?scope=answered&after=" + Cursor(history))));
        var ended = await Page("?scope=expired");
        Assert.Equal(new[] { near, expired }, Values(ended));
        Assert.All(Values(ended, "status"), status => Assert.Equal("expired", status));
    }

    [Fact]
    public async Task Expired_questions_identify_only_my_own_on_time_pending_submission()
    {
        var deadline = DateTime.UtcNow.AddHours(-2);
        var early = await Add(deadline);
        var late = await Add(deadline);
        var other = await Add(deadline);
        await AddReply(early, _viewer, "pending_review", deadline.AddHours(1));
        await AddReply(early, _viewer, "pending_review", deadline.AddMilliseconds(-1));
        await AddReply(late, _viewer, "pending_review", deadline);
        await AddReply(other, _viewer, "deleted", deadline.AddMinutes(-30));
        await AddReply(other, "another-reader", "pending_review", deadline.AddMinutes(-30));

        var expired = await Page("?scope=expired");
        Assert.Equal(new[] { other, late, early }, Values(expired));
        Assert.Equal(new[] { "expired", "expired", "reviewing" }, Values(expired, "status"));
        Assert.Empty(Values(await Page("?scope=answered")));
    }

    [Theory]
    [InlineData("?size=0")]
    [InlineData("?size=51")]
    [InlineData("?scope=other")]
    [InlineData("?after=missing")]
    public async Task Invalid_parameters_do_not_return_private_rows(string query)
    {
        using var invalid = await Read(query);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("INVALID_INQUIRY_PAGE", await invalid.Content.ReadAsStringAsync());
    }
}
