using System.Net;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public sealed class ForumReplyReviewIsolationTests(ContentModerationIntegrationFixture fx)
    : IClassFixture<ContentModerationIntegrationFixture>
{
    public enum Operation { AuthorDelete, ModeratorDelete, ModeratorForumDelete, AuthorEdit }

    private const string Author = "reply-author";
    private const string Moderator = "mod-user";

    [Theory]
    [InlineData("published", 2)]
    [InlineData("pending_review", 1)]
    public async Task ConcurrentAuthorAndModeratorDeletesOnlyRemoveOneReply(string state, int count)
    {
        var reply = await SeedAsync(state, count, sibling: true);
        var results = await Task.WhenAll(SendAsync(Operation.AuthorDelete, reply),
            SendAsync(Operation.ModeratorDelete, reply), SendAsync(Operation.ModeratorForumDelete, reply));
        try
        {
            Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Equal(2, results.Count(r => r.StatusCode == HttpStatusCode.NotFound));
            await AssertSiblingCountedAsync(reply.PostId);
            Assert.Equal(results[1].IsSuccessStatusCode ? 1 : 0, await AuditCountAsync(reply.Id));
        }
        finally
        {
            foreach (var result in results) result.Dispose();
        }
    }

    [Theory]
    [InlineData(Operation.AuthorDelete)]
    [InlineData(Operation.ModeratorDelete)]
    [InlineData(Operation.ModeratorForumDelete)]
    public async Task DeletingPendingReplyDoesNotDecrementAnotherPublicReply(Operation operation)
    {
        var reply = await SeedAsync("pending_review", count: 1, sibling: true);
        using var result = await SendAsync(operation, reply);

        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        await AssertDeletedAsync(reply, operation);
        await AssertSiblingCountedAsync(reply.PostId);
    }

    [Theory]
    [InlineData(Operation.AuthorDelete)]
    [InlineData(Operation.ModeratorDelete)]
    [InlineData(Operation.ModeratorForumDelete)]
    public async Task DeletingPublicReplyDoesNotUnderflowZero(Operation operation)
    {
        var reply = await SeedAsync("published", count: 0);
        using var result = await SendAsync(operation, reply);

        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        await AssertDeletedAsync(reply, operation);
        Assert.Equal(0, (await fx.Posts().Find(x => x.Id == reply.PostId).SingleAsync()).CommentCount);
    }

    [Theory]
    [InlineData(Operation.AuthorDelete)]
    [InlineData(Operation.ModeratorDelete)]
    [InlineData(Operation.ModeratorForumDelete)]
    public async Task RepeatedDeleteOnlyRemovesOnePublicReply(Operation operation)
    {
        var reply = await SeedAsync("published", count: 2, sibling: true);
        using var first = await SendAsync(operation, reply);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await AssertDeletedAsync(reply, operation);
        await AssertSiblingCountedAsync(reply.PostId);

        using var second = await SendAsync(operation, reply);
        await AssertSiblingCountedAsync(reply.PostId);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
        if (operation == Operation.ModeratorDelete)
            Assert.Equal(1, await AuditCountAsync(reply.Id));
    }

    [Theory]
    [InlineData(Operation.AuthorDelete)]
    [InlineData(Operation.ModeratorDelete)]
    [InlineData(Operation.ModeratorForumDelete)]
    [InlineData(Operation.AuthorEdit)]
    public async Task ReplyAwaitingReviewCountRejectsWritesWithoutSideEffects(Operation operation)
    {
        // Approval has made this reply public, but its parent increment has not yet been applied.
        var reply = await SeedAsync("published", count: 1, sibling: true, busy: true);
        using var result = await SendAsync(operation, reply);
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.Equal("TARGET_BUSY", (await result.Content.ReadFromJsonAsync<ApiResult>())!.Code);

        var stored = await fx.Replies().Find(x => x.Id == reply.Id).SingleAsync();
        Assert.Equal("published", stored.State);
        Assert.Equal(reply.Body, stored.Body);
        Assert.Equal(reply.PendingReviewCounts, stored.PendingReviewCounts);
        Assert.Null(stored.UpdatedAtUtc);
        Assert.Null(stored.DeletedAtUtc);
        Assert.Null(stored.DeletedBySub);
        Assert.Equal(0, await AuditCountAsync(reply.Id));
        await AssertSiblingCountedAsync(reply.PostId);
    }

    [Theory]
    [InlineData(Operation.AuthorEdit)]
    [InlineData(Operation.AuthorDelete)]
    [InlineData(Operation.ModeratorDelete)]
    [InlineData(Operation.ModeratorForumDelete)]
    public async Task BusyMarkerDoesNotOverrideAccessAndExistenceChecks(Operation operation)
    {
        var reply = await SeedAsync("published", count: 0, busy: true);
        using var denied = await SendAsync(operation, reply, outsideScope: true);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var missing = new ForumReplyRecord { Id = Guid.NewGuid().ToString("N"), PostId = reply.PostId };
        using var absent = await SendAsync(operation, missing);
        Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
    }

    private Task<HttpResponseMessage> SendAsync(Operation op, ForumReplyRecord reply, bool outsideScope = false)
    {
        var path = op == Operation.ModeratorDelete
            ? $"/api/mod/replies/{reply.Id}"
            : $"/api/forum/posts/{reply.PostId}/replies/{reply.Id}";
        var request = new HttpRequestMessage(op == Operation.AuthorEdit ? HttpMethod.Put : HttpMethod.Delete, path);
        if (op == Operation.AuthorEdit)
            request.Content = JsonContent.Create(new { body = "edited" });
        var token = op is Operation.ModeratorDelete or Operation.ModeratorForumDelete
            ? JwtTestTokens.CreateAccessToken(Moderator, ForumRoleClaim.Moderator, new[] { outsideScope ? "tech" : "general" })
            : JwtTestTokens.CreateAccessToken(outsideScope ? "other-user" : Author);
        request.Headers.Authorization = new("Bearer", token);
        return fx.Client.SendAsync(request);
    }

    private async Task<ForumReplyRecord> SeedAsync(string state, int count, bool sibling = false, bool busy = false)
    {
        var postId = Guid.NewGuid().ToString("N");
        var now = DateTime.UtcNow;
        await fx.Posts().InsertOneAsync(new ForumPostRecord
        {
            Id = postId, Board = "综合", AuthorSubId = "post-author", CreatedAtUtc = now,
            CommentCount = count, PendingReviewCounts = sibling ? ["other-review"] : null,
        });
        // A different approval has already incremented the same post. Neither receipt belongs to this write.
        if (sibling)
            await fx.Replies().InsertOneAsync(new ForumReplyRecord
            {
                Id = postId + "-other", PostId = postId, AuthorSubId = "other-author", CreatedAtUtc = now,
                State = "published", Body = "other", PendingReviewCounts = ["other-review"],
            });
        var reply = new ForumReplyRecord
        {
            Id = postId + "-target", PostId = postId, AuthorSubId = Author, CreatedAtUtc = now,
            Body = "original", State = state, PendingReviewCounts = busy ? ["target-review"] : null,
        };
        await fx.Replies().InsertOneAsync(reply);
        return reply;
    }

    private async Task AssertDeletedAsync(ForumReplyRecord reply, Operation operation)
    {
        var stored = await fx.Replies().Find(x => x.Id == reply.Id).SingleAsync();
        Assert.Equal("deleted", stored.State);
        Assert.NotNull(stored.DeletedAtUtc);
        Assert.Equal(operation == Operation.AuthorDelete ? Author : Moderator, stored.DeletedBySub);
    }

    private async Task AssertSiblingCountedAsync(string postId)
    {
        var post = await fx.Posts().Find(x => x.Id == postId).SingleAsync();
        var other = await fx.Replies().Find(x => x.Id == postId + "-other").SingleAsync();
        Assert.Equal(1, post.CommentCount);
        Assert.Equal("published", other.State);
        Assert.Equal("other-review", Assert.Single(post.PendingReviewCounts!));
        Assert.Equal("other-review", Assert.Single(other.PendingReviewCounts!));
    }

    private Task<long> AuditCountAsync(string replyId) =>
        fx.Db().GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName)
            .CountDocumentsAsync(x => x.TargetType == "reply" && x.TargetId == replyId);
}
