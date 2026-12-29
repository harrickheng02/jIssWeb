using System.Net;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Report.Api.Tests;

[Collection("ReportDashboard")]
public sealed class ArenaWeeklyRecapTests(ReportDashboardFixture fixture) : ArenaReportTestBase(fixture)
{
    private const string Path = "/api/report/arena/weekly";
    private const string Week = "2026-04-06";
    private const string Player = "private-player";
    private IMongoCollection<BsonDocument> Jobs => Db.GetCollection<BsonDocument>("arena_reveal_jobs");
    private IMongoCollection<BsonDocument> Authors => Db.GetCollection<BsonDocument>("agent_personas");
    private IMongoCollection<BsonDocument> Posts => Db.GetCollection<BsonDocument>("forum_posts");
    private IMongoCollection<BsonDocument> Events => Db.GetCollection<BsonDocument>("arena_points_events");

    private async Task<JsonElement> Get(string relative = "", HttpStatusCode status = HttpStatusCode.OK,
        string? sub = null, string role = "member", string type = "human")
    {
        using var response = await Request(Path + relative, sub, role, type);
        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private-", body);
        if (!response.IsSuccessStatusCode)
        {
            Assert.DoesNotContain("\"hits\"", body);
            Assert.DoesNotContain("\"items\"", body);
            if (body.Length == 0) return default;
        }
        using var doc = JsonDocument.Parse(body);
        if (!response.IsSuccessStatusCode) return doc.RootElement.Clone();
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
        return doc.RootElement.GetProperty("data").Clone();
    }

    private Task Release(string week, string[]? ids = null, string state = "completed",
        DateTime? published = null, bool delivering = false)
    {
        var job = new BsonDocument
        {
            { "WeekKey", week }, { "State", state },
            { "PublishedAtUtc", published ?? Now.AddDays(-2).UtcDateTime }, { "ProcessedCount", 7777 },
            { "ConfessionPostIds", new BsonArray(ids ?? []) }, { "RunId", "private-run" },
        };
        if (delivering) job["Deliveries"] = new BsonArray { new BsonDocument("TargetUserId", "private-waiting") };
        return Jobs.InsertOneAsync(job);
    }

    private Task Author(string id, string state = "eliminated", string? name = null, string? binding = null) =>
        Authors.InsertOneAsync(new BsonDocument
        {
            { "_id", id }, { "AgentUserId", binding ?? id }, { "Nickname", name ?? "灯塔" }, { "State", state },
            { "PersonaId", "private-persona" }, { "Prompt", "private-prompt" }, { "LlmProfileId", "private-model" },
        });

    private Task Post(string postId, string author, string state = "published", string body = "说说我在论坛里的故事。") =>
        Posts.InsertOneAsync(new BsonDocument
        {
            { "_id", postId }, { "AuthorSubId", author }, { "State", state }, { "Body", body },
            { "Title", "我的自白" }, { "Tags", new BsonArray { "图灵场", "自白" } },
            { "ViewCount", 2 }, { "Excerpt", "private-outdated-preview" },
        });

    private Task Decision(string player, string type = "accusation_hit", string week = Week, string target = "private-target") =>
        Events.InsertOneAsync(new BsonDocument
        {
            { "WeekId", week }, { "UserId", player }, { "TargetUserId", target }, { "Type", type },
            { "Delta", 12345 }, { "AccusationId", "private-accusation" }, { "EventId", "private-event" },
        });

    [Fact]
    public async Task NoAvailableReportsIsDifferentFromSelectingAnUnknownWeek()
    {
        var empty = await Get();
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("week").ValueKind);
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        Assert.Equal(0, empty.GetProperty("total").GetInt32());
        var missing = await Get("?week=" + Week, HttpStatusCode.NotFound);
        Assert.Equal("WEEK_NOT_AVAILABLE", missing.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("?week=")]
    [InlineData("?week=2026-04-07")]
    [InlineData("?week=2026-4-6")]
    [InlineData("?week=2026-02-30")]
    [InlineData("?week=2026-04-06&week=2026-04-13")]
    [InlineData("?week=2026-04-06&page=01")]
    [InlineData("?week=2026-04-06&page=0")]
    [InlineData("?week=2026-04-06&page=2&page=1")]
    [InlineData("?week=2026-04-06&page=2147483647")]
    [InlineData("?page=1")]
    [InlineData("?userId=another")]
    [InlineData("?week=2026-04-06&pageSize=100")]
    public async Task PublicRangeRejectsAmbiguousOrExtraParameters(string query)
    {
        await Release(Week);
        await Get(query, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ChronologicalNavigationSkipsGapsMalformedKeysAndPartialReleases()
    {
        await Release("2026-03-09", published: Now.UtcDateTime); // 较早周补发
        await Release("2026-03-16", delivering: true);
        await Release(Week);
        await Release("2026-04-13", state: "revealing");
        await Release("2026-05-25", published: Now.AddHours(-1).UtcDateTime);
        await Release("2026-05-26"); // 非周一
        await Release("2026-05-99");
        await Release("2026-06-01"); // 上海本周
        await Release("2026-06-08");
        var latest = await Get();
        Assert.Equal("2026-05-25", latest.GetProperty("week").GetString());
        Assert.Equal(Now.AddHours(-1).UtcDateTime, latest.GetProperty("publishedAtUtc").GetDateTime());
        Assert.Equal(Week, latest.GetProperty("previousWeek").GetString());
        Assert.Null(latest.GetProperty("nextWeek").GetString());
        var middle = await Get("?week=" + Week);
        Assert.Equal("2026-03-09", middle.GetProperty("previousWeek").GetString());
        Assert.Equal("2026-05-25", middle.GetProperty("nextWeek").GetString());
        Assert.Null((await Get("?week=2026-03-09")).GetProperty("previousWeek").GetString());
    }

    [Theory]
    [InlineData("settling")]
    [InlineData("settled")]
    [InlineData("revealing")]
    [InlineData("no-date")]
    [InlineData("null-date")]
    [InlineData("future-date")]
    [InlineData("unfinished-delivery")]
    [InlineData("array-state")]
    [InlineData("not-created")]
    [InlineData("current-week")]
    public async Task IneligibleWeeksAreIndistinguishableForBothReads(string kind)
    {
        var week = kind == "current-week" ? "2026-06-01" : Week;
        if (kind != "not-created")
        {
            await Release(week, ["private-post"], kind is "settling" or "settled" or "revealing" ? kind : "completed",
                kind == "future-date" ? Now.AddSeconds(1).UtcDateTime : null, kind == "unfinished-delivery");
            if (kind == "no-date")
                await Jobs.UpdateOneAsync(new BsonDocument(), new BsonDocument("$unset", new BsonDocument("PublishedAtUtc", 1)));
            if (kind == "null-date")
                await Jobs.UpdateOneAsync(new BsonDocument(), new BsonDocument("$set", new BsonDocument("PublishedAtUtc", BsonNull.Value)));
            if (kind == "array-state")
                await Jobs.UpdateOneAsync(new BsonDocument(), new BsonDocument("$set", new BsonDocument("State", new BsonArray { "completed" })));
        }
        await Decision(Player, week: week);
        Assert.Null((await Get()).GetProperty("week").GetString());
        var guest = await Get("?week=" + week, HttpStatusCode.NotFound);
        var personal = await Get("/me?week=" + week, HttpStatusCode.NotFound, Player);
        Assert.Equal("WEEK_NOT_AVAILABLE", guest.GetProperty("code").GetString());
        Assert.Equal(guest.GetRawText(), personal.GetRawText());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LegacyUnfinishedWorkBlocksBothReadsAndNavigationUntilRelease(bool pendingPost)
    {
        await Release("2026-03-30");
        await Release(Week, ["post"]);
        await Decision(Player);
        await Post("post", "agent", pendingPost ? "arena_pending" : "published");
        var job = await Jobs.Find(new BsonDocument("WeekKey", Week)).SingleAsync();
        var notices = Db.GetCollection<BsonDocument>("forum_in_app_notifications");
        if (!pendingPost) await notices.InsertOneAsync(new BsonDocument("BatchId", job["_id"].ToString()));
        await Get("?week=" + Week, HttpStatusCode.NotFound);
        await Get("/me?week=" + Week, HttpStatusCode.NotFound, Player);
        var prior = await Get();
        Assert.Equal("2026-03-30", prior.GetProperty("week").GetString());
        Assert.Null(prior.GetProperty("nextWeek").GetString());
        await Posts.UpdateOneAsync(new BsonDocument("_id", "post"), Builders<BsonDocument>.Update.Set("State", "deleted"));
        await notices.UpdateManyAsync(new BsonDocument(), Builders<BsonDocument>.Update.Set("ReleasedAtUtc", Now.UtcDateTime));
        Assert.Equal(Week, (await Get()).GetProperty("week").GetString());
        await Get("/me?week=" + Week, sub: Player);
    }

    [Fact]
    public async Task WhitespaceCannotHideTheNextValidConfessionOrUseAPageSlot()
    {
        await Release(Week, ["a", "b", "c"]);
        await Author("agent");
        await Author("other");
        await Post("a", "agent", body: " \t\n");
        await Post("b", "agent");
        await Post("c", "other");
        await Posts.UpdateOneAsync(new BsonDocument("_id", "c"), Builders<BsonDocument>.Update.Set("Title", "　 "));
        var result = await Get();
        Assert.Equal(1, result.GetProperty("total").GetInt32());
        Assert.Equal("b", Assert.Single(result.GetProperty("items").EnumerateArray()).GetProperty("postId").GetString());
    }

    [Fact]
    public async Task PublicCardsOnlyContainDisclosedAuthorsAndTheirCurrentVisibleConfessions()
    {
        await Release(Week, ["p1", "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9", "missing"]);
        // 已经完整投递的周，仍需逐条核对当前帖子状态。旧批次中断由上面的两条场景单独验证。
        await Jobs.UpdateOneAsync(new BsonDocument("WeekKey", Week),
            Builders<BsonDocument>.Update.Set("DeliveredAtUtc", Now.UtcDateTime));
        await Author("private-agent");
        await Author("private-active", "active", "潜伏中");
        await Author("private-archived", "archived");
        await Author("private-wrong", binding: "someone-else");
        await Post("p1", "private-agent");
        await Post("p2", "private-agent"); // 同一作者不重复计数
        await Post("p3", "private-active");
        await Post("p4", "private-archived");
        await Post("p5", "private-human");
        await Post("p6", "private-wrong");
        foreach (var (id, state) in new[] { ("p7", "deleted"), ("p8", "pending_review"), ("p9", "arena_pending") })
        {
            await Author("private-" + id);
            await Post(id, "private-" + id, state);
        }
        await Author("private-extra");
        await Post("unattached", "private-extra"); // 副标签和标题无法冒充当周自白
        await Decision(Player);
        var result = await Get();
        var admin = await Get("?week=" + Week, sub: Player, role: "admin");
        Assert.Equal(result.GetRawText(), admin.GetRawText());
        Assert.Equal(new[] { "items", "nextWeek", "page", "pageSize", "previousWeek", "publishedAtUtc", "total", "week" },
            result.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(1, result.GetProperty("total").GetInt32());
        var row = Assert.Single(result.GetProperty("items").EnumerateArray());
        Assert.Equal(new[] { "excerpt", "nickname", "postId", "title" }, row.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("p1", row.GetProperty("postId").GetString());
        Assert.Equal("灯塔", row.GetProperty("nickname").GetString());
        Assert.Equal("我的自白", row.GetProperty("title").GetString());
        Assert.Equal("说说我在论坛里的故事。", row.GetProperty("excerpt").GetString());
        Assert.Equal(2, (await Posts.Find(new BsonDocument("_id", "p1")).SingleAsync())["ViewCount"].AsInt32);

        await Posts.UpdateManyAsync(new BsonDocument("AuthorSubId", "private-agent"),
            new BsonDocument("$set", new BsonDocument("State", "deleted")));
        var after = await Get("?week=" + Week);
        Assert.Equal(0, after.GetProperty("total").GetInt32());
        Assert.Empty(after.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task InvalidLinksAndMalformedPublicTextDoNotBreakOtherCards()
    {
        await Release(Week, ["p1", "p2", "p3", "p4", "../p5"]);
        foreach (var id in new[] { "p1", "p2", "p3", "p4", "../p5" })
        {
            await Author("owner-" + id);
            await Post(id, "owner-" + id);
        }
        await Posts.UpdateOneAsync(new BsonDocument("_id", "p2"),
            new BsonDocument("$set", new BsonDocument("Body", new BsonDocument("text", "private-invalid"))));
        await Posts.UpdateOneAsync(new BsonDocument("_id", "p3"),
            new BsonDocument("$set", new BsonDocument("Title", new BsonArray { "private-invalid" })));
        await Authors.UpdateOneAsync(new BsonDocument("_id", "owner-p4"),
            new BsonDocument("$set", new BsonDocument("Nickname", new BsonDocument("name", "private-invalid"))));

        var report = await Get();
        Assert.Equal(2, report.GetProperty("total").GetInt32());
        var cards = report.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal("p1", cards[0].GetProperty("postId").GetString());
        Assert.Equal("p4", cards[1].GetProperty("postId").GetString());
        Assert.Equal("已揭露 AI", cards[1].GetProperty("nickname").GetString());
    }

    [Fact]
    public async Task RecountingAfterWithdrawalAndPagingNeverExposeAHiddenRow()
    {
        var ids = Enumerable.Range(1, 15).Select(i => $"post-{i:D2}").ToArray();
        await Release(Week, ids.Reverse().ToArray());
        foreach (var id in ids)
        {
            await Author("private-" + id, name: id == ids[0] ? " " : "公开名");
            await Post(id, "private-" + id, id == ids[2] ? "deleted" : "published",
                string.Concat(Enumerable.Repeat("🌱", 130)) + "private-too-long");
        }
        var first = await Get();
        var second = await Get($"?week={Week}&page=2");
        Assert.Equal(12, first.GetProperty("pageSize").GetInt32());
        Assert.Equal(12, first.GetProperty("items").GetArrayLength());
        var card = first.GetProperty("items")[0];
        Assert.Equal("已揭露 AI", card.GetProperty("nickname").GetString());
        Assert.Equal(120, card.GetProperty("excerpt").GetString()!.EnumerateRunes().Count());
        Assert.Equal(2, second.GetProperty("page").GetInt32());
        Assert.Equal(14, second.GetProperty("total").GetInt32());
        var loaded = first.GetProperty("items").EnumerateArray().Concat(second.GetProperty("items").EnumerateArray());
        Assert.Equal(ids.Where(i => i != ids[2]), loaded.Select(i => i.GetProperty("postId").GetString()));
        await Authors.UpdateManyAsync(new BsonDocument(), new BsonDocument("$set", new BsonDocument("State", "active")));
        var gone = await Get($"?week={Week}&page=2");
        Assert.Empty(gone.GetProperty("items").EnumerateArray());
        Assert.Equal(0, gone.GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData(null, "human", 401)]
    [InlineData(Player, "agent", 403)]
    [InlineData(Player, "AGENT", 403)]
    public async Task PersonalReadRequiresHumanLogin(string? sub, string type, int status)
    {
        await Release(Week);
        await Decision(Player);
        await Get("/me?week=" + Week, (HttpStatusCode)status, sub, "admin", type);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?week=")]
    [InlineData("?week=2026-04-07")]
    [InlineData("?week=2026-04-06&page=2")]
    [InlineData("?week=2026-04-06&week=2026-04-06")]
    [InlineData("?week=2026-04-06&userId=other")]
    [InlineData("?week=2026-04-06&sub=other")]
    [InlineData("?week=2026-04-06&targetUserId=other")]
    public async Task NoAccountOrExtraFiltersEvenForAdmin(string query)
    {
        await Release(Week);
        await Get("/me" + query, HttpStatusCode.BadRequest, Player, "admin");
    }

    [Fact]
    public async Task IncompleteDecisionsDoNotInflateTheCallersResults()
    {
        await Release(Week);
        await Decision(Player);
        await Decision(Player, "accusation_miss", target: "  ");
        foreach (var target in new BsonValue[] { BsonNull.Value, new BsonArray { "private-target" }, 0 })
            await Events.InsertOneAsync(new BsonDocument
            {
                { "UserId", Player }, { "WeekId", Week }, { "Type", "accusation_hit" }, { "TargetUserId", target },
            });

        var result = await Get("/me?week=" + Week, sub: Player);
        Assert.Equal(1, result.GetProperty("hits").GetInt32());
        Assert.Equal(0, result.GetProperty("misses").GetInt32());
    }

    [Fact]
    public async Task PersonalSummaryCountsOnlySettledDecisionsForTheCurrentSubjectAndWeek()
    {
        await Release(Week);
        await Decision(Player);
        await Decision(Player, target: "private-other");
        await Decision(Player, "accusation_miss");
        await Decision("private-another-player");
        await Decision(Player, week: "2026-04-13");
        await Decision(Player, type: "other");
        await Db.GetCollection<BsonDocument>("arena_accusations").InsertOneAsync(new BsonDocument
        {
            { "WeekKey", Week }, { "AccuserId", Player }, { "Status", "pending" },
        });
        foreach (var field in new[] { "UserId", "WeekId", "Type" })
        {
            var row = new BsonDocument
            {
                { "UserId", Player }, { "WeekId", Week }, { "Type", "accusation_hit" }, { "TargetUserId", "private-target" },
            };
            row[field] = new BsonArray { row[field] };
            await Events.InsertOneAsync(row);
        }

        var result = await Get("/me?week=" + Week, sub: Player);
        Assert.Equal(new[] { "hits", "misses", "week" }, result.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(Week, result.GetProperty("week").GetString());
        Assert.Equal(2, result.GetProperty("hits").GetInt32());
        Assert.Equal(1, result.GetProperty("misses").GetInt32());
        var admin = await Get("/me?week=" + Week, sub: "unrelated", role: "admin");
        Assert.Equal(0, admin.GetProperty("hits").GetInt32());
        Assert.Equal(0, admin.GetProperty("misses").GetInt32());
        var another = await Get("/me?week=" + Week, sub: "private-another-player", type: "");
        Assert.Equal(1, another.GetProperty("hits").GetInt32());
        Assert.Equal(0, another.GetProperty("misses").GetInt32());
    }
}
