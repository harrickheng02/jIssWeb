using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using JIssWeb.Common.Options;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

/// <summary>Issue #29 change-E：Mongo 屏蔽词注册表、权限/CRUD、TTL 热刷新与静态配置迁移。</summary>
[Collection("ForumAntiSpam")]
public sealed class ForumBlockedWordsAdminTests : IAsyncLifetime
{
    private readonly ForumAntiSpamIntegrationFixture _fx;
    private const string BaseUrl = "/api/forum/admin/blocked-words";

    public ForumBlockedWordsAdminTests(ForumAntiSpamIntegrationFixture fx) => _fx = fx;

    public Task InitializeAsync() => ClearRegistryAsync();

    public Task DisposeAsync() => ClearRegistryAsync();

    private async Task ClearRegistryAsync()
    {
        var mongo = _fx.Factory.Services.GetRequiredService<IMongoClient>();
        var dbName = _fx.Factory.Services.GetRequiredService<IOptions<MongoSettings>>().Value.DatabaseName;
        await mongo.GetDatabase(dbName)
            .GetCollection<ForumBlockedWordRecord>(ForumMongoSetup.BlockedWordsCollectionName)
            .DeleteManyAsync(FilterDefinition<ForumBlockedWordRecord>.Empty);
        await mongo.GetDatabase(dbName)
            .GetCollection<MongoDB.Bson.BsonDocument>(ForumMongoSetup.MigrationsCollectionName)
            .DeleteManyAsync(FilterDefinition<MongoDB.Bson.BsonDocument>.Empty);
    }

    private async Task<IMongoCollection<ForumBlockedWordRecord>> CollectionAsync(WebApplicationFactory<Program> factory)
    {
        await Task.CompletedTask;
        var mongo = factory.Services.GetRequiredService<IMongoClient>();
        var dbName = factory.Services.GetRequiredService<IOptions<MongoSettings>>().Value.DatabaseName;
        return mongo.GetDatabase(dbName).GetCollection<ForumBlockedWordRecord>(ForumMongoSetup.BlockedWordsCollectionName);
    }

    private WebApplicationFactory<Program> RegistryFactory(
        Action<IWebHostBuilder>? configure = null,
        bool enabled = true,
        string handling = "reject",
        int cacheTtlSeconds = 30)
    {
        return _fx.CreateFactory(b =>
        {
            b.UseSetting("Forum:BlockedWords:Enabled", enabled ? "true" : "false");
            b.UseSetting("Forum:BlockedWords:UseRegistry", "true");
            b.UseSetting("Forum:BlockedWords:Handling", handling);
            b.UseSetting("Forum:BlockedWords:CacheTtlSeconds", cacheTtlSeconds.ToString());
            configure?.Invoke(b);
        });
    }

    private static HttpRequestMessage Req(
        HttpMethod method,
        string url,
        string? sub = null,
        string? role = null,
        object? body = null,
        string? accountType = null,
        string? forumBoardIdsJson = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (sub is not null)
        {
            req.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer", JwtTestTokens.CreateAccessToken(sub, role ?? ForumRoleClaim.Member, forumBoardIdsJson, accountType));
        }
        if (body is not null)
            req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return req;
    }

    private static async Task AssertCodeAsync(HttpResponseMessage res, string code)
    {
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal(code, doc.RootElement.GetProperty("code").GetString());
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage res)
    {
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("data").Clone();
    }

    private static object Article(string title, string body) => new { title, body, boardId = "general" };

    [Fact]
    public async Task Crud_is_moderator_admin_only_and_supports_create_list_update_delete()
    {
        using var factory = RegistryFactory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.SendAsync(Req(HttpMethod.Get, BaseUrl))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.SendAsync(Req(HttpMethod.Get, BaseUrl, "member-x", ForumRoleClaim.Member))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.SendAsync(Req(HttpMethod.Post, BaseUrl, "member-x", ForumRoleClaim.Member, new { word = "nope" }))).StatusCode);

        var create = await client.SendAsync(Req(HttpMethod.Post, BaseUrl, "mod-owner", ForumRoleClaim.Moderator,
            new { word = "  BadWord  " }));
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var created = await DataAsync(create);
        var id = created.GetProperty("id").GetString()!;
        Assert.Equal("badword", created.GetProperty("word").GetString());
        Assert.True(created.GetProperty("isEnabled").GetBoolean());
        Assert.Equal("mod-owner", created.GetProperty("createdBy").GetString());
        Assert.False(string.IsNullOrWhiteSpace(created.GetProperty("createdAtUtc").GetString()));

        var list = await client.SendAsync(Req(HttpMethod.Get, BaseUrl, "admin-x", ForumRoleClaim.Admin));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = await DataAsync(list);
        Assert.Equal(1, page.GetProperty("totalCount").GetInt32());
        Assert.Equal("badword", page.GetProperty("items")[0].GetProperty("word").GetString());

        var duplicate = await client.SendAsync(Req(HttpMethod.Post, BaseUrl, "admin-x", ForumRoleClaim.Admin,
            new { word = "  BADWORD  " }));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        await AssertCodeAsync(duplicate, "BLOCKED_WORD_CONFLICT");

        var disabled = await client.SendAsync(Req(HttpMethod.Patch, $"{BaseUrl}/{id}", "mod-owner", ForumRoleClaim.Moderator,
            new { isEnabled = false }));
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        var disabledData = await DataAsync(disabled);
        Assert.False(disabledData.GetProperty("isEnabled").GetBoolean());
        Assert.Equal("mod-owner", disabledData.GetProperty("updatedBy").GetString());

        var renamed = await client.SendAsync(Req(HttpMethod.Patch, $"{BaseUrl}/{id}", "admin-x", ForumRoleClaim.Admin,
            new { word = "RenamedWord", isEnabled = true }));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var renamedData = await DataAsync(renamed);
        Assert.Equal("renamedword", renamedData.GetProperty("word").GetString());
        Assert.True(renamedData.GetProperty("isEnabled").GetBoolean());
        Assert.Equal("admin-x", renamedData.GetProperty("updatedBy").GetString());

        var filtered = await DataAsync(await client.SendAsync(
            Req(HttpMethod.Get, $"{BaseUrl}?q=renamed&isEnabled=true", "admin-x", ForumRoleClaim.Admin)));
        Assert.Equal(1, filtered.GetProperty("totalCount").GetInt32());

        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.SendAsync(Req(HttpMethod.Delete, $"{BaseUrl}/{id}", "member-x", ForumRoleClaim.Member))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.SendAsync(Req(HttpMethod.Delete, $"{BaseUrl}/{id}", "mod-owner", ForumRoleClaim.Moderator))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.SendAsync(Req(HttpMethod.Delete, $"{BaseUrl}/{id}", "mod-owner", ForumRoleClaim.Moderator))).StatusCode);

        var empty = await DataAsync(await client.SendAsync(Req(HttpMethod.Get, BaseUrl, "mod-owner", ForumRoleClaim.Moderator)));
        Assert.Equal(0, empty.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Invalid_words_and_empty_patch_are_rejected_without_writing()
    {
        using var factory = RegistryFactory();
        using var client = factory.CreateClient();

        var blank = await client.SendAsync(Req(HttpMethod.Post, BaseUrl, "mod-1", ForumRoleClaim.Moderator, new { word = "   " }));
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        await AssertCodeAsync(blank, "INVALID_BLOCKED_WORD");

        var tooLong = await client.SendAsync(Req(HttpMethod.Post, BaseUrl, "mod-1", ForumRoleClaim.Moderator, new { word = new string('x', 65) }));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        await AssertCodeAsync(tooLong, "INVALID_BLOCKED_WORD");

        var created = await DataAsync(await client.SendAsync(
            Req(HttpMethod.Post, BaseUrl, "mod-1", ForumRoleClaim.Moderator, new { word = "validword" })));
        var id = created.GetProperty("id").GetString()!;
        var createdOther = await DataAsync(await client.SendAsync(
            Req(HttpMethod.Post, BaseUrl, "mod-1", ForumRoleClaim.Moderator, new { word = "otherword" })));
        var otherId = createdOther.GetProperty("id").GetString()!;

        var renameConflict = await client.SendAsync(Req(HttpMethod.Patch, $"{BaseUrl}/{otherId}", "mod-1",
            ForumRoleClaim.Moderator, new { word = " VALIDWORD " }));
        Assert.Equal(HttpStatusCode.Conflict, renameConflict.StatusCode);
        await AssertCodeAsync(renameConflict, "BLOCKED_WORD_CONFLICT");

        var noFields = await client.SendAsync(Req(HttpMethod.Patch, $"{BaseUrl}/{id}", "mod-1", ForumRoleClaim.Moderator, new { }));
        Assert.Equal(HttpStatusCode.BadRequest, noFields.StatusCode);
        await AssertCodeAsync(noFields, "NO_FIELDS_TO_UPDATE");

        var missing = await client.SendAsync(Req(HttpMethod.Patch, $"{BaseUrl}/no-such-id", "mod-1", ForumRoleClaim.Moderator,
            new { isEnabled = false }));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        await AssertCodeAsync(missing, "BLOCKED_WORD_NOT_FOUND");

        var col = await CollectionAsync(factory);
        Assert.Equal(2, await col.CountDocumentsAsync(FilterDefinition<ForumBlockedWordRecord>.Empty));
        Assert.True(await col.Find(x => x.Word == "otherword").AnyAsync());
    }

    [Fact]
    public async Task Board_scoped_moderator_cannot_manage_global_registry_but_admin_or_global_moderator_can()
    {
        using var factory = RegistryFactory(b =>
        {
            b.UseSetting("Forum:Boards:1:Id", "tech");
            b.UseSetting("Forum:Boards:1:Title", "技术");
        });
        using var client = factory.CreateClient();

        var admin = await client.SendAsync(Req(HttpMethod.Post, BaseUrl, "admin-global", ForumRoleClaim.Admin,
            body: new { word = "globalword" }));
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);

        var scopedGet = await client.SendAsync(Req(HttpMethod.Get, BaseUrl, "scoped-mod", ForumRoleClaim.Moderator,
            forumBoardIdsJson: "[\"general\"]"));
        Assert.Equal(HttpStatusCode.Forbidden, scopedGet.StatusCode);
        var scopedPost = await client.SendAsync(Req(HttpMethod.Post, BaseUrl, "scoped-mod", ForumRoleClaim.Moderator,
            body: new { word = "scopedword" }, forumBoardIdsJson: "[\"general\"]"));
        Assert.Equal(HttpStatusCode.Forbidden, scopedPost.StatusCode);
        var scopedDelete = await client.SendAsync(Req(HttpMethod.Delete, $"{BaseUrl}/does-not-matter", "scoped-mod",
            ForumRoleClaim.Moderator, forumBoardIdsJson: "[\"general\"]"));
        Assert.Equal(HttpStatusCode.Forbidden, scopedDelete.StatusCode);

        var globalModerator = await client.SendAsync(Req(HttpMethod.Get, BaseUrl, "global-mod", ForumRoleClaim.Moderator,
            forumBoardIdsJson: "[\"general\",\"tech\",\"game\",\"rant\",\"qa\"]"));
        Assert.Equal(HttpStatusCode.OK, globalModerator.StatusCode);

        var col = await CollectionAsync(factory);
        Assert.Equal(1, await col.CountDocumentsAsync(FilterDefinition<ForumBlockedWordRecord>.Empty));
    }

    [Fact]
    public async Task Registry_crud_hot_refreshes_filter_and_covers_create_publish_edit_and_reply()
    {
        using var factory = RegistryFactory();
        using var client = factory.CreateClient();
        const string sub = "registry-write-paths";

        // 先缓存一个空的启用词表；同时准备一份含待屏蔽词的草稿与一篇干净帖子。
        var draftRes = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts/drafts", sub,
            body: new { title = "registry draft", body = "draft contains ops-word", boardId = "general" }));
        Assert.Equal(HttpStatusCode.OK, draftRes.StatusCode);
        var draftId = (await DataAsync(draftRes)).GetProperty("id").GetString()!;

        var postRes = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", sub,
            body: Article("registry clean", "clean original body")));
        Assert.Equal(HttpStatusCode.OK, postRes.StatusCode);
        var postId = (await DataAsync(postRes)).GetProperty("id").GetString()!;

        var add = await client.SendAsync(Req(HttpMethod.Post, BaseUrl, "mod-words", ForumRoleClaim.Moderator,
            new { word = "Ops-Word" }));
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);

        // 管理写入使当前实例缓存立即失效，无需等待 TTL：Create、PublishDraft、PUT、Reply 都走新词表。
        var blockedPost = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", sub,
            body: Article("registry blocked", "contains OPS-WORD in body")));
        Assert.Equal(HttpStatusCode.BadRequest, blockedPost.StatusCode);
        await AssertCodeAsync(blockedPost, "BLOCKED_CONTENT");

        var publish = await client.SendAsync(Req(HttpMethod.Post, $"/api/forum/posts/drafts/{draftId}/publish", sub));
        Assert.Equal(HttpStatusCode.BadRequest, publish.StatusCode);
        await AssertCodeAsync(publish, "BLOCKED_CONTENT");

        var edit = await client.SendAsync(Req(HttpMethod.Put, $"/api/forum/posts/{postId}", sub,
            body: new { title = "registry clean", body = "edited body includes ops-word" }));
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
        await AssertCodeAsync(edit, "BLOCKED_CONTENT");

        var reply = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts/aspam-post-1/replies", sub,
            body: new { body = "reply has OPS-WORD" }));
        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        await AssertCodeAsync(reply, "BLOCKED_CONTENT");

        var posts = factory.Services.GetRequiredService<IMongoClient>()
            .GetDatabase(_fx.DatabaseName).GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        Assert.Equal("draft", (await posts.Find(x => x.Id == draftId).FirstAsync()).State);
        Assert.Equal("clean original body", (await posts.Find(x => x.Id == postId).FirstAsync()).Body);

        // agent 仍豁免动态注册表词（与静态模式既有契约一致）。
        var agent = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", "registry-agent",
            body: Article("agent registry", "agent may say ops-word"), accountType: "agent"));
        Assert.Equal(HttpStatusCode.OK, agent.StatusCode);
    }

    [Fact]
    public async Task Disabling_then_deleting_word_hot_refreshes_and_unblocks_writes()
    {
        using var factory = RegistryFactory();
        using var client = factory.CreateClient();
        const string sub = "registry-toggle";

        var add = await client.SendAsync(Req(HttpMethod.Post, BaseUrl, "mod-toggle", ForumRoleClaim.Moderator,
            new { word = "toggleword" }));
        var id = (await DataAsync(add)).GetProperty("id").GetString()!;

        var blocked1 = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", sub,
            body: Article("toggle 1", "first toggleword attempt")));
        Assert.Equal(HttpStatusCode.BadRequest, blocked1.StatusCode);
        await AssertCodeAsync(blocked1, "BLOCKED_CONTENT");

        var disable = await client.SendAsync(Req(HttpMethod.Patch, $"{BaseUrl}/{id}", "mod-toggle", ForumRoleClaim.Moderator,
            new { isEnabled = false }));
        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        var afterDisable = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", sub,
            body: Article("toggle 2", "second toggleword attempt")));
        Assert.Equal(HttpStatusCode.OK, afterDisable.StatusCode);

        var enable = await client.SendAsync(Req(HttpMethod.Patch, $"{BaseUrl}/{id}", "mod-toggle", ForumRoleClaim.Moderator,
            new { isEnabled = true }));
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        var afterEnable = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", sub,
            body: Article("toggle 3", "third toggleword attempt")));
        Assert.Equal(HttpStatusCode.BadRequest, afterEnable.StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await client.SendAsync(Req(HttpMethod.Delete, $"{BaseUrl}/{id}", "mod-toggle", ForumRoleClaim.Moderator))).StatusCode);
        var afterDelete = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", sub,
            body: Article("toggle 4", "fourth toggleword attempt")));
        Assert.Equal(HttpStatusCode.OK, afterDelete.StatusCode);
    }

    [Fact]
    public async Task External_mongo_change_is_visible_after_cache_ttl_without_invalidation()
    {
        using var factory = RegistryFactory(cacheTtlSeconds: 1);
        using var client = factory.CreateClient();
        const string sub = "registry-ttl";

        // 首次读缓存空快照（TTL=1s）。
        var warm = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", sub,
            body: Article("ttl warm", "before ttlword insertion")));
        Assert.Equal(HttpStatusCode.OK, warm.StatusCode);

        // 直接写库模拟另一个实例，不调用任何本进程失效钩子。
        var col = await CollectionAsync(factory);
        await col.InsertOneAsync(new ForumBlockedWordRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Word = "ttlword",
            CreatedBy = "other-instance",
            CreatedAtUtc = DateTime.UtcNow,
            IsEnabled = true,
        });
        await Task.Delay(1300);

        var blocked = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", sub,
            body: Article("ttl after", "contains ttlword after expiry")));
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
        await AssertCodeAsync(blocked, "BLOCKED_CONTENT");
    }

    [Fact]
    public async Task Startup_seeds_static_words_once_and_registry_filters_migrated_words()
    {
        using var factory1 = RegistryFactory(b =>
        {
            b.UseSetting("Forum:BlockedWords:Words:0", "LegacySeedWord");
            b.UseSetting("Forum:BlockedWords:Words:1", "legacyseedword");
            b.UseSetting("Forum:BlockedWords:Words:2", "  SecondWord ");
        });
        using (var client1 = factory1.CreateClient())
        {
            var col = await CollectionAsync(factory1);
            var docs = await col.Find(FilterDefinition<ForumBlockedWordRecord>.Empty).ToListAsync();
            Assert.Equal(2, docs.Count);
            Assert.All(docs, d => Assert.Equal("config-seed", d.CreatedBy));
            Assert.All(docs, d => Assert.True(d.IsEnabled));
            Assert.Contains(docs, d => d.Word == "legacyseedword");
            Assert.Contains(docs, d => d.Word == "secondword");

            var blocked = await client1.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", "seed-path",
                body: Article("legacy blocked", "contains LEGACYSEEDWORD")));
            Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
            await AssertCodeAsync(blocked, "BLOCKED_CONTENT");
        }

        using var factory2 = RegistryFactory(b =>
        {
            b.UseSetting("Forum:BlockedWords:Words:0", "LegacySeedWord");
            b.UseSetting("Forum:BlockedWords:Words:1", "legacyseedword");
            b.UseSetting("Forum:BlockedWords:Words:2", "  SecondWord ");
        });
        using var client2 = factory2.CreateClient();
        var col2 = await CollectionAsync(factory2);
        Assert.Equal(2, await col2.CountDocumentsAsync(FilterDefinition<ForumBlockedWordRecord>.Empty));

        // 已迁移后运营删除某词：重启不得从静态配置复活（marker 已落库）。
        await col2.DeleteOneAsync(x => x.Word == "secondword");
        using var factory3 = RegistryFactory(b =>
        {
            b.UseSetting("Forum:BlockedWords:Words:0", "LegacySeedWord");
            b.UseSetting("Forum:BlockedWords:Words:1", "legacyseedword");
            b.UseSetting("Forum:BlockedWords:Words:2", "  SecondWord ");
        });
        using var client3 = factory3.CreateClient();
        var col3 = await CollectionAsync(factory3);
        Assert.Equal(1, await col3.CountDocumentsAsync(FilterDefinition<ForumBlockedWordRecord>.Empty));
        Assert.True(await col3.Find(x => x.Word == "legacyseedword").AnyAsync());
    }

    [Fact]
    public async Task Seed_heals_partial_migration_and_preserves_existing_operator_state()
    {
        // 模拟上次只写了一部分且 marker 未落库；已有记录被运营停用。
        var beforeCol = await CollectionAsync(_fx.Factory);
        await beforeCol.InsertOneAsync(new ForumBlockedWordRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Word = "existingdisabled",
            CreatedBy = "operator-manual",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
            IsEnabled = false,
        });

        using var factory = RegistryFactory(b =>
        {
            b.UseSetting("Forum:BlockedWords:Words:0", "ExistingDisabled");
            b.UseSetting("Forum:BlockedWords:Words:1", "MissingSeedWord");
        });
        using var client = factory.CreateClient();
        var col = await CollectionAsync(factory);
        var docs = await col.Find(FilterDefinition<ForumBlockedWordRecord>.Empty).ToListAsync();
        Assert.Equal(2, docs.Count);
        var existing = Assert.Single(docs, x => x.Word == "existingdisabled");
        Assert.False(existing.IsEnabled);
        Assert.Equal("operator-manual", existing.CreatedBy);
        var healed = Assert.Single(docs, x => x.Word == "missingseedword");
        Assert.True(healed.IsEnabled);
        Assert.Equal("config-seed", healed.CreatedBy);

        var migrations = factory.Services.GetRequiredService<IMongoClient>()
            .GetDatabase(_fx.DatabaseName).GetCollection<MongoDB.Bson.BsonDocument>(ForumMongoSetup.MigrationsCollectionName);
        Assert.True(await migrations.Find(x => x["_id"] == "blocked_words_static_seed_v1").AnyAsync());
    }

    [Fact]
    public async Task Disabled_master_switch_ignores_enabled_registry_words()
    {
        using var factory = RegistryFactory(enabled: false);
        using var client = factory.CreateClient();
        var col = await CollectionAsync(factory);
        await col.InsertOneAsync(new ForumBlockedWordRecord
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Word = "masteroffword",
            CreatedBy = "seed",
            CreatedAtUtc = DateTime.UtcNow,
            IsEnabled = true,
        });
        var res = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", "master-off-user",
            body: Article("master off", "contains masteroffword freely")));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Static_mode_does_not_seed_or_write_registry_on_startup()
    {
        using var factory = _fx.CreateFactory(b =>
        {
            b.UseSetting("Forum:BlockedWords:Enabled", "true");
            b.UseSetting("Forum:BlockedWords:UseRegistry", "false");
            b.UseSetting("Forum:BlockedWords:Handling", "reject");
            b.UseSetting("Forum:BlockedWords:Words:0", "StaticOnlyWord");
        });
        using var client = factory.CreateClient();
        var col = await CollectionAsync(factory);
        Assert.Equal(0, await col.CountDocumentsAsync(FilterDefinition<ForumBlockedWordRecord>.Empty));
        var blocked = await client.SendAsync(Req(HttpMethod.Post, "/api/forum/posts", "static-only-user",
            body: Article("static only", "contains staticonlyword in body")));
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
        await AssertCodeAsync(blocked, "BLOCKED_CONTENT");
    }
}
