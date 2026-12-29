using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

[Collection("ForumNotifications")]
public sealed class NotificationCategoryTests(ForumNotificationsIntegrationFixture fx)
{
    private const string Path = "/api/forum/notifications";
    private readonly string _owner = "recipient-" + ObjectId.GenerateNewId();
    private readonly DateTime _now = DateTime.UtcNow;
    private IMongoCollection<InAppNotificationRecord> Notices =>
        fx.Factory.Services.GetRequiredService<IMongoClient>().GetDatabase(fx.DatabaseName)
            .GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);

    private InAppNotificationRecord Notice(string type, bool read = false, string? recipient = null,
        bool? released = null) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(), Type = type, RecipientSubId = recipient ?? _owner,
        ActorSubId = "actor", PostId = ObjectId.GenerateNewId().ToString(), PostTitle = "一个话题", CreatedAtUtc = _now,
        BatchId = released.HasValue ? "internal-batch" : null, ReleasedAtUtc = released is true ? _now : null,
        ReadAtUtc = read ? _now.AddMinutes(-2) : null,
    };

    private async Task<HttpResponseMessage> Send(string suffix, bool write = false)
    {
        using var request = new HttpRequestMessage(write ? HttpMethod.Post : HttpMethod.Get, Path + suffix);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(_owner, "admin"));
        return await fx.Client.SendAsync(request);
    }

    private async Task<JsonElement> Read(string query)
    {
        using var response = await Send(query);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("internal-batch", body);
        Assert.DoesNotContain(_owner, body);
        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("data").Clone();
    }

    private static string[] Ids(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("id").GetString()!).ToArray();

    [Fact]
    public async Task Counts_are_for_the_whole_released_inbox_and_filters_precede_pagination()
    {
        var first = Notice("ReplyToPost");
        var second = Notice("ReplyToPost");
        var read = Notice("ReplyToPost", read: true);
        var warning = Notice("ForumWarning");
        var resolved = Notice("ReportResolved");
        var acknowledged = Notice("ReportAcknowledged");
        var question = Notice("ArenaInquiry");
        var reward = Notice("ArenaRevealHit", released: true);
        var pending = Notice("ArenaRevealHit", released: false);
        var other = Notice("ReplyToPost", recipient: "other-" + _owner);
        await Notices.InsertManyAsync([first, second, read, warning, resolved, acknowledged, question, reward, pending, other]);

        var page = await Read("?category=replies&unreadOnly=true&pageSize=1&page=2&recipientSubId=elsewhere");
        Assert.Equal(new[] { first.Id }, Ids(page));
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        var counts = page.GetProperty("unreadCounts");
        Assert.Equal(5, counts.EnumerateObject().Count());
        Assert.Equal(7, counts.GetProperty("all").GetInt32());
        Assert.Equal(2, counts.GetProperty("replies").GetInt32());
        Assert.Equal(1, counts.GetProperty("inquiries").GetInt32());
        Assert.Equal(1, counts.GetProperty("rewards").GetInt32());
        Assert.Equal(3, counts.GetProperty("system").GetInt32());
        Assert.Equal(7, (await Read("/unread-count")).GetProperty("count").GetInt32());

        Assert.Equal(new[] { read.Id, second.Id, first.Id }, Ids(await Read("?category=replies")));
        Assert.Equal(new[] { acknowledged.Id, resolved.Id, warning.Id }, Ids(await Read("?category=system")));
        Assert.Equal(new[] { reward.Id }, Ids(await Read("?category=rewards")));
        Assert.Equal(new[] { question.Id }, Ids(await Read("?category=inquiries")));
        var all = await Read("");
        Assert.Equal(8, Ids(all).Length);
        Assert.Equal(Ids(all), Ids(await Read("?category=all")));
        Assert.Equal(counts.GetRawText(), all.GetProperty("unreadCounts").GetRawText());
        Assert.DoesNotContain(pending.Id, all.GetRawText());
        Assert.DoesNotContain(other.Id, all.GetRawText());
    }

    [Theory]
    [InlineData("replies", "ReplyToPost")]
    [InlineData("inquiries", "ArenaInquiry")]
    [InlineData("rewards", "ArenaRevealHit")]
    [InlineData("system", "ReportResolved")]
    public async Task Bulk_read_is_scoped_idempotent_and_cannot_touch_a_private_batch(string category, string type)
    {
        var kinds = new[] { "ReplyToPost", "ArenaInquiry", "ArenaRevealHit", "ReportAcknowledged", "ReportResolved", "ForumWarning" };
        var group = Enumerable.Range(0, 23).Select(_ => Notice(type, released: true)).ToArray();
        var others = kinds.Where(x => x != type).Select(x => Notice(x)).ToList();
        var pending = Notice(type, released: false);
        var foreign = Notice(type, recipient: "other-" + _owner);
        var already = Notice(type, read: true);
        await Notices.InsertManyAsync([..group, ..others, pending, foreign, already]);

        var action = "/categories/" + category + "/read";
        using var guest = await fx.Client.PostAsync(Path + action, null);
        Assert.Equal(HttpStatusCode.Unauthorized, guest.StatusCode);
        using var write = await Send(action + "?recipientSubId=" + foreign.RecipientSubId, true);
        write.EnsureSuccessStatusCode();
        var stamp = (await Notices.Find(n => n.Id == group[0].Id).SingleAsync()).ReadAtUtc;
        Assert.NotNull(stamp);
        using var repeat = await Send(action, true);
        repeat.EnsureSuccessStatusCode();
        var page = await Read("?category=" + category + "&unreadOnly=true");
        Assert.Empty(Ids(page));
        var remaining = category == "system" ? 3 : 5;
        Assert.Equal(remaining, page.GetProperty("unreadCounts").GetProperty("all").GetInt32());
        Assert.Equal(0, page.GetProperty("unreadCounts").GetProperty(category).GetInt32());
        Assert.Equal(stamp, (await Notices.Find(n => n.Id == group[0].Id).SingleAsync()).ReadAtUtc);
        Assert.Equal(already.ReadAtUtc!.Value, (await Notices.Find(n => n.Id == already.Id).SingleAsync()).ReadAtUtc!.Value,
            TimeSpan.FromMilliseconds(1));
        Assert.Null((await Notices.Find(n => n.Id == pending.Id).SingleAsync()).ReadAtUtc);
        Assert.Null((await Notices.Find(n => n.Id == foreign.Id).SingleAsync()).ReadAtUtc);

        using var all = await Send("/read-all", true);
        all.EnsureSuccessStatusCode();
        Assert.Equal(0, (await Read("/unread-count")).GetProperty("count").GetInt32());
        Assert.Null((await Notices.Find(n => n.Id == pending.Id).SingleAsync()).ReadAtUtc);
        await Notices.UpdateOneAsync(n => n.Id == pending.Id,
            Builders<InAppNotificationRecord>.Update.Set(n => n.ReleasedAtUtc, DateTime.UtcNow));
        Assert.Equal(new[] { pending.Id }, Ids(await Read("?category=" + category + "&unreadOnly=true")));
    }

    [Theory]
    [InlineData("?category=")]
    [InlineData("?category=replies&category=system")]
    [InlineData("?category=all&CATEGORY=all")]
    public async Task An_explicitly_empty_or_repeated_category_is_not_a_valid_filter(string query)
    {
        await Notices.InsertOneAsync(Notice("ForumWarning"));
        using var response = await Send(query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("INVALID_NOTIFICATION_CATEGORY", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Invalid_category_or_page_cannot_fall_back_to_all_or_overflow()
    {
        var notice = Notice("ForumWarning");
        await Notices.InsertOneAsync(notice);
        foreach (var category in new[] { "all", "wrong", "ReplyToPost" })
        {
            using var rejected = await Send("/categories/" + category + "/read", true);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Contains("INVALID_NOTIFICATION_CATEGORY", await rejected.Content.ReadAsStringAsync());
        }
        using var unknown = await Send("?category=other");
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        using var overflow = await Send("?page=2147483647&pageSize=50");
        Assert.Equal(HttpStatusCode.BadRequest, overflow.StatusCode);
        Assert.Null((await Notices.Find(n => n.Id == notice.Id).SingleAsync()).ReadAtUtc);
    }

    [Theory]
    [InlineData("published", "published", false, null)]
    [InlineData("published", "deleted", false, "postOnly")]
    [InlineData("published", "pending_review", false, "postOnly")]
    [InlineData("published", "missing", false, "postOnly")]
    [InlineData("published", "published", true, "postOnly")]
    [InlineData("pending_review", "published", false, "unavailable")]
    [InlineData("arena_pending", "published", false, "unavailable")]
    [InlineData("deleted", "published", false, "unavailable")]
    [InlineData("missing", "published", false, "unavailable")]
    public async Task A_link_requires_a_public_post_and_the_actual_public_child(
        string parent, string replyState, bool wrongParent, string? expected)
    {
        var db = Notices.Database;
        var notice = Notice("ReplyToPost");
        var replyId = ObjectId.GenerateNewId().ToString();
        notice.ReplyId = replyId;
        await Notices.InsertOneAsync(notice);
        if (parent != "missing")
            await db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName).InsertOneAsync(new ForumPostRecord
            {
                Id = notice.PostId, State = parent, Body = "原帖正文", AuthorSubId = _owner, CreatedAtUtc = _now,
            });
        if (replyState != "missing")
            await db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName).InsertOneAsync(new ForumReplyRecord
            {
                Id = replyId, State = replyState, Body = "回复正文", AuthorSubId = "actor", CreatedAtUtc = _now,
                PostId = wrongParent ? "another-thread" : notice.PostId,
            });

        var page = await Read("?category=replies&unreadOnly=true");
        var item = page.GetProperty("items")[0];
        Assert.Equal(notice.PostId, item.GetProperty("postId").GetString());
        Assert.Equal(replyId, item.GetProperty("replyId").GetString());
        Assert.Equal(expected, item.TryGetProperty("linkState", out var link) ? link.GetString() : null);
        Assert.DoesNotContain("正文", page.GetRawText());
        Assert.DoesNotContain("pending", page.GetRawText());
        Assert.False(item.GetProperty("read").GetBoolean());
    }

    [Fact]
    public async Task Restored_posts_allow_links_again_without_resetting_read_state()
    {
        var notices = new[] { Notice("ArenaInquiry"), Notice("ReportResolved"), Notice("ArenaRevealHit", released: true) };
        var posts = Notices.Database.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        await Notices.InsertManyAsync(notices);
        var before = await Read("");
        Assert.All(before.GetProperty("items").EnumerateArray(), n => Assert.Equal("unavailable", n.GetProperty("linkState").GetString()));
        using var read = await Send("/" + notices[0].Id + "/read", true);
        read.EnsureSuccessStatusCode();
        await posts.InsertOneAsync(new ForumPostRecord
        {
            Id = notices[0].PostId, AuthorSubId = "actor", CreatedAtUtc = _now, State = "published",
        });
        var restored = (await Read("?category=inquiries")).GetProperty("items")[0];
        Assert.True(restored.GetProperty("read").GetBoolean());
        Assert.False(restored.TryGetProperty("linkState", out _));
    }

    [Fact]
    public async Task An_empty_inbox_includes_all_zero_counts()
    {
        var empty = await Read("?category=system&unreadOnly=true");
        Assert.Empty(Ids(empty));
        var counts = empty.GetProperty("unreadCounts").EnumerateObject().ToList();
        Assert.Equal(5, counts.Count);
        Assert.All(counts, count => Assert.Equal(0, count.Value.GetInt32()));
    }
}
