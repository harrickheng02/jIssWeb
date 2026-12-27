using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Model.Api.Controllers;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

/// <summary>Filtering private parents must not discard normal history after a target was purged.</summary>
public sealed class ArenaPrivateHistoryTests : IClassFixture<ContentModerationIntegrationFixture>, IAsyncLifetime
{
    private const string Private = "unreleased-post";
    private const string Child = "unreleased-reply";
    private const string Public = "normal-post";
    private const string Missing = "purged-post";
    private const string Viewer = "history-viewer";
    private readonly DateTime _now = DateTime.UtcNow.AddMinutes(-1);
    private readonly WebApplicationFactory<Program> _factory;
    private readonly IMongoDatabase _db;

    private IMongoCollection<ForumModerationAuditRecord> Audit =>
        _db.GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName);
    private IMongoCollection<ForumReportRecord> Reports =>
        _db.GetCollection<ForumReportRecord>(ForumMongoSetup.ReportsCollectionName);
    private IMongoCollection<ForumReportEvidenceSnapshotRecord> Snapshots =>
        _db.GetCollection<ForumReportEvidenceSnapshotRecord>(ForumMongoSetup.ReportEvidenceSnapshotsCollectionName);
    private IMongoCollection<ForumModerationQueueRecord> Queue =>
        _db.GetCollection<ForumModerationQueueRecord>(ForumMongoSetup.ModerationQueueCollectionName);

    public ArenaPrivateHistoryTests(ContentModerationIntegrationFixture fx)
    {
        // Per-case database keeps pagination assertions independent while sharing Mongo2Go.
        var name = "private_history_" + Guid.NewGuid().ToString("N");
        _db = fx.Db().Client.GetDatabase(name);
        _factory = fx.CreateFactory(b => b.UseSetting("Mongo:DatabaseName", name));
    }

    public async Task InitializeAsync()
    {
        await _db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName).InsertManyAsync(new[]
        {
            new ForumPostRecord { Id = Private, State = "arena_pending", Board = "综合", AuthorSubId = "private-author" },
            new ForumPostRecord { Id = Public, State = "published", Board = "综合", AuthorSubId = "other-author" },
        });
        await _db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName).InsertManyAsync(new[]
        {
            new ForumReplyRecord { Id = Child, PostId = Private, AuthorSubId = Viewer, CreatedAtUtc = _now },
            new ForumReplyRecord { Id = "normal-reply", PostId = Public, AuthorSubId = Viewer, CreatedAtUtc = _now.AddSeconds(-1) },
        });
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private HttpClient Client(string role)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            role == "moderator" ? JwtTestTokens.CreateAccessToken(Viewer, role, new[] { "general" })
                : JwtTestTokens.CreateAccessToken(Viewer, role));
        return client;
    }

    private ForumModerationAuditRecord AuditRow(string target, int order, string? postId = null)
    {
        var metadata = new Dictionary<string, object> { ["boardId"] = "general" };
        if (postId is not null) metadata["postId"] = postId;
        return new ForumModerationAuditRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), TargetId = target,
            TargetType = target == Child ? "reply" : postId is null ? "post" : "report",
            Action = target == Child ? "reply.delete" : "post.setSticky",
            Metadata = metadata, OperatorSub = "operator", OccurredAtUtc = _now.AddSeconds(order),
        };
    }

    [Theory]
    [InlineData("admin", false)]
    [InlineData("moderator", false)]
    [InlineData("admin", true)]
    [InlineData("moderator", true)]
    public async Task AuditFeedAndCsvExcludePrivatePostReplyAndMetadataReferences(string role, bool export)
    {
        await Audit.InsertManyAsync(new[]
        {
            AuditRow(Private, 5), AuditRow(Child, 4), AuditRow("private-report", 3, Private),
            AuditRow(Public, 2), AuditRow(Missing, 1),
        });
        using var client = Client(role);
        if (export)
        {
            var csv = await client.GetStringAsync("/api/mod/audit/export");
            Assert.Contains(Public, csv);
            Assert.Contains(Missing, csv);
            Assert.DoesNotContain(Private, csv);
            Assert.DoesNotContain(Child, csv);
            Assert.DoesNotContain("private-report", csv);
            return;
        }

        for (var page = 1; page <= 2; page++)
        {
            var result = await client.GetFromJsonAsync<ApiResult<PagedAuditFeedDto>>(
                $"/api/mod/audit/feed?pageSize=1&page={page}");
            Assert.Equal(2, result!.Data!.TotalCount);
            Assert.Equal(page == 1 ? Public : Missing, Assert.Single(result.Data.Items).TargetId);
        }
    }

    private ForumReportRecord Report(string target, int order = 0, bool closed = false) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(), ReporterSub = "reporter",
        TargetType = target == Child ? "reply" : "post", TargetId = target,
        PostId = target == Child ? Private : target, BoardId = "general", BoardTitle = "综合",
        Status = closed ? "resolved" : "pending", HandledAtUtc = closed ? _now : null,
        HandledBySub = closed ? "moderator" : null, CreatedAtUtc = _now.AddSeconds(order), UpdatedAtUtc = _now,
    };

    [Theory]
    [InlineData("moderator")]
    [InlineData("admin")]
    public async Task ReportCountAndPaginationKeepOnlyOrdinaryAndPurgedTargets(string role)
    {
        await Reports.InsertManyAsync(new[] { Report(Private, 4), Report(Child, 3), Report(Public, 2), Report(Missing, 1) });
        using var client = Client(role);
        for (var page = 1; page <= 2; page++)
        {
            var result = await client.GetFromJsonAsync<ApiResult<PagedForumReportsDto>>(
                $"/api/mod/reports?status=pending&pageSize=1&page={page}");
            Assert.Equal(2, result!.Data!.TotalCount);
            Assert.Equal(page == 1 ? Public : Missing, Assert.Single(result.Data.Items).TargetId);
        }
    }

    [Theory]
    [InlineData(Private, true)]
    [InlineData(Private, false)]
    [InlineData(Child, true)]
    [InlineData(Child, false)]
    public async Task PrivateReportsCannotBeAcknowledgedOrClosed(string target, bool acknowledge)
    {
        var report = Report(target);
        await Reports.InsertOneAsync(report);
        using var client = Client(acknowledge ? "moderator" : "admin");
        var path = $"/api/mod/reports/{report.Id}";
        using var result = acknowledge
            ? await client.PostAsync(path + "/acknowledge", null)
            : await client.PatchAsJsonAsync(path, new { status = "resolved" });
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        var saved = await Reports.Find(x => x.Id == report.Id).SingleAsync();
        Assert.Equal("pending", saved.Status);
        Assert.Null(saved.AcknowledgedAtUtc);
        Assert.Null(saved.HandledAtUtc);
        Assert.False(await Snapshots.Find(x => x.ReportId == report.Id).AnyAsync());
        Assert.False(await _db.GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName)
            .Find(x => x.ReportId == report.Id).AnyAsync());
    }

    [Theory]
    [InlineData(Private, true)]
    [InlineData(Private, false)]
    [InlineData(Child, true)]
    [InlineData(Child, false)]
    [InlineData(Missing, true)]
    [InlineData(Missing, false)]
    public async Task EvidenceChecksPrivateParentBeforeBackfillAndAfterReportPurge(string target, bool snapshotOnly)
    {
        var report = Report(target, closed: true);
        if (snapshotOnly)
            await Snapshots.InsertOneAsync(new ForumReportEvidenceSnapshotRecord
            {
                Id = ObjectId.GenerateNewId().ToString(), ReportId = report.Id, BoardId = "general",
                HandledAtUtc = _now, SnapshottedAtUtc = _now,
                Report = new ForumReportEvidenceReportSnapshot
                {
                    Id = report.Id, PostId = report.PostId, TargetId = target, TargetType = report.TargetType,
                    BoardId = "general", Status = "resolved", HandledAtUtc = _now,
                },
                Target = new ForumReportEvidenceTargetSnapshot { TargetType = report.TargetType, TargetId = target, Body = "历史快照" },
            });
        else
            await Reports.InsertOneAsync(report);

        using var client = Client(snapshotOnly ? "moderator" : "admin");
        using var result = await client.GetAsync($"/api/mod/reports/{report.Id}/evidence");
        if (target == Missing)
        {
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            Assert.Equal("application/zip", result.Content.Headers.ContentType!.MediaType);
            return;
        }
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        if (!snapshotOnly) Assert.False(await Snapshots.Find(x => x.ReportId == report.Id).AnyAsync());
    }

    [Fact]
    public async Task FavoritesExcludeUnreleasedPostsBeforePaging()
    {
        await _db.GetCollection<ForumPostFavoriteRecord>(ForumMongoSetup.FavoritesCollectionName).InsertManyAsync(new[]
        {
            new ForumPostFavoriteRecord { Id = "hidden", PostId = Private, UserSubId = Viewer, CreatedAtUtc = _now },
            new ForumPostFavoriteRecord { Id = "ordinary", PostId = Public, UserSubId = Viewer, CreatedAtUtc = _now.AddSeconds(-1) },
        });
        using var client = Client("member");
        var page = await client.GetFromJsonAsync<ApiResult<PagedPostsDto>>("/api/forum/me/favorites?pageSize=1");
        Assert.Equal(1, page!.Data!.TotalCount);
        Assert.Equal(Public, Assert.Single(page.Data.Items).Id);
    }

    [Fact]
    public async Task MyRepliesExcludeUnreleasedParentsBeforePaging()
    {
        using var client = Client("member");
        var page = await client.GetFromJsonAsync<ApiResult<PagedRepliesDto>>("/api/forum/me/replies?pageSize=1");
        Assert.Equal(1, page!.Data!.TotalCount);
        Assert.Equal("normal-reply", Assert.Single(page.Data.Items).Id);
    }

    private ForumModerationQueueRecord QueueRow(string target, int order) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(), TargetType = target == Child ? "reply" : "post",
        TargetId = target, PostId = "", BoardId = "general", CreatedAtUtc = _now.AddSeconds(order),
    };

    [Fact]
    public async Task LegacyConfessionPlaceholderUsesItsFullIdentityNotJustThePrefix()
    {
        const string author = "private-agent";
        var placeholder = QueueRow("confession-" + author, 4);
        placeholder.AuthorSubId = author;
        placeholder.PostId = placeholder.TargetId;
        placeholder.BoardId = "综合";
        var ordinary = QueueRow("confession-unrelated", 3);
        ordinary.AuthorSubId = author;
        ordinary.PostId = ordinary.TargetId;
        ordinary.BoardId = "综合";
        await Queue.InsertManyAsync(new[] { placeholder, ordinary, QueueRow(Missing, 1) });
        using var client = Client("admin");
        var page = await client.GetFromJsonAsync<ApiResult<PagedReviewQueueDto>>("/api/mod/review-queue");
        Assert.Equal(2, page!.Data!.TotalCount);
        Assert.Equal(new[] { ordinary.TargetId, Missing }, page.Data.Items.Select(x => x.TargetId));
        using var denied = await client.PostAsync($"/api/mod/review-queue/{placeholder.Id}/approve", null);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }

    [Fact]
    public async Task QueueUsesActualTargetsWhenLegacyPostIdIsMissing()
    {
        await Queue.InsertManyAsync(new[] { QueueRow(Private, 3), QueueRow(Child, 2), QueueRow(Missing, 1) });
        using var client = Client("admin");
        var page = await client.GetFromJsonAsync<ApiResult<PagedReviewQueueDto>>("/api/mod/review-queue?pageSize=1");
        Assert.Equal(1, page!.Data!.TotalCount);
        Assert.Equal(Missing, Assert.Single(page.Data.Items).TargetId);
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    public async Task PrivateReplyCannotBeReviewedEvenWhenLegacyPostIdIsMissing(string action)
    {
        var row = QueueRow(Child, 1);
        await Queue.InsertOneAsync(row);
        using var client = Client("moderator");
        using var response = await client.PostAsync($"/api/mod/review-queue/{row.Id}/{action}", null);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("TARGET_UNAVAILABLE", (await response.Content.ReadFromJsonAsync<ApiResult>())!.Code);
        var unchanged = await Queue.Find(x => x.Id == row.Id).SingleAsync();
        Assert.Null(unchanged.InProgress);
        Assert.Equal("pending", unchanged.Status);
        Assert.False(await Audit.Find(x => x.TargetId == Child).AnyAsync());
        var reply = await _db.GetCollection<ForumReplyRecord>(ForumMongoSetup.RepliesCollectionName)
            .Find(x => x.Id == Child).SingleAsync();
        Assert.Equal("published", reply.State);
    }
}
