using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public sealed class ForumEditEnqueueFallbackTests(ContentModerationIntegrationFixture fx)
    : IClassFixture<ContentModerationIntegrationFixture>
{
    private const string Author = "queue-edit-author";
    private const string First = "第一次编辑";
    private const string Later = "后续编辑";

    private sealed class Gate(bool pauseBeforeWrite = false) : IContentModerationGate
    {
        public TaskCompletionSource Paused { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int QueueAttempts;
        public int CleanChecks;

        public Task<ModerationDecision> EvaluateAsync(ModerationRequest request, CancellationToken ct = default)
            => throw new InvalidOperationException("Edits must prepare before committing their queue entry.");

        public async Task<PreparedModeration> PrepareEditAsync(ModerationRequest request, CancellationToken ct = default)
        {
            if (request.Body == Later)
            {
                Interlocked.Increment(ref CleanChecks);
                return new PreparedModeration(ModerationDecision.Pass);
            }

            if (pauseBeforeWrite) await PauseAsync(ct);
            var hidden = new ModerationDecision("pending_review", false, new ModerationVerdict("spam", 0.99, "需复核"));
            return new PreparedModeration(hidden, async token =>
            {
                Interlocked.Increment(ref QueueAttempts);
                if (!pauseBeforeWrite) await PauseAsync(token);
                throw new TimeoutException("Simulated moderation queue timeout.");
            });
        }

        private async Task PauseAsync(CancellationToken ct)
        {
            Paused.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
        }
    }

    [Theory]
    [InlineData("post", "published")]
    [InlineData("reply", "published")]
    [InlineData("post", "pending_review")]
    [InlineData("reply", "pending_review")]
    public async Task FailedEnqueueKeepsNewBodyAndRestoresOnlyPreviouslyPublicContent(string kind, string initial)
    {
        var target = await SeedAsync(kind, initial);
        var gate = new Gate();
        await using var factory = CreateFactory(gate);
        using var client = AuthorClient(factory);
        var write = client.PutAsJsonAsync(target.Url, new { body = First });
        try
        {
            await gate.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await AssertSavedAsync(target, First, "pending_review");
        }
        finally { gate.Release.TrySetResult(); }

        using var response = await write;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, gate.QueueAttempts);
        await AssertSavedAsync(target, First, initial);
        if (initial == "pending_review")
        {
            // Even a clean reclassification cannot publish an already pending edit.
            using var clean = await client.PutAsJsonAsync(target.Url, new { body = Later });
            Assert.Equal(HttpStatusCode.OK, clean.StatusCode);
            Assert.Equal(1, gate.CleanChecks);
            await AssertSavedAsync(target, Later, "pending_review");
        }
    }

    [Theory]
    [InlineData("post", "published", "delete")]
    [InlineData("reply", "published", "delete")]
    [InlineData("post", "published", "edit")]
    [InlineData("reply", "published", "edit")]
    [InlineData("post", "pending_review", "delete")]
    [InlineData("reply", "pending_review", "delete")]
    [InlineData("post", "pending_review", "edit")]
    [InlineData("reply", "pending_review", "edit")]
    [InlineData("post", "published", "before-write")]
    [InlineData("reply", "published", "before-write")]
    public async Task LosingEditNeverReopensOrRecountsAChangedVersion(string kind, string initial, string winner)
    {
        var target = await SeedAsync(kind, initial);
        var beforeWrite = winner == "before-write";
        var gate = new Gate(beforeWrite);
        await using var factory = CreateFactory(gate);
        using var client = AuthorClient(factory);
        var write = client.PutAsJsonAsync(target.Url, new { body = First });
        try
        {
            await gate.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (!beforeWrite) await AssertSavedAsync(target, First, "pending_review");
            using var change = winner == "delete"
                ? await client.DeleteAsync(target.Url)
                : await client.PutAsJsonAsync(target.Url, new { body = Later });
            Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        }
        finally { gate.Release.TrySetResult(); }

        using var stale = await write;
        Assert.Equal(beforeWrite ? 0 : 1, gate.QueueAttempts);
        var expectedState = winner == "delete" ? "deleted" : beforeWrite ? "published" : "pending_review";
        await AssertSavedAsync(target, winner == "delete" ? First : Later, expectedState);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("CONTENT_CHANGED", (await stale.Content.ReadFromJsonAsync<ApiResult>())!.Code);
    }

    private WebApplicationFactory<Program> CreateFactory(Gate gate) =>
        fx.CreateFactory(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IContentModerationGate>();
            services.AddSingleton<IContentModerationGate>(gate);
        }));

    private static HttpClient AuthorClient(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            JwtTestTokens.CreateAccessToken(Author));
        return client;
    }

    private sealed record Target(string PostId, string? ReplyId, string Url);

    private async Task<Target> SeedAsync(string kind, string initial)
    {
        var id = ObjectId.GenerateNewId().ToString();
        var path = $"/api/forum/posts/{id}";
        await fx.Posts().InsertOneAsync(new ForumPostRecord
        {
            Id = id, AuthorSubId = Author, Title = "测试帖", Body = "原文", Board = "综合",
            State = kind == "post" ? initial : "published", CreatedAtUtc = DateTime.UtcNow,
            CommentCount = kind == "post" ? 0 : initial == "published" ? 2 : 1,
        });
        if (kind == "post") return new Target(id, null, path);
        var replyId = ObjectId.GenerateNewId().ToString();
        // The sibling makes a second decrement observable even when guarded against underflow.
        await fx.Replies().InsertManyAsync(new[]
        {
            new ForumReplyRecord { Id = replyId, PostId = id, AuthorSubId = Author, Body = "原文", State = initial },
            new ForumReplyRecord { Id = ObjectId.GenerateNewId().ToString(), PostId = id, AuthorSubId = "sibling" },
        });
        return new Target(id, replyId, $"{path}/replies/{replyId}");
    }

    private async Task AssertSavedAsync(Target target, string body, string state)
    {
        var post = await fx.Posts().Find(x => x.Id == target.PostId).SingleAsync();
        var reply = target.ReplyId is null ? null : await fx.Replies().Find(x => x.Id == target.ReplyId).SingleAsync();
        Assert.Equal(body, reply?.Body ?? post.Body);
        Assert.Equal(state, reply?.State ?? post.State);
        if (state == "deleted") Assert.Equal(Author, reply is null ? post.DeletedBySub : reply.DeletedBySub);
        if (reply is not null) Assert.Equal(state == "published" ? 2 : 1, post.CommentCount);
    }
}
