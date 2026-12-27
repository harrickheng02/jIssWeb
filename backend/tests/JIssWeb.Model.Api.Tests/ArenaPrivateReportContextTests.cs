using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;

namespace JIssWeb.Model.Api.Tests;

public sealed class ArenaPrivateReportContextTests : IClassFixture<ContentModerationIntegrationFixture>, IDisposable
{
    private readonly ContentModerationIntegrationFixture _fx;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Mock<IUserSanctionClient> _sanctions = new();
    private readonly string _actor = NewId();
    private readonly string _author = NewId();

    public ArenaPrivateReportContextTests(ContentModerationIntegrationFixture fx)
    {
        _fx = fx;
        _sanctions.Setup(s => s.CreateSanctionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserSanctionCreatedResult { Type = "warning", SanctionId = NewId() });
        _factory = fx.CreateFactory(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IUserSanctionClient>();
            services.AddSingleton(_sanctions.Object);
        }));
    }

    public void Dispose() => _factory.Dispose();

    private HttpClient Client(bool admin)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            admin ? JwtTestTokens.CreateAccessToken(_actor, "admin")
                : JwtTestTokens.CreateAccessToken(_actor, "moderator", new[] { "general" }));
        return client;
    }

    [Theory]
    [InlineData("post", "arena_pending", true)]
    [InlineData("post", "arena_pending", false)]
    [InlineData("reply", "arena_pending", true)]
    [InlineData("reply", "arena_pending", false)]
    [InlineData("post", "purged", true)]
    [InlineData("reply", "purged", false)]
    [InlineData("post", "published", true)]
    [InlineData("reply", "published", false)]
    public async Task SanctionsDistinguishPrivateReportsFromPurgedTargets(string kind, string state, bool viaReport)
    {
        var report = await SeedReportAsync(kind, state);
        using var client = Client(admin: !viaReport);
        var url = viaReport ? $"/api/mod/reports/{report.Id}/sanctions" : $"/api/mod/users/{_author}/sanctions";
        using var response = await client.PostAsJsonAsync(url,
            new { type = "warning", reason = "合成测试", reportId = report.Id });
        var body = await response.Content.ReadFromJsonAsync<ApiResult>();
        var auditCount = await AuditCountAsync();
        var notified = await _fx.Db().GetCollection<InAppNotificationRecord>(ForumMongoSetup.NotificationsCollectionName)
            .Find(x => x.RecipientSubId == _author).AnyAsync();
        if (state == "published")
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Single(_sanctions.Invocations);
            Assert.Equal(1L, auditCount);
            Assert.True(notified);
            return;
        }

        var expectedCode = state == "purged" ? "INVALID_REPORT_TARGET" : "INVALID_REPORT_ID";
        Assert.Equal((HttpStatusCode.BadRequest, expectedCode, 0, 0L, false),
            (response.StatusCode, body!.Code, _sanctions.Invocations.Count, auditCount, notified));
    }

    [Theory]
    [InlineData("post", false)]
    [InlineData("post", true)]
    [InlineData("reply", false)]
    [InlineData("reply", true)]
    public async Task PublicDeleteCannotUseAPrivateReportOfTheOtherTargetType(string kind, bool admin)
    {
        var ordinary = await SeedReportAsync(kind, "published");
        var hidden = await SeedReportAsync(kind == "post" ? "reply" : "post", "arena_pending");
        using var client = Client(admin);
        var path = kind == "post" ? "posts" : "replies";
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/mod/{path}/{ordinary.TargetId}")
        {
            Content = JsonContent.Create(new { reportId = hidden.Id, reason = "合成测试" }),
        };
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadFromJsonAsync<ApiResult>();
        var post = await _fx.Posts().Find(x => x.Id == ordinary.PostId).SingleAsync();
        var state = kind == "post" ? post.State
            : (await _fx.Replies().Find(x => x.Id == ordinary.TargetId).SingleAsync()).State;
        Assert.Equal((HttpStatusCode.BadRequest, "INVALID_REPORT_ID", "published", 0L),
            (response.StatusCode, body!.Code, state, await AuditCountAsync()));
        Assert.Equal(kind == "reply" ? 1 : 0, post.CommentCount);
        Assert.Empty(_sanctions.Invocations);
    }

    private static string NewId() => ObjectId.GenerateNewId().ToString();

    private Task<long> AuditCountAsync() =>
        _fx.Db().GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName)
            .CountDocumentsAsync(x => x.OperatorSub == _actor);

    private async Task<ForumReportRecord> SeedReportAsync(string kind, string state)
    {
        var postId = NewId();
        var report = new ForumReportRecord
        {
            Id = NewId(), TargetType = kind, TargetId = kind == "post" ? postId : NewId(),
            PostId = postId, BoardId = "general", BoardTitle = "综合", ReporterSub = "reporter",
            CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow,
        };
        if (state != "purged")
        {
            await _fx.Posts().InsertOneAsync(new ForumPostRecord
            {
                Id = postId, AuthorSubId = _author, State = state, Board = report.BoardTitle,
                CommentCount = kind == "reply" ? 1 : 0, CreatedAtUtc = DateTime.UtcNow,
            });
            if (kind == "reply")
                await _fx.Replies().InsertOneAsync(new ForumReplyRecord
                {
                    Id = report.TargetId, PostId = postId, State = "published", AuthorSubId = _author,
                });
        }
        await _fx.Db().GetCollection<ForumReportRecord>(ForumMongoSetup.ReportsCollectionName).InsertOneAsync(report);
        return report;
    }
}
