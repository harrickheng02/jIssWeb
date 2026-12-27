using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Model.Api.Controllers;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.AspNetCore.Hosting;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public sealed class ModReviewQueueAuditTests(ContentModerationIntegrationFixture fx)
    : IClassFixture<ContentModerationIntegrationFixture>
{
    [Theory]
    [InlineData("综合", "approve", "general", "综合")]
    [InlineData(" 技术 ", "reject", "tech", "技术")]
    [InlineData("TECH", "approve", "tech", "技术")]
    [InlineData("general", "reject", null, null)] // id and another board's title
    [InlineData("共享", "approve", null, null)] // two titles
    [InlineData("retired", "reject", null, null)]
    [InlineData("", "approve", null, null)]
    public async Task OnlyUniqueBoardMatchesEnterScopedAuditFeed(
        string token, string action, string? boardId, string? title)
    {
        await using var factory = fx.CreateFactory(b =>
        {
            b.UseSetting("Forum:Boards:1:Id", "tech");
            b.UseSetting("Forum:Boards:1:Title", "技术");
            b.UseSetting("Forum:Boards:2:Id", "game");
            b.UseSetting("Forum:Boards:2:Title", "general");
            b.UseSetting("Forum:Boards:3:Id", "rant");
            b.UseSetting("Forum:Boards:3:Title", "共享");
            b.UseSetting("Forum:Boards:4:Id", "qa");
            b.UseSetting("Forum:Boards:4:Title", "共享");
        });
        var row = new ForumModerationQueueRecord
        {
            Id = ObjectId.GenerateNewId().ToString(), TargetType = "reply",
            TargetId = ObjectId.GenerateNewId().ToString(), PostId = ObjectId.GenerateNewId().ToString(),
            BoardId = token, CreatedAtUtc = DateTime.UtcNow,
        };
        await fx.Posts().InsertOneAsync(new ForumPostRecord { Id = row.PostId, Board = title ?? token });
        await fx.Replies().InsertOneAsync(new ForumReplyRecord
        {
            Id = row.TargetId, PostId = row.PostId, State = "pending_review",
        });
        await fx.Queue().InsertOneAsync(row);

        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            JwtTestTokens.CreateAccessToken("audit-admin", "admin"));
        using var result = await admin.PostAsync($"/api/mod/review-queue/{row.Id}/{action}", null);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var entry = await fx.Db().GetCollection<ForumModerationAuditRecord>(ForumMongoSetup.ModerationAuditCollectionName)
            .Find(x => x.TargetId == row.TargetId).SingleAsync();
        Assert.Equal("content." + action, entry.Action);
        Assert.Equal(row.PostId, entry.Metadata!["postId"]);
        if (boardId is null)
        {
            Assert.False(entry.Metadata.ContainsKey("boardId"));
            Assert.False(entry.Metadata.ContainsKey("board"));
            if (token.Length > 0) Assert.Equal(token, entry.Metadata["queueBoard"]);
        }
        else
        {
            Assert.Equal(boardId, entry.Metadata["boardId"]);
            Assert.Equal(title, entry.Metadata["board"]);
        }

        const string feed = "/api/mod/audit/feed";
        var all = await admin.GetFromJsonAsync<ApiResult<PagedAuditFeedDto>>(feed);
        var item = Assert.Single(all!.Data!.Items, x => x.Id == entry.Id);
        Assert.Equal(boardId ?? "", item.BoardId);
        Assert.Equal(title ?? "未知", item.BoardLabel);

        using var moderator = factory.CreateClient();
        moderator.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            JwtTestTokens.CreateAccessToken("audit-mod", "moderator", new[] { "general", "tech", "retired", "共享" }));
        var scoped = await moderator.GetFromJsonAsync<ApiResult<PagedAuditFeedDto>>(feed);
        Assert.Equal(boardId is not null, scoped!.Data!.Items.Any(x => x.Id == entry.Id));
    }
}
