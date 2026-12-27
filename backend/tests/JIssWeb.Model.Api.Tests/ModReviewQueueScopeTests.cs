using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JIssWeb.Common;
using JIssWeb.Model.Api.Controllers;
using JIssWeb.Model.Api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Tests;

public sealed class ModReviewQueueScopeTests : IClassFixture<ContentModerationIntegrationFixture>, IDisposable
{
    private const string Url = "/api/mod/review-queue";
    private readonly ContentModerationIntegrationFixture _fx;
    private readonly WebApplicationFactory<Program> _factory;

    public ModReviewQueueScopeTests(ContentModerationIntegrationFixture fx)
    {
        _fx = fx;
        _factory = fx.CreateFactory(b =>
        {
            // "general" is both the first board's id and the second board's title.
            b.UseSetting("Forum:Boards:1:Id", "tech");
            b.UseSetting("Forum:Boards:1:Title", "general");
            b.UseSetting("Forum:Boards:2:Id", "game");
            b.UseSetting("Forum:Boards:2:Title", "共享");
            b.UseSetting("Forum:Boards:3:Id", "rant");
            b.UseSetting("Forum:Boards:3:Title", "共享");
        });
    }

    public void Dispose() => _factory.Dispose();

    private HttpClient Client(string? scope, string role = "moderator")
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            JwtTestTokens.CreateAccessToken("queue-operator", role, forumBoardIdsJson: scope));
        return client;
    }

    private static ForumModerationQueueRecord Row(string token, int order = 0)
    {
        var id = ObjectId.GenerateNewId().ToString();
        return new ForumModerationQueueRecord
        {
            Id = id, TargetType = "post", TargetId = id, PostId = id, BoardId = token,
            CreatedAtUtc = DateTime.UnixEpoch.AddDays(order),
            Status = order > 0 ? ForumModerationQueueStatuses.Flagged : ForumModerationQueueStatuses.Pending,
        };
    }

    [Fact]
    public async Task ExcessiveOffsetReturnsBadRequestInsteadOfWrapping()
    {
        using var client = Client(null, role: "admin");
        var response = await client.GetAsync($"{Url}?page={int.MaxValue}&pageSize=50");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_PAGINATION", (await response.Content.ReadFromJsonAsync<ApiResult<PagedReviewQueueDto>>())!.Code);
    }

    [Fact]
    public async Task RowsWithTheSameTimestampHaveAStableDescendingIdOrder()
    {
        var rows = Enumerable.Range(0, 4).Select(_ => Row("retired-stable")).OrderBy(x => x.Id, StringComparer.Ordinal).ToList();
        await _fx.Queue().InsertManyAsync(rows);
        using var client = Client("[\"retired-stable\"]");
        var ids = new List<string>();
        for (var page = 1; page <= 2; page++)
        {
            var result = await client.GetFromJsonAsync<ApiResult<PagedReviewQueueDto>>(
                $"{Url}?page={page}&pageSize=2");
            Assert.Equal(4, result!.Data!.TotalCount);
            ids.AddRange(result.Data.Items.Select(x => x.Id));
        }
        Assert.Equal(rows.Select(x => x.Id).Reverse(), ids);
    }

    [Fact]
    public async Task ListAppliesAllMatchingBoardsBeforeCountAndPaging()
    {
        await _fx.Queue().InsertManyAsync(new[]
        {
            Row("general", 4), Row("综合", 3), Row("TECH", 2), Row("retired", 1),
        });

        async Task Check(string? scope, int count, string expected, int page = 1, string role = "moderator")
        {
            using var client = Client(scope, role);
            var result = await client.GetFromJsonAsync<ApiResult<PagedReviewQueueDto>>(
                $"{Url}?status=flagged&page={page}&pageSize=1");
            Assert.Equal(count, result!.Data!.TotalCount);
            Assert.Equal(expected, Assert.Single(result.Data.Items).BoardId);
        }

        await Check("[\"general\",\"retired\"]", 2, "综合");
        await Check("[\"general\",\"retired\"]", 2, "retired", page: 2);
        await Check("[\"tech\"]", 1, "TECH");
        await Check("[\"general\",\"tech\"]", 3, "general");
        await Check(null, 3, "general");
        await Check(null, 4, "general", role: "admin");
    }

    [Theory]
    [InlineData("approve", "[\"general\"]")]
    [InlineData("reject", "[\"tech\"]")]
    public async Task PartialScopeCannotDecideAmbiguousRowOrSeeItsHandledStatus(string action, string scope)
    {
        var row = Row("general");
        await _fx.Queue().InsertOneAsync(row);
        await _fx.Posts().InsertOneAsync(new ForumPostRecord { Id = row.PostId, State = "pending_review" });
        using var partial = Client(scope);
        using var both = Client("[\"general\",\"tech\"]");
        var url = $"{Url}/{row.Id}/{action}";

        Assert.Equal(HttpStatusCode.Forbidden, (await partial.PostAsync(url, null)).StatusCode);
        Assert.Equal("pending", (await _fx.Queue().Find(x => x.Id == row.Id).SingleAsync()).Status);
        Assert.Equal("pending_review", (await _fx.Posts().Find(x => x.Id == row.PostId).SingleAsync()).State);
        Assert.Equal(HttpStatusCode.OK, (await both.PostAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await partial.PostAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await both.PostAsync(url, null)).StatusCode);
    }

    [Theory]
    [InlineData("综合", "[\"general\"]", "moderator", HttpStatusCode.OK)]
    [InlineData("综合", "[\"综合\"]", "moderator", HttpStatusCode.Forbidden)]
    [InlineData("retired", "[\"retired\"]", "moderator", HttpStatusCode.OK)]
    [InlineData("共享", "[\"game\"]", "moderator", HttpStatusCode.Forbidden)]
    [InlineData("共享", "[\"game\",\"rant\"]", "moderator", HttpStatusCode.OK)]
    [InlineData("old+id", "[\"old+id\"]", "moderator", HttpStatusCode.OK)]
    [InlineData("olddid", "[\"old+id\"]", "moderator", HttpStatusCode.Forbidden)]
    [InlineData("TECH", "[\"general\"]", "moderator", HttpStatusCode.Forbidden)]
    [InlineData("general", null, "moderator", HttpStatusCode.OK)]
    [InlineData("general", null, "admin", HttpStatusCode.OK)]
    [InlineData("retired", null, "admin", HttpStatusCode.OK)]
    public async Task DecisionRespectsConfiguredAndHistoricalTokens(string token, string? scope, string role,
        HttpStatusCode expected)
    {
        var row = Row(token);
        await _fx.Posts().InsertOneAsync(new ForumPostRecord { Id = row.TargetId, State = "pending_review" });
        await _fx.Queue().InsertOneAsync(row);
        using var client = Client(scope, role);
        Assert.Equal(expected, (await client.PostAsync($"{Url}/{row.Id}/approve", null)).StatusCode);
    }

    [Fact]
    public async Task MissingRowStillReturnsNotFound()
    {
        using var client = Client("[\"general\"]");
        var response = await client.PostAsync($"{Url}/{ObjectId.GenerateNewId()}/approve", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task HandledRowOutsideScopeStillReturnsForbidden()
    {
        var row = Row("tech");
        row.Status = ForumModerationQueueStatuses.Rejected;
        await _fx.Queue().InsertOneAsync(row);
        using var client = Client("[\"general\"]");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"{Url}/{row.Id}/reject", null)).StatusCode);
    }
}
