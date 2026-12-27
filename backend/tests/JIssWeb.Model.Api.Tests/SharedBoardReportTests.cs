using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Controllers;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Options;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public sealed class SharedBoardReportTests(ContentModerationIntegrationFixture fx)
    : IClassFixture<ContentModerationIntegrationFixture>
{
    private const string SharedTitle = "共同讨论";
    private const string Reporter = "shared-reporter";
    private const string Admin = "shared-admin";

    private WebApplicationFactory<Program> SharedFactory() => fx.CreateFactory(builder =>
        builder.ConfigureTestServices(services => services.PostConfigure<ForumBoardsOptions>(options =>
            options.Boards = new()
            {
                new() { Id = "general", Title = SharedTitle },
                new() { Id = "tech", Title = SharedTitle },
            })));

    private IMongoCollection<ForumReportRecord> Reports =>
        fx.Db().GetCollection<ForumReportRecord>(ForumMongoSetup.ReportsCollectionName);

    private async Task<ForumReportRecord> SeedTarget(string type, string title)
    {
        var postId = ObjectId.GenerateNewId().ToString();
        await fx.Posts().InsertOneAsync(new ForumPostRecord
        {
            Id = postId, Board = title, Title = "公开帖", Body = "公开内容",
            State = "published", AuthorSubId = "post-author", CreatedAtUtc = DateTime.UtcNow,
        });
        var targetId = postId;
        if (type == "reply")
        {
            targetId = ObjectId.GenerateNewId().ToString();
            await fx.Replies().InsertOneAsync(new ForumReplyRecord
            {
                Id = targetId, PostId = postId, Body = "公开回复", State = "published",
                AuthorSubId = "reply-author", CreatedAtUtc = DateTime.UtcNow,
            });
        }
        return new ForumReportRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), BoardId = "", BoardTitle = title,
            TargetType = type, TargetId = targetId, PostId = postId, ReporterSub = Reporter,
            CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow,
        };
    }

    private static async Task<PagedForumReportsDto> Pending(HttpClient client)
    {
        var result = await client.GetFromJsonAsync<ApiResult<PagedForumReportsDto>>("/api/mod/reports?status=pending");
        Assert.True(result!.Success);
        return Assert.IsType<PagedForumReportsDto>(result.Data);
    }

    [Theory]
    [InlineData("post")]
    [InlineData("reply")]
    public async Task Member_can_report_published_content_without_guessing_a_shared_board_id(string type)
    {
        await using var factory = SharedFactory();
        using var client = factory.CreateClient();
        var target = await SeedTarget(type, SharedTitle);
        client.DefaultRequestHeaders.Authorization = new("Bearer", JwtTestTokens.CreateAccessToken(Reporter));

        using var created = await client.PostAsJsonAsync("/api/forum/reports", new { target.TargetType, target.TargetId });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var result = await created.Content.ReadFromJsonAsync<ApiResult<ForumReportCreatedDto>>();
        Assert.True(result!.Success);
        var id = result.Data!.Id;
        var stored = await Reports.Find(r => r.Id == id).SingleAsync();
        Assert.Equal("", stored.BoardId);
        Assert.Equal(SharedTitle, stored.BoardTitle);
        Assert.Equal(target.PostId, stored.PostId);
        Assert.Equal(target.TargetId, stored.TargetId);
        Assert.Equal(type, stored.TargetType);
        Assert.Equal(Reporter, stored.ReporterSub);
        Assert.Equal(ForumReportStatuses.Pending, stored.Status);
    }

    [Theory]
    [InlineData("post")]
    [InlineData("reply")]
    public async Task A_completely_unknown_board_title_remains_not_found(string type)
    {
        await using var factory = SharedFactory();
        using var client = factory.CreateClient();
        var target = await SeedTarget(type, "未配置的旧名称");
        client.DefaultRequestHeaders.Authorization = new("Bearer", JwtTestTokens.CreateAccessToken(Reporter));
        using var response = await client.PostAsJsonAsync("/api/forum/reports", new { target.TargetType, target.TargetId });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", (await response.Content.ReadFromJsonAsync<ApiResult>())!.Code);
        Assert.False(await Reports.Find(r => r.PostId == target.PostId).AnyAsync());
    }

    [Theory]
    [InlineData("post")]
    [InlineData("reply")]
    public async Task Only_admin_can_handle_a_report_without_a_stable_board_id(string type)
    {
        await using var factory = SharedFactory();
        using var client = factory.CreateClient();
        // 直接预置无编号举报，独立验证历史工单的权限，不依赖会员提交入口。
        var report = await SeedTarget(type, SharedTitle);
        await Reports.InsertOneAsync(report);
        var path = "/api/mod/reports/" + report.Id;
        var deletePath = type == "post" ? "/api/mod/posts/" + report.PostId : "/api/mod/replies/" + report.TargetId;

        foreach (var scope in new[] { "[\"general\"]", "[\"tech\"]", "[\"general\",\"tech\"]", "[]", null })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                JwtTestTokens.CreateAccessToken("shared-moderator", ForumRoleClaim.Moderator, forumBoardIdsJson: scope));
            var page = await Pending(client);
            Assert.Empty(page.Items);
            Assert.Equal(0, page.TotalCount);
            using var acknowledge = await client.PostAsync(path + "/acknowledge", null);
            Assert.Equal(HttpStatusCode.Forbidden, acknowledge.StatusCode);
            using var close = await client.PatchAsJsonAsync(path, new { status = "resolved" });
            Assert.Equal(HttpStatusCode.Forbidden, close.StatusCode);
            using var sanction = await client.PostAsJsonAsync(path + "/sanctions", new { type = "warning", reason = "测试" });
            Assert.Equal(HttpStatusCode.Forbidden, sanction.StatusCode);
            using var delete = new HttpRequestMessage(HttpMethod.Delete, deletePath)
            {
                Content = JsonContent.Create(new { reportId = report.Id }),
            };
            using var deletion = await client.SendAsync(delete);
            Assert.Equal(HttpStatusCode.Forbidden, deletion.StatusCode);
            using var evidence = await client.GetAsync(path + "/evidence");
            Assert.Equal(HttpStatusCode.Forbidden, evidence.StatusCode);
        }

        var pending = await Reports.Find(r => r.Id == report.Id).SingleAsync();
        Assert.Equal(ForumReportStatuses.Pending, pending.Status);
        Assert.Null(pending.AcknowledgedAtUtc);
        Assert.Null(pending.HandledAtUtc);
        Assert.Equal("published", (await fx.Posts().Find(p => p.Id == report.PostId).SingleAsync()).State);
        if (type == "reply")
            Assert.Equal("published", (await fx.Replies().Find(r => r.Id == report.TargetId).SingleAsync()).State);

        client.DefaultRequestHeaders.Authorization = new("Bearer", JwtTestTokens.CreateAccessToken(Admin, ForumRoleClaim.Admin));
        var item = Assert.Single((await Pending(client)).Items, row => row.Id == report.Id);
        Assert.Equal("", item.BoardId);
        Assert.Equal(SharedTitle, item.BoardTitle);
        using var accepted = await client.PostAsync(path + "/acknowledge", null);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        using var resolved = await client.PatchAsJsonAsync(path, new { status = "resolved" });
        Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
        var closed = await Reports.Find(r => r.Id == report.Id).SingleAsync();
        Assert.Equal(ForumReportStatuses.Resolved, closed.Status);
        Assert.Equal(Admin, closed.AcknowledgedBySub);
        Assert.Equal(Admin, closed.HandledBySub);
    }
}
