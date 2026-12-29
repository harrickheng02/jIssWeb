using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver.Core.Events;
using MongoDB.Driver;
using static JIssWeb.Model.Api.Tests.DiscussionReminderFixture;

namespace JIssWeb.Model.Api.Tests;

[Collection("DiscussionReminders")]
public class DiscussionReminderDeliveryTests(DiscussionReminderFixture fx)
{
    private DiscussionReminderDelivery Delivery => fx.Factory.Services.GetRequiredService<DiscussionReminderDelivery>();

    [Fact]
    public async Task An_outage_does_not_block_publication_and_concurrent_retries_keep_a_single_read_receipt()
    {
        var op = NewId();
        var writer = NewId();
        string postId, replyId;
        await fx.Validate(ForumMongoSetup.NotificationsCollectionName, new("Type", new BsonDocument("$ne", "DiscussionReminder")));
        try
        {
            postId = await fx.Post(op);
            var reply = await fx.Send(writer, $"/api/forum/posts/{postId}/replies", new { body = "回复" });
            replyId = reply.GetProperty("id").GetString()!;
            Assert.False(await fx.Notices.Find(n => n.Type == "DiscussionReminder" && n.PostId == postId).AnyAsync());
        }
        finally { await fx.Validate(ForumMongoSetup.NotificationsCollectionName, new()); }

        var pending = (await fx.Replies.Find(r => r.Id == replyId).SingleAsync()).Reminder;
        Assert.True(pending!.Pending);
        await Task.WhenAll(Delivery.RunOnceAsync(), Delivery.RunOnceAsync());
        Assert.Equal(postId, (await fx.Notice(op)).PostId);
        var notice = await fx.Notice(writer);
        Assert.Equal(replyId, notice.Reminder!.ReplyId);
        Assert.False((await fx.Posts.Find(p => p.Id == postId).SingleAsync()).Reminder!.Pending);
        Assert.False((await fx.Replies.Find(r => r.Id == replyId).SingleAsync()).Reminder!.Pending);

        // Simulate a restart after the insert but before acknowledging the outbox.
        var readAt = DateTime.UnixEpoch.AddDays(1);
        await fx.Notices.UpdateOneAsync(n => n.Id == notice.Id, Builders<InAppNotificationRecord>.Update.Set(n => n.ReadAtUtc, readAt));
        await fx.Replies.UpdateOneAsync(r => r.Id == replyId, Builders<ForumReplyRecord>.Update.Set(r => r.Reminder, pending));
        await Delivery.RunOnceAsync();
        Assert.Equal(readAt, (await fx.Notice(writer)).ReadAtUtc);
        Assert.False((await fx.Replies.Find(r => r.Id == replyId).SingleAsync()).Reminder!.Pending);
    }

    [Fact]
    public async Task Delivery_only_keeps_an_opaque_version_reference_on_the_content_even_if_acknowledgement_must_retry()
    {
        var writer = NewId();
        var post = await fx.Post(NewId());
        string reply;
        await fx.Validate(ForumMongoSetup.RepliesCollectionName, new("Reminder.Pending", new BsonDocument("$ne", false)));
        try
        {
            var response = await fx.Send(writer, $"/api/forum/posts/{post}/replies", new { body = "语气测试" });
            reply = response.GetProperty("id").GetString()!;
            var sent = await fx.Notice(writer);
            var source = await fx.Replies.Find(r => r.Id == reply).SingleAsync();
            Assert.True(source.Reminder!.Pending);
            Assert.Equal(sent.Id, source.Reminder.Id);
            await fx.Send(writer, $"/api/forum/reminders/{sent.Id}/feedback", new { value = "helpful" });
        }
        finally { await fx.Validate(ForumMongoSetup.RepliesCollectionName, new()); }
        await Delivery.RunOnceAsync();
        var saved = await fx.Notice(writer);
        Assert.Equal("heated_language", saved.Reminder!.Kind);
        Assert.Equal("helpful", saved.Reminder.Feedback);
        foreach (var (name, id) in new[] { (ForumMongoSetup.PostsCollectionName, post), (ForumMongoSetup.RepliesCollectionName, reply) })
        {
            var source = await fx.Db.GetCollection<BsonDocument>(name).Find(new BsonDocument("_id", id)).SingleAsync();
            var ticket = source["Reminder"].AsBsonDocument;
            Assert.False(ticket["Pending"].AsBoolean);
            Assert.False(ticket.Contains("Kind"));
            Assert.False(ticket.Contains("Confidence"));
            Assert.False(ticket.Contains("CreatedAtUtc"));
            Assert.Equal(2, ticket.ElementCount);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Erasure_between_selection_and_insert_cannot_restore_a_private_source_link(bool reply)
    {
        var writer = NewId();
        string post, ticket;
        await fx.Validate(ForumMongoSetup.NotificationsCollectionName, new("Type", new BsonDocument("$ne", "DiscussionReminder")));
        try
        {
            post = await fx.Post(writer, reply ? "普通正文" : "语气测试");
            if (reply)
            {
                var response = await fx.Send(NewId(), "/api/forum/posts/" + post + "/replies", new { body = "语气测试" });
                var id = response.GetProperty("id").GetString()!;
                ticket = (await fx.Replies.Find(r => r.Id == id).SingleAsync()).Reminder!.Id;
            }
            else ticket = (await fx.Posts.Find(p => p.Id == post).SingleAsync()).Reminder!.Id;
        }
        finally { await fx.Validate(ForumMongoSetup.NotificationsCollectionName, new()); }

        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        var settings = fx.Db.Client.Settings.Clone();
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(e =>
        {
            if (e.CommandName == "insert" && e.Command["insert"] == ForumMongoSetup.NotificationsCollectionName &&
                e.Command["documents"][0]["_id"] == ticket && reached.TrySetResult())
                resume.Wait(TimeSpan.FromSeconds(15));
        });
        using var client = new MongoClient(settings);
        var worker = ActivatorUtilities.CreateInstance<DiscussionReminderDelivery>(fx.Factory.Services, client);
        var retry = Task.Run(() => worker.RunOnceAsync());
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var url = "/api/forum/posts/" + post;
            await fx.Send(writer, url, method: HttpMethod.Delete);
            if (!reply) await fx.Send(writer, url + "/permanent", method: HttpMethod.Delete);
            else
            {
                await fx.Posts.UpdateOneAsync(p => p.Id == post,
                    Builders<ForumPostRecord>.Update.Set(p => p.DeletedAtUtc, DateTime.UtcNow.AddYears(-2)));
                using var cleaner = ActivatorUtilities.CreateInstance<DraftCleanupBackgroundService>(fx.Factory.Services);
                await cleaner.PurgePassAsync(CancellationToken.None);
            }
            Assert.False(await fx.Posts.Find(p => p.Id == post).AnyAsync());
        }
        finally
        {
            resume.Set();
            await retry;
        }
        Assert.False(await fx.Notices.Find(n => n.PostId == post || n.Id == ticket).AnyAsync());
    }

    [Fact]
    public async Task Erasure_cannot_delete_a_review_accepted_during_notification_cleanup()
    {
        var author = NewId();
        var postId = await fx.Post(author, "语气测试");
        var notice = await fx.Notice(author);
        await fx.Notices.DeleteOneAsync(n => n.Id == notice.Id);
        await fx.Posts.DeleteOneAsync(p => p.Id == postId);

        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        var settings = fx.Db.Client.Settings.Clone();
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(e =>
        {
            if (e.CommandName == "delete" && e.Command["delete"] == ForumMongoSetup.NotificationsCollectionName &&
                reached.TrySetResult()) resume.Wait(TimeSpan.FromSeconds(15));
        });
        using var client = new MongoClient(settings);
        var cleaner = ActivatorUtilities.CreateInstance<ForumNotificationWriter>(fx.Factory.Services, client);
        var cleanup = Task.Run(() => cleaner.DeleteByPostAsync(postId));
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await fx.Notices.InsertOneAsync(notice);
            var accepted = await fx.Send(author, $"/api/forum/reminders/{notice.Id}/request-review", new { reason = "quotation" });
            Assert.Equal("requested", accepted.GetProperty("status").GetString());
        }
        finally
        {
            resume.Set();
            await cleanup;
        }
        var kept = await fx.Notice(author);
        Assert.Equal(notice.Id, kept.Id);
        Assert.Equal("requested", kept.Reminder!.Status);
        Assert.NotNull(kept.Reminder.RequestedAtUtc);
        Assert.Equal("post", kept.Reminder.RemovedTargetType);
        Assert.Empty(kept.PostId);
    }

    [Fact]
    public async Task Delivery_never_replays_a_superseded_version_or_a_reply_under_a_hidden_parent()
    {
        var op = NewId();
        var writer = NewId();
        await fx.Validate(ForumMongoSetup.NotificationsCollectionName, new("Type", new BsonDocument("$ne", "DiscussionReminder")));
        try
        {
            var post = await fx.Post(op);
            var url = "/api/forum/posts/" + post;
            await fx.Send(writer, url + "/replies", new { body = "回复" });
            await fx.Send(op, url, new { body = "普通正文" }, HttpMethod.Put);
            await fx.Posts.UpdateOneAsync(p => p.Id == post, Builders<ForumPostRecord>.Update.Set(p => p.State, "deleted"));
        }
        finally { await fx.Validate(ForumMongoSetup.NotificationsCollectionName, new()); }
        await Delivery.RunOnceAsync();
        Assert.False(await fx.Notices.Find(n => n.Type == "DiscussionReminder" &&
            (n.RecipientSubId == op || n.RecipientSubId == writer)).AnyAsync());
    }
}
