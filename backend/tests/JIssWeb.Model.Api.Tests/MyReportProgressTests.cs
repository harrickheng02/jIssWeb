using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Controllers;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;

namespace JIssWeb.Model.Api.Tests;

[Collection("ForumMe")]
public class MyReportProgressTests(ForumMeIntegrationFixture fx)
{
    private const string Path = "/api/forum/me/reports";
    private static string Id() => ObjectId.GenerateNewId().ToString();
    private readonly string _owner = "reporter-" + Id();
    private readonly DateTime _created = DateTime.UtcNow.AddMinutes(-5);
    private IMongoDatabase Db => fx.Factory.Services.GetRequiredService<IMongoClient>().GetDatabase(fx.DatabaseName);
    private IMongoCollection<ForumReportRecord> Reports => Db.GetCollection<ForumReportRecord>(ForumMongoSetup.ReportsCollectionName);
    private IMongoCollection<ForumPostRecord> Posts => Db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
    private IMongoCollection<ForumReplyRecord> Replies => Db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName);
    private IMongoCollection<InAppNotificationRecord> Notices =>
        Db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName);

    private ForumReportRecord Ticket(string status = "pending", string? post = null, string? reply = null) => new()
    {
        Id = Id(), Status = status, ReporterSub = _owner, PostId = post ?? "me-post-a",
        TargetType = reply is null ? "post" : "reply", TargetId = reply ?? post ?? "me-post-a",
        BoardTitle = "internal-board", BoardId = "general", Reason = "仅限本人查看的说明",
        ResolutionCode = "internal-code", HandledBySub = "internal-handler", AcknowledgedBySub = "internal-agent",
        CreatedAtUtc = _created, UpdatedAtUtc = _created.AddMinutes(2),
        HandledAtUtc = status == "pending" ? null : _created.AddMinutes(2),
    };

    private async Task<HttpResponseMessage> Send(string url, HttpMethod? method = null,
        object? body = null, string? user = null, string role = "member")
    {
        using var req = new HttpRequestMessage(method ?? HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestTokens.CreateAccessToken(user ?? _owner, role));
        if (body is not null) req.Content = JsonContent.Create(body);
        return await fx.Client.SendAsync(req);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage result) =>
        await result.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement> Data(HttpResponseMessage result)
    {
        result.EnsureSuccessStatusCode();
        return (await Json(result)).GetProperty("data");
    }

    private async Task<JsonElement> Read(string suffix = "", string role = "member")
    {
        using var result = await Send(Path + suffix, role: role);
        var data = await Data(result);
        Assert.True(result.Headers.CacheControl?.NoStore);
        return data;
    }

    private static JsonElement[] Rows(JsonElement data) => data.GetProperty("items").EnumerateArray().ToArray();
    private static string[] Ids(JsonElement data) => Rows(data).Select(row => row.GetProperty("id").GetString()!).ToArray();
    private static string Status(JsonElement row) => row.GetProperty("status").GetString()!;
    private static int Total(JsonElement data) => data.GetProperty("totalCount").GetInt32();

    private Task<HttpResponseMessage> Submit(string target, string reason = "原始说明", string type = "post") =>
        Send("/api/forum/reports", HttpMethod.Post, new { targetType = type, targetId = target, reason });

    private Task<HttpResponseMessage> Moderate(string id, string? status = null, string operatorId = "admin-one") =>
        status is null
            ? Send("/api/mod/reports/" + id + "/acknowledge", HttpMethod.Post, user: operatorId, role: "admin")
            : Send("/api/mod/reports/" + id, HttpMethod.Patch, new { status }, operatorId, "admin");

    private async Task<ForumPostRecord> Post(string state = "published")
    {
        var post = new ForumPostRecord
        {
            Id = Id(), AuthorSubId = "internal-author", State = state, Board = "综合",
            Title = "主题" + Id(), Body = "internal-body", CreatedAtUtc = _created,
        };
        await Posts.InsertOneAsync(post);
        return post;
    }

    [Theory]
    [InlineData("")]
    [InlineData("/someone")]
    public async Task Both_reads_require_a_session(string suffix)
    {
        using var response = await fx.Client.GetAsync(Path + suffix);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("status=")]
    [InlineData("status=unknown")]
    [InlineData("status=pending&STATUS=all")]
    [InlineData("status=acknowledged")]
    [InlineData("status=resolved")]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=51")]
    [InlineData("page=2147483647&pageSize=50")]
    [InlineData("page=1&page=2")]
    [InlineData("pageSize=20&pageSize=1")]
    public async Task Invalid_filters_and_paging_are_rejected_before_querying(string query)
    {
        using var result = await Send(Path + "?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.False((await Json(result)).GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task Empty_history_returns_zero_counts_and_no_foreign_reports()
    {
        var other = Ticket();
        other.ReporterSub = "someone-else";
        await Reports.InsertOneAsync(other);
        var list = await Read("?reporterSub=someone-else&userId=someone-else", "admin");
        Assert.Equal(0, Total(list));
        Assert.Empty(Rows(list));
        var counts = list.GetProperty("counts");
        foreach (var bucket in new[] { "all", "pending", "processing", "closed" })
            Assert.Equal(0, counts.GetProperty(bucket).GetInt32());
    }

    [Fact]
    public async Task Filters_are_applied_before_paging_and_historical_terminal_aliases_do_not_mean_processing()
    {
        var first = Ticket();
        var processing = Ticket(post: "me-post-b");
        processing.AcknowledgedAtUtc = _created.AddMinutes(1);
        var oldRejected = Ticket("dismissed");
        var oldResolved = Ticket("acknowledged");
        var rejected = Ticket("rejected");
        var resolved = Ticket("resolved");
        resolved.AcknowledgedAtUtc = _created.AddMinutes(1);
        var later = Ticket("resolved");
        later.CreatedAtUtc = _created.AddHours(-1);
        var other = Ticket();
        other.ReporterSub = "other-member";
        await Reports.InsertManyAsync([first, processing, oldRejected, oldResolved, rejected, resolved, later, other]);
        var page = await Read("?pageSize=2&status=closed&reporterSub=other-member");
        Assert.Equal(5, Total(page));
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(2, page.GetProperty("pageSize").GetInt32());
        var counts = page.GetProperty("counts");
        Assert.Equal(7, counts.GetProperty("all").GetInt32());
        Assert.Equal(1, counts.GetProperty("pending").GetInt32());
        Assert.Equal(1, counts.GetProperty("processing").GetInt32());
        Assert.Equal(5, counts.GetProperty("closed").GetInt32());
        Assert.Equal(new[] { resolved.Id, rejected.Id }, Ids(page));
        var next = await Read("?status=closed&page=2&pageSize=2");
        Assert.Equal(new[] { oldResolved.Id, oldRejected.Id }, Ids(next));
        Assert.Equal(new[] { "resolved", "rejected" }, Rows(next).Select(Status));
        Assert.Equal(new[] { later.Id }, Ids(await Read("?status=closed&page=3&pageSize=2")));
        Assert.Equal(new[] { first.Id }, Ids(await Read("?status=pending")));
        var active = await Read("?status=processing");
        Assert.Equal(new[] { processing.Id }, Ids(active));
        Assert.Equal("processing", Status(Rows(active)[0]));
        Assert.Equal(Ids(await Read()), Ids(await Read("?status=all")));
        var beyond = await Read("?status=closed&page=99");
        Assert.Empty(Rows(beyond));
        Assert.Equal(5, Total(beyond));
    }

    [Fact]
    public async Task Reasons_are_detail_only_and_even_an_admin_sees_no_actor_board_or_evidence()
    {
        var post = await Post();
        var item = Ticket("resolved", post.Id);
        item.AcknowledgedAtUtc = _created.AddMinutes(1);
        await Reports.InsertOneAsync(item);
        var list = await Read("", "admin");
        Assert.False(Assert.Single(Rows(list)).TryGetProperty("reason", out _));
        var detail = await Read("/" + item.Id, "admin");
        Assert.Equal(item.Id, detail.GetProperty("id").GetString());
        Assert.Equal(post.Id, detail.GetProperty("postId").GetString());
        Assert.Equal(post.Title, detail.GetProperty("postTitle").GetString());
        Assert.Equal(item.Reason, detail.GetProperty("reason").GetString());
        Assert.Equal("post", detail.GetProperty("targetType").GetString());
        Assert.Equal("resolved", Status(detail));
        Assert.Equal(_created, detail.GetProperty("createdAtUtc").GetDateTime(), TimeSpan.FromMilliseconds(1));
        Assert.Equal(item.AcknowledgedAtUtc.Value, detail.GetProperty("acknowledgedAtUtc").GetDateTime(), TimeSpan.FromMilliseconds(1));
        Assert.Equal(item.HandledAtUtc!.Value, detail.GetProperty("handledAtUtc").GetDateTime(), TimeSpan.FromMilliseconds(1));
        foreach (var data in new[] { list, detail })
        {
            Assert.DoesNotContain("internal-", data.GetRawText());
            Assert.DoesNotContain(_owner, data.GetRawText());
            foreach (var field in new[] { "boardId", "handledBySub", "reporterSub", "targetId", "acknowledgedBySub",
                         "resolutionCode", "authorId", "actorId", "evidence", "updatedAtUtc" })
                Assert.DoesNotContain("\"" + field + "\"", data.GetRawText());
        }
        Assert.Equal(0, (await Posts.Find(p => p.Id == post.Id).SingleAsync()).ViewCount);
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("pending_review")]
    [InlineData("draft")]
    [InlineData("missing")]
    public async Task Retained_progress_does_not_disclose_an_unavailable_thread(string state)
    {
        var post = await Post(state);
        var report = Ticket("rejected", post.Id);
        await Reports.InsertOneAsync(report);
        if (state == "missing") await Posts.DeleteOneAsync(p => p.Id == post.Id);
        foreach (var row in new[] { Assert.Single(Rows(await Read())), await Read("/" + report.Id, "admin") })
        {
            Assert.Equal(report.Id, row.GetProperty("id").GetString());
            Assert.False(row.TryGetProperty("postId", out _));
            Assert.False(row.TryGetProperty("postTitle", out _));
            Assert.DoesNotContain(post.Title, row.GetRawText());
            Assert.DoesNotContain(post.Id, row.GetRawText());
        }
        if (state != "missing")
        {
            await Posts.UpdateOneAsync(p => p.Id == post.Id, Builders<ForumPostRecord>.Update.Set(p => p.State, "published"));
            Assert.Equal(post.Title, (await Read("/" + report.Id)).GetProperty("postTitle").GetString());
        }
    }

    [Fact]
    public async Task A_reply_is_linked_only_while_public_and_attached_to_the_reported_thread()
    {
        var post = await Post();
        var reply = new ForumReplyRecord
        {
            Id = Id(), PostId = post.Id, AuthorSubId = "internal-reply-author", State = "published",
            Body = "internal-reply-body", CreatedAtUtc = _created,
        };
        await Replies.InsertOneAsync(reply);
        var report = Ticket("pending", post.Id, reply.Id);
        await Reports.InsertOneAsync(report);
        var row = Assert.Single(Rows(await Read()));
        Assert.Equal("reply", row.GetProperty("targetType").GetString());
        Assert.Equal(reply.Id, row.GetProperty("replyId").GetString());
        Assert.Equal(post.Id, row.GetProperty("postId").GetString());
        Assert.DoesNotContain("internal-", row.GetRawText());
        foreach (var state in new[] { "pending_review", "deleted", "published" })
        {
            await Replies.UpdateOneAsync(r => r.Id == reply.Id, Builders<ForumReplyRecord>.Update
                .Set(r => r.State, state).Set(r => r.PostId, state == "published" ? "me-post-b" : post.Id));
            var unavailable = await Read("/" + report.Id);
            Assert.False(unavailable.TryGetProperty("replyId", out _));
            Assert.False(unavailable.TryGetProperty("postId", out _));
            Assert.False(unavailable.TryGetProperty("postTitle", out _));
        }
    }

    [Fact]
    public async Task Unreleased_targets_including_old_wrong_parent_references_are_excluded_before_counting()
    {
        var hidden = await Post("arena_pending");
        var reply = new ForumReplyRecord { Id = Id(), State = "published", PostId = hidden.Id, Body = "private" };
        await Replies.InsertOneAsync(reply);
        var target = Ticket("resolved", hidden.Id);
        target.PostId = "";
        var child = Ticket("resolved", "me-post-a", reply.Id);
        var visible = Ticket("resolved");
        visible.CreatedAtUtc = _created.AddDays(-1);
        var foreign = Ticket("resolved");
        foreign.ReporterSub = "another-subject";
        await Reports.InsertManyAsync([target, child, visible, foreign]);
        var list = await Read("?pageSize=1&status=closed", "admin");
        Assert.Equal(new[] { visible.Id }, Ids(list));
        Assert.Equal(1, Total(list));
        Assert.Equal(1, list.GetProperty("counts").GetProperty("all").GetInt32());
        await Reports.DeleteOneAsync(r => r.Id == visible.Id);
        string? missing = null;
        foreach (var id in new[] { target.Id, child.Id, visible.Id, foreign.Id, Id() })
        {
            using var result = await Send(Path + "/" + id + "?reporterSub=another-subject", role: "admin");
            Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
            Assert.True(result.Headers.CacheControl?.NoStore);
            var json = await Json(result);
            Assert.Equal("REPORT_NOT_FOUND", json.GetProperty("code").GetString());
            missing ??= json.GetRawText();
            Assert.Equal(missing, json.GetRawText());
        }
    }

    [Fact]
    public async Task List_and_detail_each_resolve_visibility_and_public_titles_in_one_scoped_read()
    {
        var post = await Post();
        var reply = new ForumReplyRecord { Id = Id(), PostId = post.Id, State = "published" };
        await Replies.InsertOneAsync(reply);
        var ticket = Ticket("resolved", post.Id, reply.Id);
        await Reports.InsertManyAsync([ticket, Ticket("rejected", post.Id)]);

        var reads = new List<string>();
        var settings = Db.Client.Settings.Clone();
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(e =>
        {
            if (e.CommandName is "find" or "aggregate" or "count")
                reads.Add(e.CommandName + "/" + e.Command[e.CommandName].AsString);
        });
        using var client = new MongoClient(settings);
        using var scope = fx.Factory.Services.CreateScope();
        var controller = ActivatorUtilities.CreateInstance<MyForumReportsController>(scope.ServiceProvider, client);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", _owner)], "test")),
            },
        };
        Assert.IsType<OkObjectResult>((await controller.List()).Result);
        Assert.Equal(["aggregate/" + ForumMongoSetup.ReportsCollectionName], reads);
        reads.Clear();
        Assert.IsType<OkObjectResult>((await controller.Detail(ticket.Id, default)).Result);
        Assert.Equal(["aggregate/" + ForumMongoSetup.ReportsCollectionName], reads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_old_missing_parent_uses_only_the_real_target_even_after_the_reply_disappears(bool isReply)
    {
        var post = await Post();
        var child = new ForumReplyRecord { Id = Id(), State = "published", PostId = post.Id };
        await Replies.InsertOneAsync(child);
        var report = Ticket("resolved", post.Id, isReply ? child.Id : null);
        await Reports.InsertOneAsync(report);
        await Reports.UpdateOneAsync(x => x.Id == report.Id, Builders<ForumReportRecord>.Update.Unset(x => x.PostId));
        var detail = await Read("/" + report.Id);
        Assert.Equal(post.Id, detail.GetProperty("postId").GetString());
        Assert.Equal(post.Title, detail.GetProperty("postTitle").GetString());
        await Replies.DeleteOneAsync(x => x.Id == child.Id);
        var row = Assert.Single(Rows(await Read()));
        Assert.Equal(!isReply, row.TryGetProperty("postId", out _));
        Assert.False(row.TryGetProperty("replyId", out _));
        Assert.Equal("resolved", Status(row));
    }

    [Fact]
    public async Task Equal_ids_in_different_collections_do_not_hide_the_actual_public_target()
    {
        var hidden = await Post("arena_pending");
        var post = await Post();
        await Replies.InsertManyAsync([
            new ForumReplyRecord { Id = hidden.Id, PostId = post.Id, State = "published" },
            new ForumReplyRecord { Id = post.Id, PostId = hidden.Id, State = "published" },
        ]);
        var actualPost = Ticket("resolved", post.Id);
        var actualReply = Ticket("resolved", post.Id, hidden.Id);
        var privatePost = Ticket("resolved", hidden.Id);
        var privateReply = Ticket("resolved", post.Id, post.Id);
        var records = new[] { actualPost, actualReply, privatePost, privateReply };
        foreach (var record in records) record.CreatedAtUtc = DateTime.UtcNow.AddDays(1);
        await Reports.InsertManyAsync(records);
        await Notices.InsertManyAsync(records.Select(r => new InAppNotificationRecord
        {
            Id = Id(), Type = InAppNotificationTypes.ReportResolved, RecipientSubId = _owner, ReportId = r.Id,
            PostId = r.PostId, CreatedAtUtc = _created,
        }));

        var visible = new[] { actualPost.Id, actualReply.Id };
        var list = await Read("?status=closed");
        Assert.Equal(2, Total(list));
        Assert.Equal(visible.OrderDescending(), Ids(list));
        Assert.Equal(post.Title, (await Read("/" + actualPost.Id)).GetProperty("postTitle").GetString());
        Assert.Equal(hidden.Id, (await Read("/" + actualReply.Id)).GetProperty("replyId").GetString());
        foreach (var blocked in new[] { privatePost.Id, privateReply.Id })
        {
            using var response = await Send(Path + "/" + blocked);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        using var notices = await Send("/api/forum/notifications");
        var linked = Rows(await Data(notices)).Where(r => r.TryGetProperty("reportId", out _))
            .Select(r => r.GetProperty("reportId").GetString());
        Assert.Equal(visible.Order(), linked.Order());

        using var queue = await Send("/api/mod/reports?status=resolved&pageSize=50", user: "user-admin", role: "admin");
        var listed = Ids(await Data(queue)).Where(id => records.Any(r => r.Id == id));
        Assert.Equal(visible.Order(), listed.Order());
    }

    [Fact]
    public async Task The_history_has_an_owner_and_time_index_with_a_stable_tie_breaker()
    {
        using var cursor = await Reports.Indexes.ListAsync();
        var keys = new BsonDocument { { "ReporterSub", 1 }, { "CreatedAtUtc", -1 }, { "_id", -1 } };
        Assert.Contains(await cursor.ToListAsync(), index => index["key"] == keys);
    }

    [Theory]
    [InlineData("post", "me-post-a")]
    [InlineData("reply", "me-reply-b")]
    public async Task Duplicate_receipt_uses_the_original_pending_ticket_and_preserves_its_reason(string type, string target)
    {
        using var created = await Submit(target, type: type);
        var id = (await Data(created)).GetProperty("id").GetString()!;
        using var accepted = await Moderate(id);
        accepted.EnsureSuccessStatusCode();
        using var duplicate = await Submit(target, "第二次说明", type);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var error = await Json(duplicate);
        Assert.Equal("DUPLICATE_PENDING_REPORT", error.GetProperty("code").GetString());
        var receipt = error.GetProperty("data");
        Assert.Equal(id, receipt.GetProperty("id").GetString());
        Assert.Single(receipt.EnumerateObject());
        var detail = await Read("/" + id);
        Assert.Equal("原始说明", detail.GetProperty("reason").GetString());
        Assert.Equal("processing", Status(detail));
        Assert.Equal(1, Total(await Read()));
    }

    [Theory]
    [InlineData("post", "me-post-a")]
    [InlineData("reply", "me-reply-b")]
    public async Task Duplicate_receipt_resolves_a_legacy_ticket_without_a_parent(string type, string target)
    {
        using var created = await Submit(target, type: type);
        var id = (await Data(created)).GetProperty("id").GetString()!;
        await Reports.UpdateOneAsync(r => r.Id == id, Builders<ForumReportRecord>.Update.Unset(r => r.PostId));
        using var duplicate = await Submit(target, "第二次说明", type);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var error = await Json(duplicate);
        Assert.Equal(id, error.GetProperty("data").GetProperty("id").GetString());
        Assert.Equal(1, Total(await Read()));
    }

    [Theory]
    [InlineData("ReportAcknowledged", "pending_review")]
    [InlineData("ReportResolved", "deleted")]
    [InlineData("ReportAcknowledged", "published")]
    public async Task Legacy_report_title_is_never_trusted_even_after_a_different_title_is_public(string type, string state)
    {
        var post = await Post(state);
        var report = Ticket(post: post.Id);
        await Reports.InsertOneAsync(report);
        var notice = new InAppNotificationRecord
        {
            Id = Id(), Type = type, RecipientSubId = _owner, ReportId = report.Id, PostId = post.Id,
            PostTitle = "未公开的旧稿标题", CreatedAtUtc = _created, ReadAtUtc = _created,
        };
        await Notices.InsertOneAsync(notice);
        using var page = await Send("/api/forum/notifications?category=system");
        var row = Assert.Single(Rows(await Data(page)));
        Assert.DoesNotContain(notice.PostTitle, row.GetRawText());
        Assert.Equal(report.Id, row.GetProperty("reportId").GetString());
        Assert.True(row.GetProperty("read").GetBoolean());
        Assert.Equal(state == "published" ? post.Title : "", row.GetProperty("postTitle").GetString());
        Assert.Equal(notice.PostTitle, (await Notices.Find(n => n.Id == notice.Id).SingleAsync()).PostTitle);
    }

    [Fact]
    public async Task Repeated_acknowledgement_keeps_the_original_actor_and_time()
    {
        var ticket = Ticket();
        ticket.AcknowledgedAtUtc = _created.AddMinutes(1);
        await Reports.InsertOneAsync(ticket);
        using var response = await Moderate(ticket.Id);
        response.EnsureSuccessStatusCode();
        var updated = await Reports.Find(r => r.Id == ticket.Id).SingleAsync();
        Assert.Equal(ticket.AcknowledgedAtUtc.Value, updated.AcknowledgedAtUtc!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Equal(ticket.AcknowledgedBySub, updated.AcknowledgedBySub);
    }

    [Fact]
    public async Task Reopening_with_a_newer_active_report_returns_a_conflict_without_losing_either_ticket()
    {
        var closed = Ticket("resolved");
        var pending = Ticket();
        await Reports.InsertManyAsync([closed, pending]);
        using var response = await Moderate(closed.Id, "pending");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("DUPLICATE_PENDING_REPORT", (await Json(response)).GetProperty("code").GetString());
        Assert.Equal("resolved", (await Reports.Find(r => r.Id == closed.Id).SingleAsync()).Status);
        Assert.Equal("pending", (await Reports.Find(r => r.Id == pending.Id).SingleAsync()).Status);
    }

    [Fact]
    public async Task Open_process_close_reopen_and_dismiss_use_current_progress_even_after_notices_are_read()
    {
        using var submission = await Submit("me-post-a");
        var id = (await Data(submission)).GetProperty("id").GetString()!;
        Assert.Equal("pending", Status(await Read("/" + id)));
        using var accepted = await Moderate(id);
        accepted.EnsureSuccessStatusCode();
        var active = await Read("/" + id);
        Assert.Equal("processing", Status(active));
        Assert.False(active.TryGetProperty("handledAtUtc", out _));
        using var closed = await Moderate(id, "resolved");
        closed.EnsureSuccessStatusCode();
        var detail = await Read("/" + id);
        Assert.Equal("resolved", Status(detail));
        Assert.Equal(active.GetProperty("acknowledgedAtUtc").GetString(), detail.GetProperty("acknowledgedAtUtc").GetString());
        Assert.True(detail.GetProperty("handledAtUtc").GetDateTime() >= detail.GetProperty("acknowledgedAtUtc").GetDateTime());
        using var page = await Send("/api/forum/notifications?category=system");
        var notices = Rows(await Data(page));
        Assert.Equal(2, notices.Length);
        Assert.All(notices, notice =>
        {
            Assert.Equal(id, notice.GetProperty("reportId").GetString());
            Assert.Equal("", notice.GetProperty("actorId").GetString());
            Assert.False(notice.GetProperty("read").GetBoolean());
        });
        using var read = await Send("/api/forum/notifications/" + notices[0].GetProperty("id").GetString() + "/read", HttpMethod.Post);
        read.EnsureSuccessStatusCode();
        using var reopen = await Moderate(id, "pending");
        reopen.EnsureSuccessStatusCode();
        var reopened = await Read("/" + id);
        Assert.Equal("pending", Status(reopened));
        Assert.False(reopened.TryGetProperty("acknowledgedAtUtc", out _));
        Assert.False(reopened.TryGetProperty("handledAtUtc", out _));
        using var dismissed = await Moderate(id, "dismissed");
        dismissed.EnsureSuccessStatusCode();
        Assert.Equal("rejected", Status(await Read("/" + id)));
        Assert.Equal(2, await Notices.CountDocumentsAsync(n => n.ReportId == id));
        Assert.Equal(1, await Notices.CountDocumentsAsync(n => n.ReportId == id && n.ReadAtUtc != null));
    }

    [Theory]
    [InlineData("pending_review")]
    [InlineData("deleted")]
    [InlineData("draft")]
    public async Task New_report_notifications_never_collect_non_public_titles(string state)
    {
        var post = await Post(state);
        var report = Ticket(post: post.Id);
        await Reports.InsertOneAsync(report);
        using var ack = await Moderate(report.Id);
        ack.EnsureSuccessStatusCode();
        using var close = await Moderate(report.Id, "resolved");
        close.EnsureSuccessStatusCode();
        var saved = await Notices.Find(n => n.ReportId == report.Id).ToListAsync();
        Assert.Equal(2, saved.Count);
        Assert.All(saved, n => Assert.Empty(n.PostTitle));
        using var page = await Send("/api/forum/notifications?category=system");
        var items = Rows(await Data(page));
        Assert.All(items, n =>
        {
            Assert.Equal(report.Id, n.GetProperty("reportId").GetString());
            Assert.Equal("unavailable", n.GetProperty("linkState").GetString());
            Assert.DoesNotContain(post.Title, n.GetRawText());
        });
    }

    [Theory]
    [InlineData(null, "processing")]
    [InlineData("resolved", "resolved")]
    public async Task Notification_failure_does_not_undo_progress_and_retry_can_deliver_once(string? status, string expected)
    {
        var ticket = Ticket();
        await Reports.InsertOneAsync(ticket);
        Task SetValidator(BsonDocument value) => Db.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "collMod", ForumMongoSetup.NotificationsCollectionName }, { "validator", value },
        });
        try
        {
            await SetValidator(new BsonDocument("RecipientSubId", new BsonDocument("$ne", _owner)));
            using var first = await Moderate(ticket.Id, status);
            first.EnsureSuccessStatusCode();
            Assert.Equal(expected, Status(await Read("/" + ticket.Id)));
            Assert.False(await Notices.Find(n => n.ReportId == ticket.Id).AnyAsync());
        }
        finally
        {
            await SetValidator(new BsonDocument());
        }

        using var second = await Moderate(ticket.Id, status, "admin-two");
        second.EnsureSuccessStatusCode();
        using var third = await Moderate(ticket.Id, status);
        third.EnsureSuccessStatusCode();
        var saved = await Notices.Find(n => n.ReportId == ticket.Id).SingleAsync();
        var current = await Reports.Find(r => r.Id == ticket.Id).SingleAsync();
        if (status is null)
        {
            Assert.Equal("admin-one", current.AcknowledgedBySub);
            Assert.Equal(current.AcknowledgedAtUtc, saved.CreatedAtUtc);
        }
    }

    [Theory]
    [InlineData(null, "resolved")]
    [InlineData("rejected", "resolved")]
    [InlineData("resolved", null)]
    [InlineData(null, null)]
    public async Task Concurrent_actions_do_not_overwrite_the_first_decision(string? lateAction, string? firstAction)
    {
        var ticket = Ticket();
        await Reports.InsertOneAsync(ticket);

        // Pause a second moderator after the permission check, immediately before the database write.
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim(false);
        var settings = Db.Client.Settings.Clone();
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(e =>
        {
            if (e.CommandName is "update" or "findAndModify"
                && e.Command[e.CommandName] == ForumMongoSetup.ReportsCollectionName && reached.TrySetResult())
                resume.Wait(TimeSpan.FromSeconds(15));
        });
        using var client = new MongoClient(settings);
        using var scope = fx.Factory.Services.CreateScope();
        var controller = ActivatorUtilities.CreateInstance<ModReportsController>(scope.ServiceProvider, client);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim("sub", "admin-two"), new Claim(ForumRoleClaim.Name, ForumRoleClaim.Admin),
                ], "test")),
            },
        };
        var late = Task.Run(() => lateAction is null
            ? controller.Acknowledge(ticket.Id)
            : controller.PatchStatus(ticket.Id, new PatchForumReportRequest { Status = lateAction }));
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var first = await Moderate(ticket.Id, firstAction);
            first.EnsureSuccessStatusCode();
        }
        finally
        {
            resume.Set();
        }

        var response = (await late).Result;
        if (lateAction is not null) Assert.IsType<ConflictObjectResult>(response);
        else if (firstAction is not null) Assert.IsType<BadRequestObjectResult>(response);
        else Assert.IsType<OkObjectResult>(response);
        var current = await Reports.Find(r => r.Id == ticket.Id).SingleAsync();
        Assert.Equal(firstAction ?? "pending", current.Status);
        if (firstAction is null) Assert.Equal("admin-one", current.AcknowledgedBySub);
        else Assert.Null(current.AcknowledgedAtUtc);
        Assert.Equal(1, await Notices.CountDocumentsAsync(n => n.ReportId == ticket.Id));
        var audit = Db.GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName);
        Assert.Equal(1, await audit.CountDocumentsAsync(a => a.TargetId == ticket.Id));
    }

    private Task<HttpResponseMessage> DecideFrom(string id, string? status, string query,
        string user = "admin-two", string role = "admin") =>
        status is null
            ? Send("/api/mod/reports/" + id + "/acknowledge?" + query, HttpMethod.Post, user: user, role: role)
            : Send("/api/mod/reports/" + id + "?" + query, HttpMethod.Patch, new { status }, user, role);

    private static string Version(DateTime timestamp) => "expectedUpdatedAtUtc=" + Uri.EscapeDataString(timestamp.ToString("O"));

    [Theory]
    [InlineData(null)]
    [InlineData("rejected")]
    [InlineData("pending")]
    public async Task Stale_queue_decisions_do_not_overwrite_a_closed_report_or_repeat_side_effects(string? action)
    {
        var ticket = Ticket();
        await Reports.InsertOneAsync(ticket);
        var original = await Reports.Find(r => r.Id == ticket.Id).SingleAsync();
        using var close = await Moderate(ticket.Id, "resolved");
        var closed = await Data(close);
        using var late = await DecideFrom(ticket.Id, action, Version(original.UpdatedAtUtc));
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal("REPORT_CHANGED", (await Json(late)).GetProperty("code").GetString());
        var current = await Reports.Find(r => r.Id == ticket.Id).SingleAsync();
        Assert.Equal("resolved", current.Status);
        Assert.Equal("admin-one", current.HandledBySub);
        Assert.Equal(closed.GetProperty("updatedAtUtc").GetDateTime(), current.UpdatedAtUtc);
        Assert.Equal(1, await Notices.CountDocumentsAsync(n => n.ReportId == ticket.Id));
        var audit = Db.GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName);
        var evidence = Db.GetCollection<ForumReportEvidenceSnapshotRecord>(ForumMongoSetup.ReportEvidenceSnapshotsCollectionName);
        Assert.Equal(1, await audit.CountDocumentsAsync(r => r.TargetId == ticket.Id));
        Assert.Equal(1, await evidence.CountDocumentsAsync(r => r.ReportId == ticket.Id));
        using var reopen = await DecideFrom(ticket.Id, "pending", Version(current.UpdatedAtUtc));
        reopen.EnsureSuccessStatusCode();
        Assert.Equal("pending", Status(await Read("/" + ticket.Id)));
    }

    [Fact]
    public async Task Version_advances_even_if_millisecond_clock_has_not_caught_up_and_old_ack_cannot_cross_reopen()
    {
        var ticket = Ticket();
        ticket.UpdatedAtUtc = DateTime.UtcNow.AddMinutes(1);
        await Reports.InsertOneAsync(ticket);
        var first = (await Reports.Find(r => r.Id == ticket.Id).SingleAsync()).UpdatedAtUtc;
        using var ack = await DecideFrom(ticket.Id, null, Version(first));
        var processing = await Data(ack);
        var second = processing.GetProperty("updatedAtUtc").GetDateTime();
        Assert.True(second > first);
        Assert.True(processing.GetProperty("acknowledgedAtUtc").GetDateTime() < first);
        using var late = await DecideFrom(ticket.Id, "rejected", Version(first));
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        using var close = await DecideFrom(ticket.Id, "resolved", Version(second));
        var third = (await Data(close)).GetProperty("updatedAtUtc").GetDateTime();
        Assert.True(third > second);
        using var reopen = await DecideFrom(ticket.Id, "pending", Version(third));
        Assert.True((await Data(reopen)).GetProperty("updatedAtUtc").GetDateTime() > third);
        using var oldAck = await DecideFrom(ticket.Id, null, Version(first));
        Assert.Equal(HttpStatusCode.Conflict, oldAck.StatusCode);
        Assert.Equal("pending", Status(await Read("/" + ticket.Id)));
    }

    [Theory]
    [InlineData(null, "expectedUpdatedAtUtc=")]
    [InlineData("resolved", "expectedUpdatedAtUtc=")]
    [InlineData(null, "expectedUpdatedAtUtc=no-date")]
    [InlineData("resolved", "expectedUpdatedAtUtc=2026-01-01&expectedUpdatedAtUtc=2026-01-02")]
    public async Task A_malformed_precondition_must_not_become_an_unconditional_write(string? action, string query)
    {
        var ticket = Ticket();
        await Reports.InsertOneAsync(ticket);
        using var result = await DecideFrom(ticket.Id, action, query);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal("pending", Status(await Read("/" + ticket.Id)));
        Assert.False(await Notices.Find(n => n.ReportId == ticket.Id).AnyAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("resolved")]
    public async Task Comparing_timestamps_never_grants_a_moderator_cross_board_information(string? action)
    {
        var ticket = Ticket(post: "me-post-tech");
        ticket.BoardId = "tech";
        await Reports.InsertOneAsync(ticket);
        using var result = await DecideFrom(ticket.Id, action, Version(_created), "user-mod", "moderator");
        Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
        Assert.Equal("pending", Status(await Read("/" + ticket.Id)));
    }

    [Fact]
    public async Task Older_pending_reports_without_an_update_timestamp_can_be_acknowledged_and_closed()
    {
        var ticket = Ticket();
        await Reports.InsertOneAsync(ticket);
        await Reports.UpdateOneAsync(x => x.Id == ticket.Id,
            Builders<ForumReportRecord>.Update.Unset(x => x.UpdatedAtUtc).Unset(x => x.AcknowledgedAtUtc));
        using var ack = await DecideFrom(ticket.Id, null, "expectedUpdatedAtUtc=0001-01-01T00:00:00");
        var saved = await Data(ack);
        Assert.Equal("processing", Status(await Read("/" + ticket.Id)));
        using var close = await DecideFrom(ticket.Id, "resolved",
            "expectedUpdatedAtUtc=" + Uri.EscapeDataString(saved.GetProperty("updatedAtUtc").GetString()!));
        close.EnsureSuccessStatusCode();
        Assert.Equal("resolved", Status(await Read("/" + ticket.Id)));
    }

    [Fact]
    public async Task Notifications_only_link_to_available_reports_owned_by_the_recipient()
    {
        var privatePost = await Post("arena_pending");
        var mine = Ticket("resolved");
        var hidden = Ticket("resolved", privatePost.Id);
        var hiddenReply = new ForumReplyRecord { Id = Id(), PostId = privatePost.Id, State = "deleted" };
        await Replies.InsertOneAsync(hiddenReply);
        var hiddenChild = Ticket("resolved", "me-post-a", hiddenReply.Id);
        var foreign = Ticket("resolved");
        foreign.ReporterSub = "unrelated";
        var unrelatedType = Ticket("resolved");
        await Reports.InsertManyAsync([mine, hidden, hiddenChild, foreign, unrelatedType]);
        InAppNotificationRecord Notice(string id, string type = "ReportResolved") => new()
        {
            Id = Id(), Type = type, RecipientSubId = _owner, ReportId = id, PostId = "me-post-a",
            PostTitle = "通知快照", CreatedAtUtc = _created,
        };
        await Notices.InsertManyAsync([Notice(mine.Id), Notice(hidden.Id), Notice(hiddenChild.Id),
            Notice(foreign.Id), Notice(Id()),
            Notice(unrelatedType.Id, "ForumWarning")]);
        using var first = await Send("/api/forum/notifications");
        var rows = Rows(await Data(first));
        Assert.Equal(6, rows.Length);
        var linked = Assert.Single(rows, r => r.TryGetProperty("reportId", out _));
        Assert.Equal(mine.Id, linked.GetProperty("reportId").GetString());
        await Reports.DeleteOneAsync(r => r.Id == mine.Id);
        using var next = await Send("/api/forum/notifications");
        Assert.All(Rows(await Data(next)), n => Assert.False(n.TryGetProperty("reportId", out _)));
    }
}
