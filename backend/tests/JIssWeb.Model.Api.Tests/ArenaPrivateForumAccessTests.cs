using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Model.Api.Controllers;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

/// <summary>Private confessions stay outside ordinary author and moderation workflows until release.</summary>
public sealed class ArenaPrivateForumAccessTests(ContentModerationIntegrationFixture fx)
    : IClassFixture<ContentModerationIntegrationFixture>
{
    [Theory]
    [InlineData("edit-post", "author")]
    [InlineData("delete-post", "author")]
    [InlineData("create-reply", "reader")]
    [InlineData("edit-reply", "author")]
    [InlineData("delete-reply", "author")]
    [InlineData("like", "reader")]
    [InlineData("unlike", "reader")]
    [InlineData("favorite", "reader")]
    [InlineData("unfavorite", "reader")]
    [InlineData("report-post", "reader")]
    [InlineData("report-reply", "reader")]
    [InlineData("sticky", "moderator")]
    [InlineData("featured", "admin")]
    [InlineData("lock", "moderator")]
    [InlineData("mod-delete-post", "admin")]
    [InlineData("mod-delete-reply", "moderator")]
    public async Task PrivateThreadIsMissingForWritesThatWorkOnPublishedThreads(string operation, string actor)
    {
        using var client = fx.Factory.CreateClient();
        var normal = await SeedAsync("published");
        using var ordinaryRequest = Write(operation, actor, normal.Post, normal.Reply);
        using var ordinary = await client.SendAsync(ordinaryRequest);
        Assert.Equal(HttpStatusCode.OK, ordinary.StatusCode);

        var (post, reply) = await SeedAsync("arena_pending");
        using var request = Write(operation, actor, post, reply);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var stored = await fx.Posts().Find(x => x.Id == post.Id).SingleAsync();
        var storedReply = await fx.Replies().Find(x => x.PostId == post.Id).SingleAsync();
        Assert.Equal(post.ToBson(), stored.ToBson());
        Assert.Equal(reply.ToBson(), storedReply.ToBson());
        var db = fx.Db();
        Assert.False(await db.GetCollection<ForumPostLikeRecord>(ForumMongoSetup.LikesCollectionName)
            .Find(x => x.PostId == post.Id).AnyAsync());
        Assert.False(await db.GetCollection<ForumPostFavoriteRecord>(ForumMongoSetup.FavoritesCollectionName)
            .Find(x => x.PostId == post.Id).AnyAsync());
        Assert.False(await db.GetCollection<ForumReportRecord>(ForumMongoSetup.ReportsCollectionName)
            .Find(x => x.PostId == post.Id).AnyAsync());
        Assert.False(await db.GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName)
            .Find(x => x.TargetId == post.Id || x.TargetId == reply.Id).AnyAsync());
        Assert.False(await fx.Queue().Find(x => x.PostId == post.Id).AnyAsync());
    }

    [Theory]
    [InlineData("moderator")]
    [InlineData("admin")]
    public async Task PrivateThreadAuditMatchesTheExistingMissingTargetContract(string actor)
    {
        using var client = fx.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = Token(actor, "audit");
        var (post, _) = await SeedAsync("arena_pending");
        // Even a pre-existing audit entry must not cause the deleted-thread fallback to expose this post.
        await fx.Db().GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName)
            .InsertOneAsync(new ForumModerationAuditRecord
            {
                Id = ObjectId.GenerateNewId().ToString(), TargetType = "post", TargetId = post.Id,
                Action = "post.setSticky", OperatorSub = "previous", OccurredAtUtc = DateTime.UtcNow,
                Metadata = new Dictionary<string, object> { ["boardId"] = "general" },
            });
        using var result = await client.GetAsync($"/api/mod/audit?targetType=post&targetId={post.Id}");
        if (actor == "moderator")
        {
            Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
            return;
        }

        // Admin_audit_query_unknown_target_returns_200_empty in ForumModerationStickyTests.
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var page = (await result.Content.ReadFromJsonAsync<ApiResult<PagedAuditDto>>())!.Data!;
        Assert.Equal(0, page.TotalCount);
        Assert.Empty(page.Items);
    }

    private static AuthenticationHeaderValue Token(string actor, string id) => new("Bearer", actor switch
    {
        "moderator" => JwtTestTokens.CreateAccessToken("general-mod", "moderator", new[] { "general" }),
        "admin" => JwtTestTokens.CreateAccessToken("admin-private", "admin"),
        _ => JwtTestTokens.CreateAccessToken(actor + "-" + id),
    });

    private static HttpRequestMessage Write(string operation, string actor, ForumPostRecord post, ForumReplyRecord reply)
    {
        var thread = "/api/forum/posts/" + post.Id;
        var mod = "/api/mod/posts/" + post.Id;
        var child = thread + "/replies/" + reply.Id;
        var request = operation switch
        {
            "edit-post" => new HttpRequestMessage(HttpMethod.Put, thread) { Content = JsonContent.Create(new { body = "更新" }) },
            "delete-post" => new HttpRequestMessage(HttpMethod.Delete, thread),
            "create-reply" => new HttpRequestMessage(HttpMethod.Post, thread + "/replies") { Content = JsonContent.Create(new { body = "回复" }) },
            "edit-reply" => new HttpRequestMessage(HttpMethod.Put, child) { Content = JsonContent.Create(new { body = "更新" }) },
            "delete-reply" => new HttpRequestMessage(HttpMethod.Delete, child),
            "like" or "favorite" => new HttpRequestMessage(HttpMethod.Post, thread + "/" + operation),
            "unlike" or "unfavorite" => new HttpRequestMessage(HttpMethod.Delete, thread + "/" + operation[2..]),
            "report-post" or "report-reply" => new HttpRequestMessage(HttpMethod.Post, "/api/forum/reports")
            {
                Content = JsonContent.Create(new { targetType = operation[7..], targetId = operation == "report-post" ? post.Id : reply.Id }),
            },
            "sticky" => new HttpRequestMessage(HttpMethod.Post, mod + "/sticky") { Content = JsonContent.Create(new { isSticky = true }) },
            "featured" => new HttpRequestMessage(HttpMethod.Post, mod + "/featured") { Content = JsonContent.Create(new { isFeatured = true }) },
            "lock" => new HttpRequestMessage(HttpMethod.Post, mod + "/replies-locked") { Content = JsonContent.Create(new { repliesLocked = true }) },
            "mod-delete-post" => new HttpRequestMessage(HttpMethod.Delete, mod),
            "mod-delete-reply" => new HttpRequestMessage(HttpMethod.Delete, "/api/mod/replies/" + reply.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        request.Headers.Authorization = Token(actor, post.Id);
        return request;
    }

    private async Task<(ForumPostRecord Post, ForumReplyRecord Reply)> SeedAsync(string state)
    {
        var id = ObjectId.GenerateNewId().ToString();
        var post = new ForumPostRecord
        {
            Id = id, Title = "合成测试帖", Body = "原文", Board = "综合", State = state,
            AuthorSubId = "author-" + id, CreatedAtUtc = DateTime.UtcNow, CommentCount = 1,
        };
        // A synthetic child exercises routes that resolve the parent through a reply.
        var reply = new ForumReplyRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), PostId = id, State = "published",
            AuthorSubId = post.AuthorSubId, Body = "原回复", CreatedAtUtc = DateTime.UtcNow,
        };
        await fx.Posts().InsertOneAsync(post);
        await fx.Replies().InsertOneAsync(reply);
        return (post, reply);
    }
}
