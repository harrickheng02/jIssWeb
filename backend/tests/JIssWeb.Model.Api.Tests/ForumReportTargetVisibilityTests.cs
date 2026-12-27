using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JIssWeb.Common;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public sealed class ForumReportTargetVisibilityTests(ContentModerationIntegrationFixture fx)
    : IClassFixture<ContentModerationIntegrationFixture>
{
    [Theory]
    [InlineData("deleted", null, "member", false)]
    [InlineData("deleted", null, "post-author", false)]
    [InlineData("published", "deleted", "member", false)]
    [InlineData("published", "deleted", "admin", false)]
    [InlineData("deleted", "published", "member", false)]
    [InlineData("draft", null, "member", false)]
    [InlineData("draft", null, "admin", false)]
    [InlineData("draft", "published", "member", false)]
    [InlineData("draft", null, "post-author", true)]
    [InlineData("deleted", "published", "admin", false)]
    [InlineData("pending_review", null, "member", true)]
    [InlineData("pending_review", null, "outside", true)]
    [InlineData("pending_review", "published", "member", true)]
    [InlineData("published", "pending_review", "member", true)]
    [InlineData("published", "pending_review", "outside", true)]
    [InlineData("published", null, "member", true)]
    [InlineData("published", "published", "member", true)]
    [InlineData("pending_review", null, "post-author", true)]
    [InlineData("pending_review", null, "mod-user", true)]
    [InlineData("published", "pending_review", "reply-author", true)]
    [InlineData("published", "pending_review", "mod-user", true)]
    public async Task Report_rejects_unavailable_targets_but_accepts_known_pending_ids(
        string postState, string? replyState, string reporter, bool allowed)
    {
        var postId = ObjectId.GenerateNewId().ToString();
        var targetId = postId;
        await fx.Posts().InsertOneAsync(new ForumPostRecord
        {
            Id = postId, Board = "综合", Title = "主题", Body = "正文",
            State = postState, AuthorSubId = "post-author", CreatedAtUtc = DateTime.UtcNow,
            DeletedBySub = postState == "deleted" ? "post-author" : null,
        });
        if (replyState is not null)
        {
            targetId = ObjectId.GenerateNewId().ToString();
            await fx.Replies().InsertOneAsync(new ForumReplyRecord
            {
                Id = targetId, PostId = postId, Body = "回复", State = replyState,
                AuthorSubId = "reply-author", CreatedAtUtc = DateTime.UtcNow,
                DeletedBySub = replyState == "deleted" ? "reply-author" : null,
            });
        }

        var token = reporter switch
        {
            "outside" => JwtTestTokens.CreateAccessToken(reporter, ForumRoleClaim.Moderator, forumBoardIdsJson: "[\"tech\"]"),
            "mod-user" => JwtTestTokens.CreateAccessToken(reporter, ForumRoleClaim.Moderator),
            "admin" => JwtTestTokens.CreateAccessToken(reporter, ForumRoleClaim.Admin),
            _ => JwtTestTokens.CreateAccessToken(reporter),
        };
        var targetType = replyState is null ? "post" : "reply";
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/forum/reports")
        {
            Content = JsonContent.Create(new { targetType, targetId }),
        };
        request.Headers.Authorization = new("Bearer", token);
        using var response = await fx.Client.SendAsync(request);
        var reports = fx.Db().GetCollection<ForumReportRecord>(ForumMongoSetup.ReportsCollectionName);
        var stored = await reports.Find(r => r.PostId == postId).ToListAsync();
        if (allowed)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var report = Assert.Single(stored);
            using var receipt = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var field = Assert.Single(receipt.RootElement.GetProperty("data").EnumerateObject());
            Assert.Equal("id", field.Name);
            Assert.Equal(report.Id, field.Value.GetString());
            Assert.Equal(targetId, report.TargetId);
            Assert.Equal(reporter, report.ReporterSub);
        }
        else
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("NOT_FOUND", (await response.Content.ReadFromJsonAsync<ApiResult>())!.Code);
            Assert.Empty(stored);
        }
    }
}
