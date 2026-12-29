using System.Net;
using System.Net.Http.Headers;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

[Collection("ForumNotifications")]
public sealed class ReviewedReplyNotificationTests(ForumNotificationsIntegrationFixture fx)
{
    private IMongoDatabase Db => fx.Factory.Services.GetRequiredService<IMongoClient>().GetDatabase(fx.DatabaseName);
    private IMongoCollection<ForumPostRecord> Posts => Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
    private IMongoCollection<ForumReplyRecord> Replies => Db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
    private IMongoCollection<ForumModerationQueueRecord> Queue =>
        Db.GetCollection<ForumModerationQueueRecord>(ForumMongoSetup.ModerationQueueCollectionName);
    private IMongoCollection<InAppNotificationRecord> Notices =>
        Db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);

    private async Task<ForumModerationQueueRecord> Seed(string parent = "published", bool self = false, bool alreadyPublic = false)
    {
        var postId = ObjectId.GenerateNewId().ToString();
        var row = new ForumModerationQueueRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), TargetId = ObjectId.GenerateNewId().ToString(), TargetType = "reply",
            PostId = postId, BoardId = "general", AuthorSubId = self ? "thread-owner" : "reply-author",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-2),
        };
        await Posts.InsertOneAsync(new ForumPostRecord
        {
            Id = postId, AuthorSubId = "thread-owner", Title = "公开讨论", State = parent,
            Board = "综合", CreatedAtUtc = row.CreatedAtUtc.AddDays(-1), CommentCount = alreadyPublic ? 1 : 0,
        });
        await Replies.InsertOneAsync(new ForumReplyRecord
        {
            Id = row.TargetId, AuthorSubId = row.AuthorSubId, PostId = postId, Body = "讨论中的补充",
            State = alreadyPublic ? "published" : "pending_review", CreatedAtUtc = row.CreatedAtUtc,
        });
        await Queue.InsertOneAsync(row);
        return row;
    }

    private async Task<HttpStatusCode> Decide(string id, string action = "approve")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/mod/review-queue/{id}/{action}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken("reviewer", "admin"));
        using var response = await fx.Client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task Approval_notifies_the_real_post_owner_at_delivery_time_and_reapproval_preserves_the_read_receipt()
    {
        var row = await Seed();
        // 队列里的历史父帖引用可能过时，作者和链接必须跟随实际回复。
        await Queue.UpdateOneAsync(x => x.Id == row.Id, Builders<ForumModerationQueueRecord>.Update.Set(x => x.PostId, "outdated"));
        Assert.False(await Notices.Find(n => n.ReplyId == row.TargetId).AnyAsync());
        var start = DateTime.UtcNow.AddMilliseconds(-1);
        Assert.Equal(HttpStatusCode.OK, await Decide(row.Id));
        var first = await Notices.Find(n => n.ReplyId == row.TargetId).SingleAsync();
        Assert.Equal("thread-owner", first.RecipientSubId);
        Assert.Equal("reply-author", first.ActorSubId);
        Assert.Equal("ReplyToPost", first.Type);
        Assert.Equal(row.PostId, first.PostId);
        Assert.Equal("公开讨论", first.PostTitle);
        Assert.InRange(first.CreatedAtUtc, start, DateTime.UtcNow);
        Assert.Null(first.ReadAtUtc);
        var readAt = DateTime.UtcNow;
        await Notices.UpdateOneAsync(n => n.Id == first.Id, Builders<InAppNotificationRecord>.Update.Set(n => n.ReadAtUtc, readAt));
        // 该回复编辑后再次转入待审，另一来源的审批也不能重复提醒。
        await Replies.UpdateOneAsync(x => x.Id == row.TargetId,
            Builders<ForumReplyRecord>.Update.Set(x => x.State, "pending_review"));
        await Posts.UpdateOneAsync(x => x.Id == row.PostId, Builders<ForumPostRecord>.Update.Set(x => x.CommentCount, 0));
        row.Id = ObjectId.GenerateNewId().ToString();
        row.Source = ForumModerationSources.Duplicate;
        await Queue.InsertOneAsync(row);
        Assert.Equal(HttpStatusCode.OK, await Decide(row.Id));
        var again = await Notices.Find(n => n.ReplyId == row.TargetId).SingleAsync();
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(first.CreatedAtUtc, again.CreatedAtUtc);
        Assert.Equal(readAt, again.ReadAtUtc!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, (await Posts.Find(x => x.Id == row.PostId).SingleAsync()).CommentCount);
    }

    [Theory]
    [InlineData("published", true, false, "approve")]
    [InlineData("published", false, false, "reject")]
    [InlineData("published", false, true, "approve")]
    [InlineData("pending_review", false, false, "approve")]
    [InlineData("deleted", false, false, "approve")]
    public async Task No_new_notice_for_self_hidden_rejected_or_unchanged_content(
        string parent, bool self, bool alreadyPublic, string action)
    {
        var row = await Seed(parent, self, alreadyPublic);
        Assert.Equal(HttpStatusCode.OK, await Decide(row.Id, action));
        Assert.False(await Notices.Find(n => n.ReplyId == row.TargetId).AnyAsync());
    }

    [Fact]
    public async Task An_interrupted_delivery_can_finish_without_counting_twice()
    {
        var row = await Seed();
        Task SetValidator(BsonDocument validator) => Db.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "collMod", ForumMongoSetup.NotificationsCollectionName }, { "validator", validator },
        });
        try
        {
            await SetValidator(new BsonDocument("ReplyId", new BsonDocument("$ne", row.TargetId)));
            Assert.Equal(HttpStatusCode.InternalServerError, await Decide(row.Id));
            Assert.False(await Notices.Find(n => n.ReplyId == row.TargetId).AnyAsync());
            Assert.Equal(1, (await Posts.Find(x => x.Id == row.PostId).SingleAsync()).CommentCount);
        }
        finally
        {
            await SetValidator(new BsonDocument());
        }

        var interrupted = await Queue.Find(x => x.Id == row.Id).SingleAsync();
        Assert.NotNull(interrupted.InProgress);
        await Queue.UpdateOneAsync(x => x.Id == row.Id, Builders<ForumModerationQueueRecord>.Update
            .Set(x => x.InProgress!.RetryAfterUtc, DateTime.UtcNow.AddMinutes(-1)));
        Assert.Equal(HttpStatusCode.OK, await Decide(row.Id));
        Assert.Equal(1, await Notices.CountDocumentsAsync(n => n.ReplyId == row.TargetId));
        var actual = await Posts.Find(x => x.Id == row.PostId).SingleAsync();
        Assert.Equal(1, actual.CommentCount);
        Assert.Null(actual.PendingReviewCounts);
        Assert.Null((await Replies.Find(x => x.Id == row.TargetId).SingleAsync()).PendingReviewCounts);
    }
}
