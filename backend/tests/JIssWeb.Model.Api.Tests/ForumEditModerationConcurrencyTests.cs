using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public sealed class ForumEditModerationConcurrencyTests(ContentModerationIntegrationFixture fx)
    : IClassFixture<ContentModerationIntegrationFixture>
{
    private const string Author = "edit-author";
    private const string Original = "原始正文";
    private const string SlowEdit = "等待审核的旧编辑";
    private const string NewEdit = "后来提交的正文";
    private const string NewPending = "后来提交并转入待审的正文";

    private sealed class ControlledGate : IContentModerationGate
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ModerationDecision> EvaluateAsync(ModerationRequest request, CancellationToken ct = default)
        {
            if (request.Body == SlowEdit)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            }
            return request.Body is SlowEdit or NewPending
                ? new ModerationDecision("pending_review", true, new ModerationVerdict("spam", 0.99, "待复核"))
                : ModerationDecision.Pass;
        }
    }

    [Theory]
    [InlineData("post", "author-delete")]
    [InlineData("post", "moderator-delete")]
    [InlineData("post", "later-edit")]
    [InlineData("reply", "author-delete")]
    [InlineData("reply", "moderator-delete")]
    [InlineData("reply", "later-edit")]
    [InlineData("reply", "later-pending")]
    public async Task LateModerationCannotOverwriteTheWinningChange(string kind, string winner)
    {
        var gate = new ControlledGate();
        await using var factory = fx.CreateFactory(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IContentModerationGate>();
            services.AddSingleton<IContentModerationGate>(gate);
        }));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            JwtTestTokens.CreateAccessToken(Author));
        var (postId, replyId, url) = await SeedAsync(kind);
        var earlier = client.PutAsJsonAsync(url, new { body = SlowEdit });
        var deleting = winner is "author-delete" or "moderator-delete";
        var newerBody = winner == "later-pending" ? NewPending : NewEdit;
        string before;
        try
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            // The in-flight text must not become temporarily visible before its verdict.
            before = kind == "reply"
                ? (await fx.Replies().Find(x => x.Id == replyId).SingleAsync()).Body
                : (await fx.Posts().Find(x => x.Id == postId).SingleAsync()).Body;
            using var change = winner switch
            {
                "author-delete" => await client.DeleteAsync(url),
                "moderator-delete" => await ModeratorDeleteAsync(client, postId, replyId),
                _ => await client.PutAsJsonAsync(url, new { body = newerBody }),
            };
            Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        }
        finally { gate.Release.TrySetResult(); }

        using var stale = await earlier;
        var result = await stale.Content.ReadFromJsonAsync<ApiResult>();
        var post = await fx.Posts().Find(x => x.Id == postId).SingleAsync();
        var reply = replyId is null ? null : await fx.Replies().Find(x => x.Id == replyId).SingleAsync();
        var expectedState = deleting ? "deleted" : winner == "later-pending" ? "pending_review" : "published";
        var state = reply?.State ?? post.State;
        var body = reply?.Body ?? post.Body;
        Assert.True(stale.StatusCode == HttpStatusCode.Conflict,
            $"Late PUT returned {(int)stale.StatusCode}; state={state}, body={body}, comments={post.CommentCount}");
        Assert.Equal("CONTENT_CHANGED", result!.Code);
        Assert.Equal(Original, before);
        Assert.Equal(expectedState, state);
        Assert.Equal(deleting ? Original : newerBody, body);
        if (deleting)
            Assert.Equal(winner == "author-delete" ? Author : "mod-user",
                reply is null ? post.DeletedBySub : reply.DeletedBySub);
        if (reply is not null)
            Assert.Equal(expectedState == "published" ? 2 : 1, post.CommentCount);
    }

    [Fact]
    public async Task HidingAPublishedReplyDebitsOnceAndLaterEditsCannotPublishIt()
    {
        var gate = new ControlledGate();
        await using var factory = fx.CreateFactory(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IContentModerationGate>();
            services.AddSingleton<IContentModerationGate>(gate);
        }));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            JwtTestTokens.CreateAccessToken(Author));
        var (postId, replyId, url) = await SeedAsync("reply");

        foreach (var body in new[] { NewPending, NewEdit })
        {
            using var response = await client.PutAsJsonAsync(url, new { body });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var reply = await fx.Replies().Find(x => x.Id == replyId).SingleAsync();
            Assert.Equal(body, reply.Body);
            Assert.Equal("pending_review", reply.State);
            Assert.Equal(1, (await fx.Posts().Find(x => x.Id == postId).SingleAsync()).CommentCount);
        }
    }

    private static async Task<HttpResponseMessage> ModeratorDeleteAsync(HttpClient client, string postId, string? replyId)
    {
        var path = replyId is null ? $"posts/{postId}" : $"replies/{replyId}";
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/mod/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            JwtTestTokens.CreateAccessToken("mod-user", "moderator", new[] { "general" }));
        return await client.SendAsync(request);
    }

    private async Task<(string PostId, string? ReplyId, string Url)> SeedAsync(string kind)
    {
        var postId = ObjectId.GenerateNewId().ToString();
        var url = $"/api/forum/posts/{postId}";
        await fx.Posts().InsertOneAsync(new ForumPostRecord
        {
            Id = postId, AuthorSubId = Author, Title = "编辑并发", Body = Original, Board = "综合",
            State = "published", CommentCount = kind == "reply" ? 2 : 0, CreatedAtUtc = DateTime.UtcNow,
        });
        if (kind == "post") return (postId, null, url);
        var replyId = ObjectId.GenerateNewId().ToString();
        // A second public reply makes a duplicate decrement observable even with a zero floor.
        await fx.Replies().InsertManyAsync(new[]
        {
            new ForumReplyRecord { Id = replyId, PostId = postId, AuthorSubId = Author, Body = Original },
            new ForumReplyRecord { Id = ObjectId.GenerateNewId().ToString(), PostId = postId, AuthorSubId = "sibling" },
        });
        return (postId, replyId, $"{url}/replies/{replyId}");
    }
}
