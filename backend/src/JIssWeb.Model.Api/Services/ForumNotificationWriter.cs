using JIssWeb.Common.Options;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Services;

public interface IForumNotificationWriter
{
    /// <summary>
    /// 回复帖子时通知帖子作者（回复者与帖子作者相同时跳过）。
    /// </summary>
    Task WriteReplyNotificationAsync(
        ForumPostRecord post,
        ForumReplyRecord reply,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 永久删帖时清除关联通知，并解除私下复核记录与原文的关联。
    /// </summary>
    Task DeleteByPostAsync(
        string postId,
        CancellationToken cancellationToken = default);
}

public class ForumNotificationWriter : IForumNotificationWriter
{
    private readonly IMongoCollection<InAppNotificationRecord> _notifications;
    private readonly ILogger<ForumNotificationWriter> _logger;

    public ForumNotificationWriter(
        IMongoClient mongoClient,
        IOptions<MongoSettings> mongoOptions,
        ILogger<ForumNotificationWriter> logger)
    {
        var db = mongoClient.GetDatabase(mongoOptions.Value.DatabaseName);
        _notifications = db.GetCollection<InAppNotificationRecord>(
            ForumMongoSetup.NotificationsCollectionName);
        _logger = logger;
    }

    public async Task WriteReplyNotificationAsync(
        ForumPostRecord post,
        ForumReplyRecord reply,
        CancellationToken cancellationToken = default)
    {
        // 待审回复只在通过后由审核流程投递，作者自己的回复不产生提醒。
        if (post.State != ForumContentStates.Published || reply.State != ForumContentStates.Published ||
            string.IsNullOrWhiteSpace(post.AuthorSubId) || post.Id != reply.PostId ||
            string.Equals(post.AuthorSubId, reply.AuthorSubId, StringComparison.Ordinal))
            return;

        var notif = new InAppNotificationRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            RecipientSubId = post.AuthorSubId,
            Type = InAppNotificationTypes.ReplyToPost,
            PostId = post.Id,
            ReplyId = reply.Id,
            ActorSubId = reply.AuthorSubId,
            PostTitle = post.Title,
            ReadAtUtc = null,
            // 以投递时间排序，避免刚通过审核的回复沉到几天前的通知中。
            CreatedAtUtc = DateTime.UtcNow,
        };

        try
        {
            await _notifications.InsertOneAsync(notif, cancellationToken: cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Code == 11000)
        {
            _logger.LogDebug(ex, "Skipped duplicate notification for reply {ReplyId}", reply.Id);
        }
    }

    public Task DeleteByPostAsync(string postId, CancellationToken cancellationToken = default)
        => DeleteForPostsAsync(_notifications, [postId], cancellationToken);

    internal static async Task DeleteForPostsAsync(IMongoCollection<InAppNotificationRecord> notifications,
        IReadOnlyCollection<string> postIds, CancellationToken ct)
    {
        var linked = Builders<InAppNotificationRecord>.Filter.In(n => n.PostId, postIds);
        // 补投和复核可能与清理交错。批量删除绝不能命中作者的提醒及复核记录。
        var ordinary = Builders<InAppNotificationRecord>.Filter.Ne(n => n.Type, InAppNotificationTypes.DiscussionReminder);
        await notifications.DeleteManyAsync(linked & ordinary, ct);
        await DetachRemindersAsync(notifications, linked, ct);
    }

    internal static Task DetachRemindersAsync(IMongoCollection<InAppNotificationRecord> notifications,
        FilterDefinition<InAppNotificationRecord> linked, CancellationToken ct)
    {
        // The private decision record is also the author's open review and delivery outbox.
        // Erase its source identifiers in the same write. No title or body is retained.
        var f = Builders<InAppNotificationRecord>.Filter;
        var reminders = f.Where(n => n.Type == InAppNotificationTypes.DiscussionReminder
            && n.BatchId == null && n.Reminder != null);
        var target = new BsonDocument("$cond", new BsonArray
        {
            new BsonDocument("$ifNull", new BsonArray { "$Reminder.ReplyId", false }), "reply", "post",
        });
        var detach = Builders<InAppNotificationRecord>.Update.Pipeline(new[]
        {
            new BsonDocument("$set", new BsonDocument
            {
                { "PostId", "" }, { "PostTitle", "" }, { "Reminder.RemovedTargetType", target },
                { "Reminder.ReplyId", "$$REMOVE" },
            }),
        });
        return notifications.UpdateManyAsync(reminders & linked, detach, cancellationToken: ct);
    }
}
