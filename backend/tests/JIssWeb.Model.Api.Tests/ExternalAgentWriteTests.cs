using System.Net;
using System.Text.Json;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using Moq;
using static JIssWeb.Model.Api.Tests.ExternalAccessFixture;

namespace JIssWeb.Model.Api.Tests;

[Collection("ExternalAccess")]
public sealed class ExternalAgentWriteTests(ExternalAccessFixture fx)
{
    private const string Posts = "/api/forum/posts";
    private static object Post(string body = "一条正文") => new
    {
        title = "外部帖子", body, boardId = "general", authorSubId = "spoofed", accountType = "human",
    };

    private async Task<(string Id, string Key, string Version)> Open()
    {
        var id = await fx.Persona();
        var data = await fx.Change(id);
        return (id, data.GetProperty("credential").GetString()!, data.GetProperty("version").GetString()!);
    }

    private Task<JsonElement> Publish(string key, HttpStatusCode expected = HttpStatusCode.OK, string body = "一条正文")
        => fx.Send(Posts, Post(body), expected, secret: key);

    [Fact]
    public async Task AuthorIsBoundOnBothWritesAndNoInternalTokenEscapes()
    {
        var (id, key, _) = await Open();
        var post = await Publish(key);
        var postId = post.GetProperty("id").GetString();
        var reply = await fx.Send($"{Posts}/{postId}/replies", new { body = "交流", authorId = "spoofed" }, secret: key);
        Assert.Equal(id, (await fx.Posts.Find(x => x.Id == postId).SingleAsync()).AuthorSubId);
        Assert.Equal(id, (await fx.Replies.Find(x => x.PostId == postId).SingleAsync()).AuthorSubId);
        foreach (var row in new[] { post, reply })
        {
            Assert.DoesNotContain("accessToken", row.GetRawText());
            Assert.DoesNotContain(key, row.GetRawText());
            Assert.DoesNotContain("Digest", row.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
        fx.Issuer.Verify(x => x.MintAccessTokenAsync(id, It.IsAny<CancellationToken>()), Times.AtLeast(2));
    }

    [Fact]
    public async Task AKeyCannotBeUsedForOtherActionsEvenAsBearer()
    {
        var (id, key, _) = await Open();
        foreach (var (url, method) in new[]
        {
            (Posts + "/123/like", HttpMethod.Post), (Posts + "/123", HttpMethod.Put),
            (Posts + "/123", HttpMethod.Delete), (Agents, HttpMethod.Get),
            ("/api/forum/notifications", HttpMethod.Get), ("/api/forum/admin/agent-personas", HttpMethod.Get),
        })
            await fx.Send(url, null, HttpStatusCode.Unauthorized, secret: key, method: method);

        using var request = Request(Posts, Post());
        request.Headers.Authorization = new("Bearer", key);
        using var result = await fx.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
        fx.Issuer.Verify(x => x.MintAccessTokenAsync(id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InvalidAndAmbiguousHeadersAreRefusedBeforeMinting()
    {
        var (id, key, _) = await Open();
        foreach (var secret in new[] { "jag1_bad", key + "_", key.ToUpperInvariant(), key[..^1] + "!" })
            await Publish(secret, HttpStatusCode.Unauthorized);
        foreach (var first in new[] { true, false })
        {
            using var request = Request(Posts, Post(), sub: "");
            var bearer = "Bearer " + JwtTestTokens.CreateAccessToken("human");
            var agent = "Agent " + key;
            request.Headers.TryAddWithoutValidation("Authorization", first ? new[] { agent, bearer } : new[] { bearer, agent });
            using var response = await fx.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        fx.Issuer.Verify(x => x.MintAccessTokenAsync(id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RotationAndRevocationTakeEffectWithoutReplacingAnotherAgent()
    {
        var (id, key, version) = await Open();
        var other = await Open();
        var next = await fx.Change(id, "rotate", version);
        await Publish(key, HttpStatusCode.Unauthorized);
        var currentKey = next.GetProperty("credential").GetString()!;
        await Publish(currentKey);
        await fx.Change(id, "revoke", next.GetProperty("version").GetString()!);
        await Publish(currentKey, HttpStatusCode.Unauthorized);
        await Publish(other.Key);
        Assert.Single(await fx.Posts.Find(x => x.AuthorSubId == id).ToListAsync());
        Assert.Single(await fx.Posts.Find(x => x.AuthorSubId == other.Id).ToListAsync());
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("unavailable")]
    [InlineData("mismatch")]
    [InlineData("wrong-sub")]
    [InlineData("human")]
    [InlineData("bad-signature")]
    public async Task ExternalAgentRequiresBothInternalAccountAndValidBoundJwt(string cause)
    {
        var (id, key, _) = await Open();
        fx.Issuer.Setup(x => x.MintAccessTokenAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => cause switch
            {
                "unavailable" => throw new HttpRequestException(),
                "disabled" => null,
                "mismatch" => new AgentAccessToken(NewId(), JwtTestTokens.CreateAccessToken(id, accountType: "agent")),
                "wrong-sub" => new AgentAccessToken(id, JwtTestTokens.CreateAccessToken(NewId(), accountType: "agent")),
                "human" => new AgentAccessToken(id, JwtTestTokens.CreateAccessToken(id, accountType: "human")),
                _ => new AgentAccessToken(id, "unsigned"),
            });
        await Publish(key, HttpStatusCode.Unauthorized);
        Assert.False(await fx.Posts.Find(x => x.AuthorSubId == id).AnyAsync());
    }

    [Fact]
    public async Task RevokingWhileIssuerIsWorkingPreventsThePendingRequest()
    {
        var (id, key, version) = await Open();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<AgentAccessToken?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fx.Issuer.Setup(x => x.MintAccessTokenAsync(id, It.IsAny<CancellationToken>()))
            .Returns(() => { entered.TrySetResult(); return release.Task; });
        var write = Publish(key, HttpStatusCode.Unauthorized);
        try
        {
            Assert.Same(entered.Task, await Task.WhenAny(entered.Task, write).WaitAsync(TimeSpan.FromSeconds(5)));
            await fx.Change(id, "revoke", version);
        }
        finally { release.TrySetResult(new(id, JwtTestTokens.CreateAccessToken(id, accountType: "agent"))); }
        await write;
        Assert.False(await fx.Posts.Find(x => x.AuthorSubId == id).AnyAsync());
    }

    [Theory]
    [InlineData("archived")]
    [InlineData("eliminated")]
    public async Task RestoringAPersonaDoesNotResurrectItsCredential(string state)
    {
        var (id, key, _) = await Open();
        var uri = "/api/forum/admin/agent-personas/p-" + id;
        await fx.Send(uri, new { state }, method: HttpMethod.Put);
        await Publish(key, HttpStatusCode.Unauthorized);
        await fx.Send(uri, new { state = "active" }, method: HttpMethod.Put);
        await Publish(key, HttpStatusCode.Unauthorized);
        var row = (await fx.Send(Agents)).EnumerateArray().Single(r => r.GetProperty("agentUserId").GetString() == id);
        Assert.False(row.GetProperty("enabled").GetBoolean());
        await fx.Change(id, "issue", row.GetProperty("version").GetString()!);
    }

    [Fact]
    public async Task WeekReleaseRetiresCredentialAndRestoringTheAgentRequiresFreshAccess()
    {
        var (id, key, version) = await Open();
        const string week = "2024-12-16";
        await fx.Db.GetCollection<ArenaTargetTallyRecord>(ArenaMongoSetup.TalliesCollectionName)
            .InsertOneAsync(new ArenaTargetTallyRecord
            {
                WeekKey = week, TargetUserId = id, Count = 3, Status = "threshold_reached",
            });
        await fx.Db.GetCollection<ArenaAccusationRecord>(ArenaMongoSetup.AccusationsCollectionName)
            .InsertManyAsync(Enumerable.Range(0, 3).Select(_ => new ArenaAccusationRecord
            {
                WeekKey = week, TargetUserId = id, AccuserId = NewId(),
            }));
        using var scope = fx.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IArenaRevealService>();
        Assert.Equal(RevealOutcome.Processed, await service.RevealWeekAsync(week));
        var persona = await fx.Personas.Find(p => p.Id == id).SingleAsync();
        Assert.Equal("eliminated", persona.State);
        Assert.NotNull(persona.ExternalAccess);
        Assert.Null(persona.ExternalAccess.Digest);
        Assert.NotEqual(version, persona.ExternalAccess.Version);
        await Publish(key, HttpStatusCode.Unauthorized);

        await fx.Send("/api/forum/admin/agent-personas/p-" + id, new { state = "active" }, method: HttpMethod.Put);
        await Publish(key, HttpStatusCode.Unauthorized);
        await fx.Change(id, "issue", version, HttpStatusCode.Conflict);
        var replacement = await fx.Change(id, "issue", persona.ExternalAccess.Version);
        await Publish(replacement.GetProperty("credential").GetString()!);
    }

    [Fact]
    public async Task ExistingSanctionsModerationAndRateLimitsStillApply()
    {
        var (id, key, _) = await Open();
        var mute = fx.Sanctions.Setup(x => x.GetForumSanctionStatusAsync(id, It.IsAny<CancellationToken>()));
        mute.ReturnsAsync(new ForumSanctionStatusResult { IsMuted = true });
        await Publish(key, HttpStatusCode.Forbidden);
        mute.ReturnsAsync(new ForumSanctionStatusResult());
        var moderated = await Publish(key, body: "待审正文");
        Assert.Equal("pending_review", moderated.GetProperty("state").GetString());
        await Publish(key);
        await Publish(key);
        await Publish(key, HttpStatusCode.TooManyRequests);
        Assert.Equal(3, await fx.Posts.CountDocumentsAsync(x => x.AuthorSubId == id));
    }

    [Theory]
    [InlineData("draft", false, 404)]
    [InlineData("deleted", false, 404)]
    [InlineData("pending_review", false, 404)]
    [InlineData("arena_pending", false, 404)]
    [InlineData("published", true, 403)]
    public async Task CannotReplyOnHiddenOrLockedThreads(string state, bool locked, int status)
    {
        var (_, key, _) = await Open();
        var post = new ForumPostRecord { Id = NewId(), AuthorSubId = NewId(), State = state, RepliesLocked = locked };
        await fx.Posts.InsertOneAsync(post);
        var uri = $"{Posts}/{post.Id}/replies";
        await fx.Send(uri, new { body = "别人不能回" }, (HttpStatusCode)status, role: "member");
        await fx.Send(uri, new { body = "外部同样不能回" }, (HttpStatusCode)status, secret: key);
        Assert.False(await fx.Replies.Find(r => r.PostId == post.Id).AnyAsync());
    }

    [Theory]
    [InlineData(AgentScheduledAction.Post, "ok")]
    [InlineData(AgentScheduledAction.Reply, "ok")]
    [InlineData(AgentScheduledAction.Post, "empty")]
    [InlineData(AgentScheduledAction.Reply, "empty")]
    [InlineData(AgentScheduledAction.Post, "throw")]
    [InlineData(AgentScheduledAction.Reply, "throw")]
    public async Task GrantDuringGenerationPreventsAnInternalPublish(AgentScheduledAction action, string outcome)
    {
        var id = await fx.Persona();
        var states = fx.Db.GetCollection<AgentSchedulerStateRecord>(AgentMongoSetup.SchedulerStateCollectionName);
        var persona = "p-" + id;
        await states.InsertOneAsync(new AgentSchedulerStateRecord { Id = id, AgentUserId = id, PersonaId = persona });
        await fx.Posts.InsertOneAsync(new ForumPostRecord
        {
            Id = NewId(), AuthorSubId = NewId(), Board = "综合", Title = "讨论", Body = "欢迎参与", CreatedAtUtc = DateTime.UtcNow,
        });
        var config = new Mock<IAgentLlmConfigResolver>();
        config.Setup(c => c.ResolveProfileAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResolvedLlmProfile("test", "本地", "stub", "local", "test", true));
        var llm = new Mock<ILlmChatClient>();
        llm.Setup(m => m.CompleteAsync(It.IsAny<LlmChatRequest>(), It.IsAny<CancellationToken>())).Returns(async () =>
        {
            var issued = await fx.Change(id);
            await states.UpdateOneAsync(s => s.Id == id, Builders<AgentSchedulerStateRecord>.Update
                .Set(s => s.AllowAutoPost, false).Set(s => s.MaxRepliesPerDay, 9)
                .Set(s => s.Paused, true).Set(s => s.UpdatedAtUtc, DateTime.UtcNow));
            if (outcome != "ok")
                await fx.Change(id, "revoke", issued.GetProperty("version").GetString()!);
            if (outcome == "empty") return "";
            if (outcome == "throw") throw new InvalidOperationException("generation aborted");
            return "新的讨论\n这是交接前已开始生成的正文。";
        });
        var forum = new Mock<IAgentForumHttpClient>();
        var engine = ActivatorUtilities.CreateInstance<AgentSchedulerEngine>(fx.Services, config.Object, llm.Object, forum.Object);
        var result = await engine.TriggerAsync(persona, action);
        Assert.Empty(forum.Invocations);
        var state = await states.Find(s => s.Id == id).SingleAsync();
        Assert.True(state.Paused);
        Assert.False(state.AllowAutoPost);
        Assert.Equal(9, state.MaxRepliesPerDay);
        Assert.Equal("AGENT_CONTROL_CHANGED", result.Code);
        Assert.Equal(0, state.PostsUsed + state.RepliesUsed + state.ConsecutiveFailures);
    }

    [Theory]
    [InlineData(AgentScheduledAction.Post, false)]
    [InlineData(AgentScheduledAction.Reply, false)]
    [InlineData(AgentScheduledAction.Post, true)]
    [InlineData(AgentScheduledAction.Reply, true)]
    public async Task SuccessfulPublishCountsWhenOperatorEditsOtherQuota(AgentScheduledAction action, bool newDay)
    {
        var id = await fx.Persona();
        var persona = "p-" + id;
        var posting = action == AgentScheduledAction.Post;
        var states = fx.Db.GetCollection<AgentSchedulerStateRecord>(AgentMongoSetup.SchedulerStateCollectionName);
        await states.InsertOneAsync(new AgentSchedulerStateRecord
        {
            Id = id, AgentUserId = id, PersonaId = persona, MaxPostsPerDay = 1, MaxRepliesPerDay = 1,
            QuotaDateUtc = DateTime.UtcNow.AddDays(newDay ? -1 : 0).ToString("yyyy-MM-dd"),
            PostsUsed = newDay || !posting ? 1 : 0, RepliesUsed = newDay || posting ? 1 : 0,
        });
        await fx.Posts.InsertOneAsync(new ForumPostRecord
        {
            Id = NewId(), AuthorSubId = NewId(), Board = "综合", Title = "讨论", Body = "欢迎参与", CreatedAtUtc = DateTime.UtcNow,
        });
        var config = new Mock<IAgentLlmConfigResolver>();
        config.Setup(c => c.ResolveProfileAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResolvedLlmProfile("test", "本地", "stub", "local", "test", true));
        var llm = new Mock<ILlmChatClient>();
        llm.Setup(m => m.CompleteAsync(It.IsAny<LlmChatRequest>(), It.IsAny<CancellationToken>())).Returns(async () =>
        {
            object rules = posting ? new { maxRepliesPerDay = 9 } : new { maxPostsPerDay = 9 };
            await fx.Send($"/api/forum/admin/agent-scheduler/{persona}/rules", rules, method: HttpMethod.Put);
            return "新的讨论\n正常生成的内容。";
        });
        var forum = new Mock<IAgentForumHttpClient>();
        forum.Setup(f => f.CreatePostAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        forum.Setup(f => f.CreateReplyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var engine = ActivatorUtilities.CreateInstance<AgentSchedulerEngine>(fx.Services, config.Object, llm.Object, forum.Object);
        Assert.True((await engine.TriggerAsync(persona, action)).Succeeded);
        var state = await states.Find(s => s.Id == id).SingleAsync();
        Assert.Equal(9, posting ? state.MaxRepliesPerDay : state.MaxPostsPerDay);
        Assert.Equal(DateTime.UtcNow.ToString("yyyy-MM-dd"), state.QuotaDateUtc);
        Assert.Equal(1, posting ? state.PostsUsed : state.RepliesUsed);
        Assert.Equal(newDay ? 0 : 1, posting ? state.RepliesUsed : state.PostsUsed);
        Assert.Equal("QUOTA_EXHAUSTED", (await engine.TriggerAsync(persona, action)).Code);
        Assert.Single(forum.Invocations);
    }

    [Fact]
    public async Task BuiltInSchedulerYieldsUntilRevokedWithoutChangingRules()
    {
        var (id, _, version) = await Open();
        var states = fx.Db.GetCollection<AgentSchedulerStateRecord>(AgentMongoSetup.SchedulerStateCollectionName);
        var persona = "p-" + id;
        await states.InsertOneAsync(new AgentSchedulerStateRecord
        {
            Id = id, AgentUserId = id, PersonaId = persona, NextDueAtUtc = DateTime.UtcNow.AddMinutes(-1), AllowAutoReply = false,
        });
        var config = new Mock<IAgentLlmConfigResolver>();
        config.Setup(c => c.IsSchedulerEnabledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var engine = ActivatorUtilities.CreateInstance<AgentSchedulerEngine>(fx.Services, config.Object);
        await engine.TickAsync();
        var manual = await engine.TriggerAsync(persona, AgentScheduledAction.Post);
        Assert.Equal("EXTERNAL_AGENT_ACTIVE", manual.Code);
        config.Verify(c => c.ResolveProfileAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        var after = await states.Find(s => s.Id == id).SingleAsync();
        Assert.False(after.Paused);
        Assert.False(after.AllowAutoReply);
        Assert.True(after.NextDueAtUtc > DateTime.UtcNow);
        await fx.Change(id, "revoke", version);
        Assert.Equal("LLM_CONFIG_UNAVAILABLE", (await engine.TriggerAsync(persona, AgentScheduledAction.Post)).Code);
    }
}
