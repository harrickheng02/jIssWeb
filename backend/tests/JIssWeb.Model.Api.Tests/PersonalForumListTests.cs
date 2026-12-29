using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;

namespace JIssWeb.Model.Api.Tests;

[Collection("ForumMe")]
public sealed class PersonalForumListTests(ForumMeIntegrationFixture fx)
{
    private readonly string _me = "author-" + ObjectId.GenerateNewId();
    private readonly DateTime _now = DateTime.UtcNow;
    private IMongoDatabase Db => fx.Factory.Services.GetRequiredService<IMongoClient>().GetDatabase(fx.DatabaseName);
    private IMongoCollection<ForumPostRecord> Posts => Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
    private IMongoCollection<ForumReplyRecord> Replies => Db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
    private IMongoCollection<ForumPostFavoriteRecord> Favorites =>
        Db.GetCollection<ForumPostFavoriteRecord>(ForumMongoSetup.FavoritesCollectionName);
    private IMongoCollection<ForumPostLikeRecord> Likes => Db.GetCollection<ForumPostLikeRecord>(ForumMongoSetup.LikesCollectionName);

    private ForumPostRecord Post(string state = "published", string? owner = null, int daysAgo = 1) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(), State = state, AuthorSubId = owner ?? _me,
        Title = "标题-" + ObjectId.GenerateNewId(), Body = "帖子正文", Excerpt = "摘要-" + ObjectId.GenerateNewId(),
        CreatedAtUtc = _now.AddDays(-daysAgo), Board = "综合",
    };

    private ForumReplyRecord Reply(string post, string state = "published", string? author = null) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(), PostId = post, State = state, AuthorSubId = author ?? _me,
        Body = "给原帖的回复", CreatedAtUtc = _now,
    };

    private ForumPostFavoriteRecord Favorite(string postId, int minutesAgo = 0, string? owner = null) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(), UserSubId = owner ?? _me, PostId = postId,
        CreatedAtUtc = _now.AddMinutes(-minutesAgo),
    };

    private async Task<HttpResponseMessage> Send(string path, HttpMethod? method = null, string role = "member")
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, "/api/forum/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(_me, role));
        return await fx.Client.SendAsync(request);
    }

    private static async Task<JsonElement> Data(HttpResponseMessage res)
    {
        res.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("data").Clone();
    }

    private async Task<JsonElement> Page(string path, string role = "member")
    {
        using var res = await Send("me/" + path, role: role);
        return await Data(res);
    }

    private static JsonElement[] Items(JsonElement page) => page.GetProperty("items").EnumerateArray().ToArray();
    private static string[] Ids(JsonElement page) => Items(page).Select(n => n.GetProperty("id").GetString()!).ToArray();
    private static int Total(JsonElement page) => page.GetProperty("totalCount").GetInt32();

    [Theory]
    [InlineData("posts")]
    [InlineData("replies")]
    public async Task Author_state_is_scoped_before_stable_paging_and_excludes_other_identities(string path)
    {
        var privateParent = Post("arena_pending");
        var parent = Post(owner: "another-author");
        await Posts.InsertManyAsync([privateParent, parent]);
        string first, second, pending;
        if (path == "posts")
        {
            var rows = new[] { Post(), Post(), Post("pending_review"), Post("draft"), Post("deleted"), Post("unknown"),
                Post("pending_review", "other") };
            await Posts.InsertManyAsync(rows);
            (first, second, pending) = (rows[0].Id, rows[1].Id, rows[2].Id);
        }
        else
        {
            var rows = new[] { Reply(parent.Id), Reply(parent.Id), Reply(parent.Id, "pending_review"),
                Reply(parent.Id, "deleted"), Reply(parent.Id, "draft"), Reply(privateParent.Id, "pending_review"),
                Reply(parent.Id, "pending_review", "other") };
            await Replies.InsertManyAsync(rows);
            (first, second, pending) = (rows[0].Id, rows[1].Id, rows[2].Id);
        }

        var selected = await Page(path + "?state=pending_review&pageSize=1&authorSubId=other", "admin");
        Assert.Equal(1, Total(selected));
        Assert.Equal(new[] { pending }, Ids(selected));
        var own = Items(selected).Single();
        Assert.True(own.GetProperty("pendingReview").GetBoolean());
        Assert.Equal(_me, own.GetProperty("authorId").GetString());
        var published = await Page(path + "?state=published&pageSize=1");
        Assert.Equal(2, Total(published));
        Assert.Equal(new[] { second }, Ids(published));
        Assert.Equal(new[] { first }, Ids(await Page(path + "?state=published&pageSize=1&page=2")));
        var both = await Page(path);
        Assert.Equal(new[] { pending, second, first }, Ids(both));
        Assert.Equal(Ids(both), Ids(await Page(path + "?state=all")));
    }

    [Theory]
    [InlineData("posts")]
    [InlineData("replies")]
    public async Task Invalid_state_is_not_interpreted_as_all(string path)
    {
        foreach (var query in new[] { "state=deleted", "state=arena_pending", "state=", "state=published&STATE=pending_review" })
        {
            using var res = await Send("me/" + path + "?" + query);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            Assert.Contains("INVALID_CONTENT_STATE", await res.Content.ReadAsStringAsync());
        }
    }

    [Theory]
    [InlineData("posts")]
    [InlineData("replies")]
    [InlineData("favorites")]
    [InlineData("drafts")]
    public async Task A_personal_page_is_not_cached_and_overflowing_offsets_are_rejected(string path)
    {
        using var overflow = await Send("me/" + path + "?page=2147483647&pageSize=50");
        Assert.Equal(HttpStatusCode.BadRequest, overflow.StatusCode);
        Assert.Contains("INVALID_PAGINATION", await overflow.Content.ReadAsStringAsync());
        using var res = await Send("me/" + path);
        res.EnsureSuccessStatusCode();
        Assert.True(res.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [InlineData("published", false, true)]
    [InlineData("pending_review", true, true)]
    [InlineData("pending_review", false, false)]
    [InlineData("deleted", false, false)]
    [InlineData("draft", false, false)]
    [InlineData("missing", false, false)]
    [InlineData("unexpected", false, false)]
    public async Task A_reply_keeps_its_author_text_but_only_links_to_an_available_thread(
        string state, bool owner, bool available)
    {
        var parent = Post(state, owner ? _me : "other-author");
        if (state != "missing") await Posts.InsertOneAsync(parent);
        var reply = Reply(parent.Id, "pending_review");
        await Replies.InsertOneAsync(reply);
        var page = await Page("replies?state=pending_review", "admin");
        var row = Assert.Single(Items(page));
        Assert.Equal(reply.Id, row.GetProperty("id").GetString());
        Assert.Equal(reply.Body, row.GetProperty("body").GetString());
        Assert.Equal(available, row.GetProperty("postAvailable").GetBoolean());
        if (available) Assert.Equal(parent.Title, row.GetProperty("postTitle").GetString());
        else
        {
            Assert.False(row.TryGetProperty("postTitle", out _));
            Assert.DoesNotContain(parent.Title, row.GetRawText());
        }
        Assert.DoesNotContain(parent.Body, row.GetRawText());
        Assert.DoesNotContain("other-author", row.GetRawText());
        if (state == "missing") return;
        Assert.Equal(0, (await Posts.Find(p => p.Id == parent.Id).SingleAsync()).ViewCount);
        await Posts.UpdateOneAsync(p => p.Id == parent.Id, Builders<ForumPostRecord>.Update.Set(p => p.State, "published"));
        var restored = Assert.Single(Items(await Page("replies")));
        Assert.Equal(parent.Title, restored.GetProperty("postTitle").GetString());
        Assert.True(restored.GetProperty("postAvailable").GetBoolean());
    }

    [Theory]
    [InlineData(ForumMongoSetup.PostsCollectionName, "AuthorSubId")]
    [InlineData(ForumMongoSetup.RepliesCollectionName, "AuthorSubId")]
    [InlineData(ForumMongoSetup.FavoritesCollectionName, "UserSubId")]
    public async Task Owner_and_time_index_covers_the_stable_sort_without_in_memory_sort(string collection, string ownerKey)
    {
        var index = new BsonDocument { { ownerKey, 1 }, { "CreatedAtUtc", -1 }, { "_id", -1 } };
        var find = new BsonDocument
        {
            { "find", collection }, { "filter", new BsonDocument(ownerKey, _me) },
            { "sort", new BsonDocument { { "CreatedAtUtc", -1 }, { "_id", -1 } } },
            { "limit", 20 }, { "hint", index },
        };
        var result = await Db.RunCommandAsync<BsonDocument>(new BsonDocument("explain", find));
        var plan = result["queryPlanner"]["winningPlan"].ToJson();
        Assert.Contains("IXSCAN", plan);
        Assert.DoesNotContain("\"SORT\"", plan);
    }

    [Fact]
    public async Task Favorites_only_page_public_posts_in_saved_order_and_restore_the_original_position()
    {
        var recentPost = Post(owner: "other");
        var earlyPost = Post(owner: "other", daysAgo: 20);
        var oldest = Post(owner: "other", daysAgo: 40);
        var foreign = Post();
        var hidden = new[] { Post("deleted"), Post("pending_review", "other"), Post("draft"), Post("arena_pending"), Post("unknown") };
        await Posts.InsertManyAsync([recentPost, earlyPost, oldest, foreign, ..hidden]);
        var missing = Favorite("missing-" + _me);
        var savedLast = Favorite(oldest.Id, 1);
        await Favorites.InsertManyAsync([
            Favorite(recentPost.Id, 2), Favorite(earlyPost.Id, 1), savedLast, Favorite(foreign.Id, owner: "other"),
            ..hidden.Select(p => Favorite(p.Id)), missing,
        ]);
        await Likes.InsertOneAsync(new ForumPostLikeRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), UserSubId = _me, PostId = oldest.Id, CreatedAtUtc = _now,
        });

        var page = await Page("favorites?pageSize=2&userSubId=other", "admin");
        Assert.Equal(3, Total(page));
        // 最近两次收藏在同一毫秒，按关系编号倒序，顺序与帖子创建时间不同。
        Assert.Equal(new[] { earlyPost.Id, oldest.Id }, Ids(page));
        var row = Items(page)[1];
        Assert.Equal(savedLast.CreatedAtUtc, row.GetProperty("favoritedAtUtc").GetDateTime(), TimeSpan.FromMilliseconds(1));
        Assert.True(row.GetProperty("favoritedByMe").GetBoolean());
        Assert.True(row.GetProperty("likedByMe").GetBoolean());
        Assert.Equal(new[] { recentPost.Id }, Ids(await Page("favorites?pageSize=2&page=2")));
        var observed = await Page("favorites");
        foreach (var p in hidden) Assert.DoesNotContain(p.Title, observed.GetRawText());
        Assert.Equal(3, Total(observed));
        // 列表读取不能静默删除缺失/隐藏记录，亦不能写帖子浏览数。
        Assert.True(await Favorites.Find(f => f.Id == missing.Id).AnyAsync());
        Assert.Equal(0, (await Posts.Find(p => p.Id == oldest.Id).SingleAsync()).ViewCount);
        await Posts.UpdateOneAsync(p => p.Id == hidden[1].Id, Builders<ForumPostRecord>.Update.Set(p => p.State, "published"));
        var restored = await Page("favorites?pageSize=1");
        Assert.Equal(4, Total(restored));
        Assert.Equal(new[] { hidden[1].Id }, Ids(restored));
        var empty = await Page("favorites?page=3&pageSize=2");
        Assert.Equal(4, Total(empty));
        Assert.Empty(Ids(empty));
    }

    [Theory]
    [InlineData("pending_review")]
    [InlineData("deleted")]
    [InlineData("draft")]
    [InlineData("arena_pending")]
    [InlineData("unknown")]
    [InlineData("missing")]
    public async Task Non_public_posts_refuse_engagement_even_for_admins_and_existing_relations(string state)
    {
        var target = Post(state);
        if (state != "missing") await Posts.InsertOneAsync(target);
        var postId = target.Id;
        foreach (var kind in new[] { "favorite", "like" })
        {
            using var add = await Send($"posts/{postId}/{kind}", HttpMethod.Post, "admin");
            Assert.Equal(HttpStatusCode.NotFound, add.StatusCode);
            Assert.Contains("NOT_FOUND", await add.Content.ReadAsStringAsync());
        }
        Assert.False(await Likes.Find(x => x.PostId == postId).AnyAsync());
        Assert.False(await Favorites.Find(x => x.PostId == postId).AnyAsync());
        await Favorites.InsertOneAsync(Favorite(postId));
        await Likes.InsertOneAsync(new ForumPostLikeRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), PostId = postId, UserSubId = _me, CreatedAtUtc = _now,
        });
        foreach (var kind in new[] { "favorite", "like" })
        {
            using var remove = await Send($"posts/{postId}/{kind}", HttpMethod.Delete);
            Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
        }
        Assert.True(await Likes.Find(x => x.PostId == postId).AnyAsync());
        Assert.True(await Favorites.Find(x => x.PostId == postId).AnyAsync());
        Assert.Equal(0, Total(await Page("favorites")));
        if (state == "missing") return;
        var unchanged = await Posts.Find(p => p.Id == postId).SingleAsync();
        Assert.Equal(0, unchanged.LikeCount);
        Assert.Equal(0, unchanged.FavoriteCount);
    }

    // 在真实 Mongo 写命令发送前同步另一条独立连接，避免靠延迟碰运气。
    private async Task<PostEngagementSnapshot?> Interleave(
        Func<CommandStartedEvent, bool> beforeWrite,
        Func<ForumEngagementService, Task<PostEngagementSnapshot?>> operation,
        Func<Task> other)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim(false);
        var settings = Db.Client.Settings.Clone();
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(e =>
        {
            if (!reached.Task.IsCompleted && beforeWrite(e) && reached.TrySetResult())
                resume.Wait(TimeSpan.FromSeconds(15));
        });
        using var client = new MongoClient(settings);
        using var scope = fx.Factory.Services.CreateScope();
        var service = ActivatorUtilities.CreateInstance<ForumEngagementService>(scope.ServiceProvider, client);
        var first = Task.Run(() => operation(service));
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await other();
        }
        finally
        {
            resume.Set();
        }
        return await first;
    }

    private static bool SavingFavoriteTotal(CommandStartedEvent e) =>
        e.CommandName == "update" && e.Command["update"] == ForumMongoSetup.PostsCollectionName
        && e.Command["updates"][0]["u"].AsBsonDocument.TryGetValue("$set", out var fields)
        && fields.AsBsonDocument.Contains("FavoriteCount");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failed_counter_write_rolls_back_only_the_current_change_and_permits_retry(bool adding)
    {
        var post = Post();
        await Posts.InsertOneAsync(post);
        if (!adding)
        {
            using var saved = await Send($"posts/{post.Id}/favorite", HttpMethod.Post);
            saved.EnsureSuccessStatusCode();
        }
        var before = await Favorites.Find(f => f.PostId == post.Id).SingleOrDefaultAsync();
        var settings = Db.Client.Settings.Clone();
        var fault = 1;
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(e =>
        {
            if (SavingFavoriteTotal(e) && Interlocked.Exchange(ref fault, 0) == 1)
                throw new TimeoutException("Simulated interrupted favorite count write");
        });
        using var client = new MongoClient(settings);
        using var scope = fx.Factory.Services.CreateScope();
        var service = ActivatorUtilities.CreateInstance<ForumEngagementService>(scope.ServiceProvider, client);
        Task<PostEngagementSnapshot?> Change() =>
            adding ? service.FavoriteAsync(post.Id, _me) : service.UnfavoriteAsync(post.Id, _me);

        await Assert.ThrowsAsync<TimeoutException>(Change);
        var stored = await Posts.Find(p => p.Id == post.Id).SingleAsync();
        Assert.Equal(adding ? 0 : 1, stored.FavoriteCount);
        Assert.Null(stored.PendingFavoriteCount);
        var after = await Favorites.Find(f => f.PostId == post.Id).SingleOrDefaultAsync();
        Assert.Equal(before?.Id, after?.Id);
        Assert.Equal(before?.CreatedAtUtc, after?.CreatedAtUtc);
        var retried = await Change();
        Assert.Equal(adding, retried?.FavoritedByMe);
        Assert.Equal(adding ? 1 : 0, retried?.FavoriteCount);
    }

    [Fact]
    public async Task A_completed_recount_cannot_be_overwritten_by_a_delayed_writer()
    {
        var post = Post();
        await Posts.InsertOneAsync(post);
        using var scope = fx.Factory.Services.CreateScope();
        var second = scope.ServiceProvider.GetRequiredService<ForumEngagementService>();
        await Interleave(SavingFavoriteTotal, first => first.FavoriteAsync(post.Id, _me),
            () => second.FavoriteAsync(post.Id, "another"));
        var stored = await Posts.Find(p => p.Id == post.Id).SingleAsync();
        Assert.Equal(2, stored.FavoriteCount);
        Assert.Null(stored.PendingFavoriteCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_overlapping_changes_each_restore_their_own_relation_when_hidden(bool adding)
    {
        var post = Post();
        post.FavoriteCount = adding ? 0 : 2;
        await Posts.InsertOneAsync(post);
        if (!adding) await Favorites.InsertManyAsync([Favorite(post.Id, 13), Favorite(post.Id, 7, "other")]);
        var before = await Favorites.Find(f => f.PostId == post.Id).SortBy(f => f.Id).ToListAsync();
        Task<PostEngagementSnapshot?> Change(ForumEngagementService service, string user) =>
            adding ? service.FavoriteAsync(post.Id, user) : service.UnfavoriteAsync(post.Id, user);

        var first = await Interleave(SavingFavoriteTotal, service => Change(service, _me), async () =>
        {
            var second = await Interleave(SavingFavoriteTotal, service => Change(service, "other"),
                () => Posts.UpdateOneAsync(p => p.Id == post.Id,
                    Builders<ForumPostRecord>.Update.Set(p => p.State, "pending_review")));
            Assert.Null(second);
        });
        Assert.Null(first);
        var after = await Favorites.Find(f => f.PostId == post.Id).SortBy(f => f.Id).ToListAsync();
        Assert.Equal(before.Select(f => (f.Id, f.UserSubId, f.CreatedAtUtc)),
            after.Select(f => (f.Id, f.UserSubId, f.CreatedAtUtc)));
        var stored = await Posts.Find(p => p.Id == post.Id).SingleAsync();
        Assert.Null(stored.PendingFavoriteCount);
        Assert.Equal(before.Count, stored.FavoriteCount);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Disappearance_after_count_commit_keeps_relations_and_totals_consistent(bool adding, bool like)
    {
        var post = Post();
        post.LikeCount = like && !adding ? 1 : 0;
        post.FavoriteCount = !like && !adding ? 1 : 0;
        await Posts.InsertOneAsync(post);
        if (!adding && like) await Likes.InsertOneAsync(new ForumPostLikeRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), PostId = post.Id, UserSubId = _me, CreatedAtUtc = _now,
        });
        if (!adding && !like) await Favorites.InsertOneAsync(Favorite(post.Id, 3));
        Task<PostEngagementSnapshot?> Change(ForumEngagementService service) => like
            ? adding ? service.LikeAsync(post.Id, _me) : service.UnlikeAsync(post.Id, _me)
            : adding ? service.FavoriteAsync(post.Id, _me) : service.UnfavoriteAsync(post.Id, _me);

        var result = await Interleave(e => e.CommandName == "find" && e.Command["find"] == ForumMongoSetup.PostsCollectionName &&
                e.Command.TryGetValue("projection", out var projection) && projection.AsBsonDocument.Contains("LikeCount"),
            Change, () => Posts.UpdateOneAsync(p => p.Id == post.Id, Builders<ForumPostRecord>.Update.Set(p => p.State, "deleted")));
        Assert.Null(result);
        var stored = await Posts.Find(p => p.Id == post.Id).SingleAsync();
        Assert.Equal(post.LikeCount, await Likes.CountDocumentsAsync(x => x.PostId == post.Id));
        Assert.Equal(post.FavoriteCount, await Favorites.CountDocumentsAsync(x => x.PostId == post.Id));
        Assert.Equal(post.LikeCount, stored.LikeCount);
        Assert.Equal(post.FavoriteCount, stored.FavoriteCount);
        Assert.Null(stored.PendingLikeCount);
        Assert.Null(stored.PendingFavoriteCount);
    }

    [Fact]
    public async Task Visibility_is_rechecked_before_publishing_the_total()
    {
        var post = Post();
        await Posts.InsertOneAsync(post);
        var result = await Interleave(SavingFavoriteTotal, first => first.FavoriteAsync(post.Id, _me),
            () => Posts.UpdateOneAsync(p => p.Id == post.Id,
                Builders<ForumPostRecord>.Update.Set(p => p.State, "deleted")));
        Assert.Null(result);
        var stored = await Posts.Find(p => p.Id == post.Id).SingleAsync();
        Assert.Equal(0, stored.FavoriteCount);
        Assert.Null(stored.PendingFavoriteCount);
        Assert.False(await Favorites.Find(f => f.PostId == post.Id).AnyAsync());
    }

    [Fact]
    public async Task Overlapping_favorites_never_overwrite_a_later_count_with_an_earlier_total()
    {
        var post = Post();
        await Posts.InsertOneAsync(post);
        using var scope = fx.Factory.Services.CreateScope();
        var second = scope.ServiceProvider.GetRequiredService<ForumEngagementService>();
        var snapshot = await Interleave(
            e => e.CommandName == "update" && e.Command["update"] == ForumMongoSetup.PostsCollectionName,
            first => first.FavoriteAsync(post.Id, _me),
            () => second.FavoriteAsync(post.Id, "another"));
        Assert.Equal(2, await Favorites.CountDocumentsAsync(f => f.PostId == post.Id));
        Assert.Equal(2, (await Posts.Find(p => p.Id == post.Id).SingleAsync()).FavoriteCount);
        Assert.Equal(2, snapshot?.FavoriteCount);
    }

    [Theory]
    [InlineData("like", true)]
    [InlineData("favorite", true)]
    [InlineData("like", false)]
    [InlineData("favorite", false)]
    public async Task Hiding_the_post_during_an_interaction_preserves_the_previous_relation_and_count(
        string kind, bool adding)
    {
        var post = Post();
        await Posts.InsertOneAsync(post);
        if (!adding)
        {
            using var added = await Send($"posts/{post.Id}/{kind}", HttpMethod.Post);
            added.EnsureSuccessStatusCode();
        }
        var originalFavorite = await Favorites.Find(f => f.PostId == post.Id).SingleOrDefaultAsync();
        var originalLike = await Likes.Find(l => l.PostId == post.Id).SingleOrDefaultAsync();
        var result = await Interleave(
            e => e.CommandName is "insert" or "delete" or "findAndModify" &&
                e.Command[e.CommandName].AsString is ForumMongoSetup.FavoritesCollectionName or ForumMongoSetup.LikesCollectionName,
            first => (kind, adding) switch
            {
                ("favorite", true) => first.FavoriteAsync(post.Id, _me),
                ("favorite", false) => first.UnfavoriteAsync(post.Id, _me),
                ("like", true) => first.LikeAsync(post.Id, _me),
                _ => first.UnlikeAsync(post.Id, _me),
            },
            () => Posts.UpdateOneAsync(p => p.Id == post.Id,
                Builders<ForumPostRecord>.Update.Set(p => p.State, "pending_review")));
        Assert.Null(result);
        var stored = await Posts.Find(p => p.Id == post.Id).SingleAsync();
        Assert.Equal(originalFavorite is null ? 0 : 1, stored.FavoriteCount);
        Assert.Equal(originalLike is null ? 0 : 1, stored.LikeCount);
        var favorite = await Favorites.Find(f => f.PostId == post.Id).SingleOrDefaultAsync();
        Assert.Equal(originalFavorite?.Id, favorite?.Id);
        Assert.Equal(originalFavorite?.CreatedAtUtc, favorite?.CreatedAtUtc);
        Assert.Equal(originalLike?.Id, (await Likes.Find(l => l.PostId == post.Id).SingleOrDefaultAsync())?.Id);
    }

    [Theory]
    [InlineData("like")]
    [InlineData("favorite")]
    public async Task Removing_a_new_relation_while_its_counter_is_still_pending_does_not_leave_a_phantom_count(string kind)
    {
        var post = Post();
        await Posts.InsertOneAsync(post);
        using var scope = fx.Factory.Services.CreateScope();
        var second = scope.ServiceProvider.GetRequiredService<ForumEngagementService>();
        await Interleave(
            e => e.CommandName == "update" && e.Command["update"] == ForumMongoSetup.PostsCollectionName,
            first => kind == "like" ? first.LikeAsync(post.Id, _me) : first.FavoriteAsync(post.Id, _me),
            () => kind == "like" ? second.UnlikeAsync(post.Id, _me) : second.UnfavoriteAsync(post.Id, _me));
        var stored = await Posts.Find(p => p.Id == post.Id).SingleAsync();
        Assert.Equal(0, stored.LikeCount);
        Assert.Equal(0, stored.FavoriteCount);
        Assert.False(await Likes.Find(l => l.PostId == post.Id).AnyAsync());
        Assert.False(await Favorites.Find(f => f.PostId == post.Id).AnyAsync());
    }

    [Fact]
    public async Task Detail_and_reply_reads_are_not_cached_across_accounts()
    {
        var post = Post();
        await Posts.InsertOneAsync(post);
        var reply = Reply(post.Id, "pending_review");
        await Replies.InsertOneAsync(reply);
        await Favorites.InsertOneAsync(Favorite(post.Id));
        using var detail = await Send($"posts/{post.Id}");
        using var replies = await Send($"posts/{post.Id}/replies");
        Assert.True((await Data(detail)).GetProperty("favoritedByMe").GetBoolean());
        Assert.Equal(reply.Id, Assert.Single((await Data(replies)).EnumerateArray()).GetProperty("id").GetString());
        Assert.True(detail.Headers.CacheControl?.NoStore);
        Assert.True(replies.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Repeat_add_and_remove_keep_the_real_counts_and_original_favorite_time()
    {
        var target = Post(owner: "other");
        await Posts.InsertOneAsync(target);
        var postId = target.Id;
        async Task<JsonElement> Act(string kind, HttpMethod method)
        {
            using var result = await Send($"posts/{postId}/{kind}", method);
            return await Data(result);
        }

        var first = await Act("favorite", HttpMethod.Post);
        Assert.True(first.GetProperty("favoritedByMe").GetBoolean());
        var original = await Favorites.Find(x => x.PostId == postId).SingleAsync();
        await Act("favorite", HttpMethod.Post);
        Assert.Equal(original.Id, (await Favorites.Find(x => x.PostId == postId).SingleAsync()).Id);
        await Act("like", HttpMethod.Post);
        var both = await Act("like", HttpMethod.Post);
        Assert.Equal(1, both.GetProperty("likeCount").GetInt32());
        Assert.Equal(1, both.GetProperty("favoriteCount").GetInt32());
        Assert.True(both.GetProperty("likedByMe").GetBoolean());
        Assert.True(both.GetProperty("favoritedByMe").GetBoolean());
        Assert.Equal(new[] { postId }, Ids(await Page("favorites")));
        await Act("favorite", HttpMethod.Delete);
        var removed = await Act("favorite", HttpMethod.Delete);
        Assert.Equal(0, removed.GetProperty("favoriteCount").GetInt32());
        Assert.True(removed.GetProperty("likedByMe").GetBoolean());
        Assert.Equal(0, Total(await Page("favorites")));
        await Act("like", HttpMethod.Delete);
        Assert.Equal(0, (await Act("like", HttpMethod.Delete)).GetProperty("likeCount").GetInt32());
    }
}
