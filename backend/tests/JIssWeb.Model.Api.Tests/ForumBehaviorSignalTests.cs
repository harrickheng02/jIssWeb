using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

/// <summary>Issue #28 change-D：新账号严格配额 + 重复正文指纹，均默认关闭。</summary>
[Collection("ForumAntiSpam")]
public sealed class ForumBehaviorSignalTests
{
    private readonly ForumAntiSpamIntegrationFixture _fx;

    public ForumBehaviorSignalTests(ForumAntiSpamIntegrationFixture fx) => _fx = fx;

    private static HttpRequestMessage AuthPost(
        string url, string sub, object? body = null, string? accountType = null, string? ip = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url);
        if (body is not null)
            req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        req.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTestTokens.CreateAccessToken(sub, accountType: accountType));
        if (ip is not null)
            req.Headers.TryAddWithoutValidation("X-Forwarded-For", ip);
        return req;
    }

    private static void BaseLimits(IWebHostBuilder b)
    {
        b.UseSetting("Forum:PostRateLimit:MaxPosts", "10");
        b.UseSetting("Forum:PostRateLimit:MaxReplies", "30");
        b.UseSetting("Forum:PostRateLimit:WindowSeconds", "60");
    }

    private static void NewAccountSignal(IWebHostBuilder b, int maxPosts = 1, int maxReplies = 1, int ageHours = 24)
    {
        BaseLimits(b);
        b.UseSetting("Forum:BehaviorSignals:NewAccountQuotaEnabled", "true");
        b.UseSetting("Forum:BehaviorSignals:NewAccountAgeHours", ageHours.ToString());
        b.UseSetting("Forum:BehaviorSignals:NewAccountMaxPosts", maxPosts.ToString());
        b.UseSetting("Forum:BehaviorSignals:NewAccountMaxReplies", maxReplies.ToString());
        b.UseSetting("Forum:BehaviorSignals:DuplicateContentEnabled", "false");
    }

    private static void DuplicateSignal(IWebHostBuilder b, int windowSeconds = 60)
    {
        BaseLimits(b);
        b.UseSetting("Forum:BehaviorSignals:NewAccountQuotaEnabled", "false");
        b.UseSetting("Forum:BehaviorSignals:DuplicateContentEnabled", "true");
        b.UseSetting("Forum:BehaviorSignals:DuplicateWindowSeconds", windowSeconds.ToString());
        b.UseSetting("Forum:BehaviorSignals:NewAccountMaxPosts", "10");
        b.UseSetting("Forum:BehaviorSignals:NewAccountMaxReplies", "30");
    }

    private static object PostBody(string title, string body) => new { title, body, boardId = "general" };

    private static void UseGatewayRemoteAddress(IWebHostBuilder b, string remoteIp = "172.18.0.6")
    {
        b.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new RemoteIpStartupFilter(IPAddress.Parse(remoteIp))));
    }

    private static void TrustGateway(IWebHostBuilder b)
    {
        b.UseSetting("Forum:ClientIp:TrustForwardedHeaders", "true");
        UseGatewayRemoteAddress(b);
    }

    private sealed class RemoteIpStartupFilter : IStartupFilter
    {
        private readonly IPAddress _remoteIp;

        public RemoteIpStartupFilter(IPAddress remoteIp) => _remoteIp = remoteIp;

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = _remoteIp;
                await nextMiddleware();
            });
            next(app);
        };
    }

    private static async Task AssertCodeAsync(HttpResponseMessage res, string code)
    {
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal(code, doc.RootElement.GetProperty("code").GetString());
    }

    private static async Task<string> GetIdAsync(HttpResponseMessage res)
    {
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("data").GetProperty("id").GetString()!;
    }

    private static async Task<IMongoCollection<ForumPostRecord>> PostsAsync(WebApplicationFactory<Program> factory)
    {
        await Task.CompletedTask;
        var mongo = factory.Services.GetRequiredService<IMongoClient>();
        var dbName = factory.Services.GetRequiredService<IOptions<JIssWeb.Common.Options.MongoSettings>>().Value.DatabaseName;
        return mongo.GetDatabase(dbName).GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
    }

    // ── New-account quota ───────────────────────────────────────────────

    [Fact]
    public async Task New_human_post_quota_is_tighter_than_normal_post_quota()
    {
        using var factory = _fx.CreateFactory(b => NewAccountSignal(b));
        using var client = factory.CreateClient();
        const string sub = "bs-new-post-human";
        _fx.Sanctions.SetAccountCreatedAt(sub, DateTime.UtcNow.AddHours(-1));

        var first = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("new post 1", "new body 1")));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("new post 2", "new body 2")));
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        await AssertCodeAsync(second, "RATE_LIMITED");
    }

    [Fact]
    public async Task New_human_reply_quota_is_tighter_than_normal_reply_quota()
    {
        using var factory = _fx.CreateFactory(b => NewAccountSignal(b));
        using var client = factory.CreateClient();
        const string sub = "bs-new-reply-human";
        _fx.Sanctions.SetAccountCreatedAt(sub, DateTime.UtcNow.AddHours(-1));

        var first = await client.SendAsync(AuthPost($"/api/forum/posts/aspam-post-1/replies", sub, new { body = "new reply one" }));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await client.SendAsync(AuthPost($"/api/forum/posts/aspam-post-1/replies", sub, new { body = "new reply two" }));
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        await AssertCodeAsync(second, "RATE_LIMITED");
    }

    [Fact]
    public async Task Old_human_and_agent_keep_normal_post_quota()
    {
        using var factory = _fx.CreateFactory(b => NewAccountSignal(b));
        using var client = factory.CreateClient();
        const string oldSub = "bs-old-human";
        const string agentSub = "bs-new-agent";
        _fx.Sanctions.SetAccountCreatedAt(oldSub, DateTime.UtcNow.AddHours(-48));
        _fx.Sanctions.SetAccountCreatedAt(agentSub, DateTime.UtcNow.AddMinutes(-5));

        for (var i = 0; i < 2; i++)
        {
            var human = await client.SendAsync(AuthPost("/api/forum/posts", oldSub, PostBody($"old human {i}", $"old human body {i}")));
            Assert.Equal(HttpStatusCode.OK, human.StatusCode);
            var agent = await client.SendAsync(AuthPost("/api/forum/posts", agentSub, PostBody($"agent {i}", $"agent body {i}"), accountType: "agent"));
            Assert.Equal(HttpStatusCode.OK, agent.StatusCode);
        }
    }

    [Fact]
    public async Task Duplicate_switch_alone_does_not_tighten_new_account_quota()
    {
        using var factory = _fx.CreateFactory(b => DuplicateSignal(b));
        using var client = factory.CreateClient();
        const string sub = "bs-dup-only-new-human";
        _fx.Sanctions.SetAccountCreatedAt(sub, DateTime.UtcNow.AddHours(-1));

        var first = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("only dup 1", "distinct body one")));
        var second = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("only dup 2", "distinct body two")));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task New_account_quota_switch_alone_does_not_reject_duplicate_body()
    {
        using var factory = _fx.CreateFactory(b => NewAccountSignal(b, maxPosts: 5));
        using var client = factory.CreateClient();
        const string sub = "bs-new-quota-only-human";
        _fx.Sanctions.SetAccountCreatedAt(sub, DateTime.UtcNow.AddHours(-1));

        var first = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("quota only 1", "same body twice allowed")));
        var second = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("quota only 2", "same body twice allowed")));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task Missing_account_creation_time_fails_open_for_extra_quota()
    {
        using var factory = _fx.CreateFactory(b => NewAccountSignal(b));
        using var client = factory.CreateClient();
        const string sub = "bs-missing-created-at";
        // 未调用 SetAccountCreatedAt：内部状态返回 null，不得被当成新账号或阻断。

        var first = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("no created 1", "no created body 1")));
        var second = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("no created 2", "no created body 2")));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task New_account_quota_only_tightens_sub_not_shared_ip_limit()
    {
        using var factory = _fx.CreateFactory(b =>
        {
            NewAccountSignal(b);
            b.UseSetting("Forum:PostRateLimit:MaxPosts", "3");
            TrustGateway(b);
        });
        using var client = factory.CreateClient();
        const string oldSub = "bs-ip-old-human";
        const string newSub = "bs-ip-new-human";
        const string ip = "198.51.100.28";
        _fx.Sanctions.SetAccountCreatedAt(newSub, DateTime.UtcNow.AddHours(-1));

        for (var i = 0; i < 2; i++)
        {
            var oldPost = await client.SendAsync(AuthPost("/api/forum/posts", oldSub, PostBody($"ip old {i}", $"ip old body {i}"), ip: ip));
            Assert.Equal(HttpStatusCode.OK, oldPost.StatusCode);
        }

        var newFirst = await client.SendAsync(AuthPost("/api/forum/posts", newSub, PostBody("ip new first", "ip new body first"), ip: ip));
        Assert.Equal(HttpStatusCode.OK, newFirst.StatusCode);
        var newSecond = await client.SendAsync(AuthPost("/api/forum/posts", newSub, PostBody("ip new second", "ip new body second"), ip: ip));
        Assert.Equal(HttpStatusCode.TooManyRequests, newSecond.StatusCode);
        await AssertCodeAsync(newSecond, "RATE_LIMITED");
    }

    // ── Duplicate content signals ────────────────────────────────────────

    [Fact]
    public async Task Duplicate_body_for_same_sub_is_rejected_after_whitespace_normalization()
    {
        using var factory = _fx.CreateFactory(b => DuplicateSignal(b));
        using var client = factory.CreateClient();
        const string sub = "bs-dup-same-sub";

        var first = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("dup title 1", "Hello   world")));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var duplicate = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("different title", "  Hello   world  ")));
        Assert.Equal(HttpStatusCode.TooManyRequests, duplicate.StatusCode);
        await AssertCodeAsync(duplicate, "DUPLICATE_CONTENT_REJECTED");

        var posts = await PostsAsync(factory);
        Assert.Equal(1, await posts.CountDocumentsAsync(x => x.AuthorSubId == sub));

        // 规范化只做 trim + 折叠空白，不改变大小写；大小写不同视为不同指纹。
        var lower = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("lowercase", "hello world")));
        Assert.Equal(HttpStatusCode.OK, lower.StatusCode);
    }

    [Fact]
    public async Task Duplicate_body_across_accounts_on_same_ip_is_rejected_but_other_ip_is_allowed()
    {
        using var factory = _fx.CreateFactory(b => { DuplicateSignal(b); TrustGateway(b); });
        using var client = factory.CreateClient();
        const string ip = "203.0.113.30";
        const string otherIp = "203.0.113.31";

        var first = await client.SendAsync(AuthPost("/api/forum/posts", "bs-dup-ip-a", PostBody("ip a", "same   body"), ip: ip));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var sameIpOtherAccount = await client.SendAsync(AuthPost("/api/forum/posts", "bs-dup-ip-b", PostBody("ip b", " same body "), ip: ip));
        Assert.Equal(HttpStatusCode.TooManyRequests, sameIpOtherAccount.StatusCode);
        await AssertCodeAsync(sameIpOtherAccount, "DUPLICATE_CONTENT_REJECTED");

        var otherIpAccount = await client.SendAsync(AuthPost("/api/forum/posts", "bs-dup-ip-c", PostBody("ip c", "same body"), ip: otherIp));
        Assert.Equal(HttpStatusCode.OK, otherIpAccount.StatusCode);
    }

    [Fact]
    public async Task Untrusted_forwarded_for_is_ignored_for_cross_account_duplicate_signal()
    {
        using var factory = _fx.CreateFactory(b =>
        {
            DuplicateSignal(b);
            b.UseSetting("Forum:ClientIp:TrustForwardedHeaders", "false");
            UseGatewayRemoteAddress(b);
        });
        using var client = factory.CreateClient();

        // 两个不同的伪造来源头在默认配置下都不得改变实际连接对端地址（TestServer 下相同）。
        var first = await client.SendAsync(AuthPost("/api/forum/posts", "bs-spoof-untrusted-a",
            PostBody("untrusted a", "spoof-resistant body"), ip: "203.0.113.71"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var second = await client.SendAsync(AuthPost("/api/forum/posts", "bs-spoof-untrusted-b",
            PostBody("untrusted b", "spoof-resistant body"), ip: "203.0.113.72"));
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        await AssertCodeAsync(second, "DUPLICATE_CONTENT_REJECTED");
    }

    [Fact]
    public async Task Trusted_gateway_uses_rightmost_forwarded_address_and_ignores_client_supplied_left_entries()
    {
        using var factory = _fx.CreateFactory(b => { DuplicateSignal(b); TrustGateway(b); });
        using var client = factory.CreateClient();

        var first = await client.SendAsync(AuthPost("/api/forum/posts", "bs-trusted-left-a",
            PostBody("trusted left a", "rightmost identity body"), ip: "198.51.100.11, 203.0.113.44"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var second = await client.SendAsync(AuthPost("/api/forum/posts", "bs-trusted-left-b",
            PostBody("trusted left b", "rightmost identity body"), ip: "198.51.100.12, 203.0.113.44"));
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        await AssertCodeAsync(second, "DUPLICATE_CONTENT_REJECTED");
    }

    [Fact]
    public async Task Duplicate_window_expires_and_content_is_accepted_again()
    {
        using var factory = _fx.CreateFactory(b => DuplicateSignal(b, windowSeconds: 1));
        using var client = factory.CreateClient();
        const string sub = "bs-dup-window";

        var first = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("window 1", "windowed body")));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var blocked = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("window 2", " windowed   body ")));
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);

        await Task.Delay(1300);
        var afterWindow = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("window 3", "windowed body")));
        Assert.Equal(HttpStatusCode.OK, afterWindow.StatusCode);
    }

    [Fact]
    public async Task Duplicate_rejection_does_not_consume_normal_post_quota()
    {
        using var factory = _fx.CreateFactory(b =>
        {
            DuplicateSignal(b);
            b.UseSetting("Forum:PostRateLimit:MaxPosts", "2");
        });
        using var client = factory.CreateClient();
        const string sub = "bs-dup-quota-preserved";

        var first = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("quota first", "quota unique body")));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var rejected = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("quota dup", "  quota   unique   body  ")));
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        await AssertCodeAsync(rejected, "DUPLICATE_CONTENT_REJECTED");

        // 普通 MaxPosts=2：被拒绝的重复请求不得占额度，因此仍可再发一篇不同的帖子，随后第三篇正常被 RATE_LIMITED。
        var secondOk = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("quota second", "quota other body")));
        Assert.Equal(HttpStatusCode.OK, secondOk.StatusCode);
        var rateLimited = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("quota third", "quota third body")));
        Assert.Equal(HttpStatusCode.TooManyRequests, rateLimited.StatusCode);
        await AssertCodeAsync(rateLimited, "RATE_LIMITED");
    }

    [Fact]
    public async Task Successful_draft_publish_records_fingerprint_for_later_duplicate_rejection()
    {
        using var factory = _fx.CreateFactory(b => DuplicateSignal(b));
        using var client = factory.CreateClient();
        const string sub = "bs-draft-publish-records";

        var draft = await client.SendAsync(AuthPost("/api/forum/posts/drafts", sub, PostBody("draft success", "draft published body")));
        Assert.Equal(HttpStatusCode.OK, draft.StatusCode);
        var draftId = await GetIdAsync(draft);
        var publish = await client.SendAsync(AuthPost($"/api/forum/posts/drafts/{draftId}/publish", sub));
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);

        var laterPost = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("after draft", "  draft   published   body  ")));
        Assert.Equal(HttpStatusCode.TooManyRequests, laterPost.StatusCode);
        await AssertCodeAsync(laterPost, "DUPLICATE_CONTENT_REJECTED");
    }

    [Fact]
    public async Task Agents_are_exempt_and_do_not_write_duplicate_fingerprints()
    {
        using var factory = _fx.CreateFactory(b => DuplicateSignal(b));
        using var client = factory.CreateClient();
        const string agentSub = "bs-dup-agent";
        const string humanSub = "bs-after-agent-human";

        var agentFirst = await client.SendAsync(AuthPost("/api/forum/posts", agentSub, PostBody("agent same", "agent repeated body"), accountType: "agent"));
        var agentSecond = await client.SendAsync(AuthPost("/api/forum/posts", agentSub, PostBody("agent same again", "agent repeated body"), accountType: "agent"));
        Assert.Equal(HttpStatusCode.OK, agentFirst.StatusCode);
        Assert.Equal(HttpStatusCode.OK, agentSecond.StatusCode);

        var humanFirst = await client.SendAsync(AuthPost("/api/forum/posts", humanSub, PostBody("human first", "agent repeated body")));
        Assert.Equal(HttpStatusCode.OK, humanFirst.StatusCode);
        var humanSecond = await client.SendAsync(AuthPost("/api/forum/posts", humanSub, PostBody("human second", "agent   repeated   body")));
        Assert.Equal(HttpStatusCode.TooManyRequests, humanSecond.StatusCode);
        await AssertCodeAsync(humanSecond, "DUPLICATE_CONTENT_REJECTED");
    }

    [Fact]
    public async Task Publish_draft_and_replies_use_the_same_duplicate_guard()
    {
        using var factory = _fx.CreateFactory(b => DuplicateSignal(b));
        using var client = factory.CreateClient();
        const string sub = "bs-dup-draft-reply";

        var post = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("original post", "repeat me")));
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);

        var draft = await client.SendAsync(AuthPost("/api/forum/posts/drafts", sub, PostBody("draft title", " repeat   me ")));
        Assert.Equal(HttpStatusCode.OK, draft.StatusCode);
        var draftId = await GetIdAsync(draft);

        var publish = await client.SendAsync(AuthPost($"/api/forum/posts/drafts/{draftId}/publish", sub));
        Assert.Equal(HttpStatusCode.TooManyRequests, publish.StatusCode);
        await AssertCodeAsync(publish, "DUPLICATE_CONTENT_REJECTED");
        var posts = await PostsAsync(factory);
        var persistedDraft = await posts.Find(x => x.Id == draftId).FirstOrDefaultAsync();
        Assert.Equal("draft", persistedDraft!.State);

        var replyFirst = await client.SendAsync(AuthPost("/api/forum/posts/aspam-post-1/replies", sub, new { body = "reply unique body" }));
        Assert.Equal(HttpStatusCode.OK, replyFirst.StatusCode);
        var replyDuplicate = await client.SendAsync(AuthPost("/api/forum/posts/aspam-post-1/replies", sub, new { body = "  reply   unique   body  " }));
        Assert.Equal(HttpStatusCode.TooManyRequests, replyDuplicate.StatusCode);
        await AssertCodeAsync(replyDuplicate, "DUPLICATE_CONTENT_REJECTED");
    }

    [Fact]
    public async Task Default_configuration_keeps_both_signals_disabled()
    {
        using var factory = _fx.CreateFactory();
        using var client = factory.CreateClient();
        const string sub = "bs-defaults-off";
        _fx.Sanctions.SetAccountCreatedAt(sub, DateTime.UtcNow.AddMinutes(-1));

        var first = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("default 1", "default same body")));
        var second = await client.SendAsync(AuthPost("/api/forum/posts", sub, PostBody("default 2", "default   same body")));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }
}
