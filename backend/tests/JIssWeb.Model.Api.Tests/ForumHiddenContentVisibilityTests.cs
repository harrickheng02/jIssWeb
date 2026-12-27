using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Model.Api.Controllers;
using JIssWeb.Model.Api.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public sealed class ForumHiddenContentVisibilityTests(ContentModerationIntegrationFixture fx)
    : IClassFixture<ContentModerationIntegrationFixture>
{
    private const string Author = "private-thread-author";
    private const string OtherBoardModerator = "tech-only";
    private const string Posts = "/api/forum/posts";

    private HttpClient Viewer(string viewer)
    {
        var client = fx.Factory.CreateClient();
        if (viewer == "anonymous") return client;
        var token = viewer switch
        {
            "author" => JwtTestTokens.CreateAccessToken(Author),
            "author-mod" => JwtTestTokens.CreateAccessToken(Author, "moderator", new[] { "tech" }),
            "outside" => JwtTestTokens.CreateAccessToken(OtherBoardModerator, "moderator", new[] { "tech" }),
            "inside" => JwtTestTokens.CreateAccessToken("general-only", "moderator", new[] { "general" }),
            "roster" => JwtTestTokens.CreateAccessToken("mod-user", "moderator"),
            "admin" => JwtTestTokens.CreateAccessToken("review-admin", "admin"),
            "member" => JwtTestTokens.CreateAccessToken("reader"),
            _ => throw new ArgumentOutOfRangeException(nameof(viewer)),
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<string> SeedPostAsync(string state, string? deletedBy = null)
    {
        var id = ObjectId.GenerateNewId().ToString();
        await fx.Posts().InsertOneAsync(new ForumPostRecord
        {
            Id = id, Board = "综合", AuthorSubId = Author, State = state, ViewCount = 11,
            Title = "合成测试帖", Body = "测试正文", CreatedAtUtc = DateTime.UtcNow,
            DeletedBySub = deletedBy, DeletedAtUtc = deletedBy is null ? null : DateTime.UtcNow,
        });
        return id;
    }

    private async Task<string> SeedReplyAsync(string postId, string author, string state)
    {
        var id = ObjectId.GenerateNewId().ToString();
        await fx.Replies().InsertOneAsync(new ForumReplyRecord
        {
            Id = id, PostId = postId, AuthorSubId = author, State = state,
            Body = "合成测试回复", CreatedAtUtc = DateTime.UtcNow,
        });
        return id;
    }

    [Theory]
    [InlineData("arena_pending", "anonymous", false)]
    [InlineData("arena_pending", "member", false)]
    [InlineData("arena_pending", "author", false)]
    [InlineData("arena_pending", "inside", false)]
    [InlineData("arena_pending", "outside", false)]
    [InlineData("arena_pending", "admin", false)]
    [InlineData("pending_review", "outside", false)]
    [InlineData("pending_review", "author-mod", true)]
    [InlineData("pending_review", "inside", true)]
    [InlineData("pending_review", "roster", true)]
    [InlineData("pending_review", "admin", true)]
    [InlineData("deleted", "outside", false, "reviewer")]
    [InlineData("deleted", "author", false, "reviewer")]
    [InlineData("deleted", "inside", true, "reviewer")]
    [InlineData("deleted", "admin", true, "reviewer")]
    [InlineData("deleted", "outside", false, Author)]
    [InlineData("deleted", "author-mod", true, Author)]
    public async Task NonPublicThreadUsesTheSameVisibilityForDetailAndRepliesWithoutCountingViews(
        string state, string viewer, bool visible, string? deletedBy = null)
    {
        var id = await SeedPostAsync(state, deletedBy);
        await SeedReplyAsync(id, "another-author", "published");
        using var client = Viewer(viewer);
        using var detail = await client.GetAsync($"{Posts}/{id}");
        using var replies = await client.GetAsync($"{Posts}/{id}/replies");
        var views = (await fx.Posts().Find(x => x.Id == id).SingleAsync()).ViewCount;
        var expected = visible ? HttpStatusCode.OK : HttpStatusCode.NotFound;
        Assert.Equal((expected, expected, 11), (detail.StatusCode, replies.StatusCode, views));
        if (visible)
        {
            var item = (await detail.Content.ReadFromJsonAsync<ApiResult<PostDetailDto>>())!.Data!;
            Assert.Equal(state, item.State);
            Assert.Equal(state == "pending_review", item.PendingReview);
        }
    }

    [Theory]
    [InlineData("outside", false)]
    [InlineData("inside", true)]
    [InlineData("admin", true)]
    public async Task PendingRepliesOnAPublicThreadRespectScopeAndReplyAuthorship(string viewer, bool seesOthers)
    {
        var id = await SeedPostAsync("published");
        var normal = await SeedReplyAsync(id, "other", "published");
        var mine = await SeedReplyAsync(id, OtherBoardModerator, "pending_review");
        var pending = await SeedReplyAsync(id, "other", "pending_review");
        var removed = await SeedReplyAsync(id, "other", "deleted");

        using var client = Viewer(viewer);
        var list = (await client.GetFromJsonAsync<ApiResult<List<ReplyDto>>>($"{Posts}/{id}/replies"))!.Data!;
        Assert.Contains(list, item => item.Id == normal);
        Assert.Contains(list, item => item.Id == mine && item.PendingReview);
        Assert.Equal(seesOthers, list.Any(item => item.Id == pending));
        Assert.DoesNotContain(list, item => item.Id == removed);
    }

    [Theory]
    [InlineData("inside")]
    [InlineData("admin")]
    public async Task ModeratorReplySnapshotCannotExposeUnreleasedParent(string viewer)
    {
        var id = await SeedPostAsync("arena_pending");
        var reply = await SeedReplyAsync(id, "other", "published");
        using var client = Viewer(viewer);
        using var result = await client.GetAsync($"/api/mod/replies/{reply}");
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
    }

    [Theory]
    [InlineData("inside", "pending")]
    [InlineData("admin", "flagged")]
    public async Task ReviewQueueHidesPrivateParentsBeforePagingAndKeepsMissingOrdinaryTargets(
        string viewer, string status)
    {
        var hidden = await SeedPostAsync("arena_pending");
        var reply = await SeedReplyAsync(hidden, "other", "published");
        var missing = ObjectId.GenerateNewId().ToString();
        var ordinary = await SeedPostAsync("pending_review");

        ForumModerationQueueRecord Row(string type, string targetId, string parentId, int order) => new()
        {
            Id = ObjectId.GenerateNewId().ToString(), TargetType = type, TargetId = targetId,
            PostId = parentId, BoardId = "general", Status = status, CreatedAtUtc = DateTime.UnixEpoch.AddDays(order),
        };

        // The hidden rows sort first, so filtering after Skip/Limit would leave page one empty.
        await fx.Queue().InsertManyAsync(new[]
        {
            Row("post", hidden, hidden, 4), Row("reply", reply, hidden, 3),
            Row("post", missing, missing, 2), Row("post", ordinary, ordinary, 1),
        });
        using var client = Viewer(viewer);
        var expected = new[] { missing, ordinary };
        for (var page = 1; page <= expected.Length; page++)
        {
            var result = await client.GetFromJsonAsync<ApiResult<PagedReviewQueueDto>>(
                $"/api/mod/review-queue?status={status}&pageSize=1&page={page}");
            Assert.Equal(expected.Length, result!.Data!.TotalCount);
            Assert.Equal(expected[page - 1], Assert.Single(result.Data.Items).TargetId);
        }
    }

    [Fact]
    public async Task MyRepliesSkipsAnUnreleasedParentBeforeCountingAndPaging()
    {
        const string reader = "unreleased-reply-owner";
        var published = await SeedPostAsync("published");
        var hidden = await SeedPostAsync("arena_pending");
        var expected = await SeedReplyAsync(published, reader, "published");
        await SeedReplyAsync(hidden, reader, "published");
        await SeedReplyAsync(hidden, reader, "pending_review");
        using var client = fx.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(reader));

        var response = await client.GetFromJsonAsync<ApiResult<PagedRepliesDto>>("/api/forum/me/replies?pageSize=1");
        Assert.Equal(1, response!.Data!.TotalCount);
        Assert.Equal(expected, Assert.Single(response.Data.Items).Id);

        await fx.Posts().UpdateOneAsync(x => x.Id == hidden, Builders<ForumPostRecord>.Update.Set(x => x.State, "published"));
        response = await client.GetFromJsonAsync<ApiResult<PagedRepliesDto>>("/api/forum/me/replies");
        Assert.Equal(3, response!.Data!.TotalCount);
    }

    [Fact]
    public async Task UnreleasedPostStaysOutOfListsAndBecomesReadableAfterPublication()
    {
        var id = await SeedPostAsync("arena_pending");
        using var client = Viewer("author");
        foreach (var path in new[] { Posts, "/api/forum/me/posts", "/api/forum/me/drafts" })
        {
            var page = await client.GetFromJsonAsync<ApiResult<PagedPostsDto>>(path + "?pageSize=50");
            Assert.DoesNotContain(page!.Data!.Items, item => item.Id == id);
        }

        await fx.Posts().UpdateOneAsync(x => x.Id == id, Builders<ForumPostRecord>.Update.Set(x => x.State, "published"));
        using var reader = Viewer("anonymous");
        using var detail = await reader.GetAsync($"{Posts}/{id}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Equal(12, (await fx.Posts().Find(x => x.Id == id).SingleAsync()).ViewCount);
    }
}
