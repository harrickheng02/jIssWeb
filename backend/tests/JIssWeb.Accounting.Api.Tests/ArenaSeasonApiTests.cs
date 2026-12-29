using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using JIssWeb.Accounting.Api.Controllers;
using JIssWeb.Accounting.Api.Models;
using JIssWeb.Accounting.Api.Mongo;
using JIssWeb.Common.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Driver;
using Xunit;

namespace JIssWeb.Accounting.Api.Tests;

[Collection("Accounting")]
public sealed class ArenaSeasonApiTests(AccountingIntegrationFixture fx)
{
    private const string Route = "/api/accounting/points/seasons";
    private const string Key = "isolated-season-test-signing-key-for-jissweb";
    private const string Player = "private-player";

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2028, 5, 12, 12, 30, 0, TimeSpan.Zero);
    }

    private WebApplicationFactory<PointsController> CreateApp() =>
        new WebApplicationFactory<PointsController>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Mongo:ConnectionString", fx.ConnectionString);
            builder.UseSetting("Mongo:DatabaseName", fx.DatabaseName);
            builder.UseSetting("Jwt:Issuer", "season-tests");
            builder.UseSetting("Jwt:Audience", "season-tests");
            builder.UseSetting("Jwt:Key", Key);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.AddSingleton<TimeProvider>(new Clock());
            });
        });

    private static void Login(HttpClient client, string sub = Player, string role = ForumRoleClaim.Member)
    {
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key));
        var token = new JwtSecurityToken("season-tests", "season-tests",
            [new Claim("sub", sub), new Claim(ForumRoleClaim.Name, role)],
            expires: DateTime.UtcNow.AddHours(1), signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
    }

    private static UserPointsTransactionRecord Post(DateTime time, int delta, string user = Player, string? type = null) =>
        new()
        {
            UserId = user, Delta = delta, OccurredAtUtc = time, BalanceAfter = 79402, TxId = "internal-" + Guid.NewGuid(),
            Type = type ?? (delta > 0 ? ArenaSourceEventType.Hit : ArenaSourceEventType.Miss),
        };

    private Task Seed(params UserPointsTransactionRecord[] tx) =>
        fx.GetDatabase().GetCollection<UserPointsTransactionRecord>(AccountingMongoSetup.TransactionsCollectionName)
            .InsertManyAsync(tx);

    private static async Task<JsonElement> Read(HttpClient client, string? period = null)
    {
        using var response = await client.GetAsync(Route + (period is null ? "" : "?period=" + period));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("success").GetBoolean());
        var data = body.GetProperty("data");
        var json = data.GetRawText();
        foreach (var forbidden in new[] { Player, "rival-", "internal-", "79402", "userId", "target", "eventId", "balance", "txId", "nickname" })
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
        return data;
    }

    private static long Number(JsonElement json, string field) => json.GetProperty(field).GetInt64();

    [Fact]
    public async Task Login_and_unambiguous_past_or_current_period_required_even_for_admin()
    {
        await fx.ClearAsync();
        await using var app = CreateApp();
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Route)).StatusCode);
        Login(client, role: ForumRoleClaim.Admin);
        foreach (var query in new[]
        {
            "period=", "period=2028-5", "period=0000-01", "period=2027-13", "period=2027-Q5", "period=2027-q1",
            "period=2028-06", "period=2028-Q3", "period=9999-Q4", "period=2028-04%20", "period=2028-04&period=month",
            "userId=somebody", "period=quarter&userId=somebody",
        })
        {
            using var response = await client.GetAsync(Route + "?" + query);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{query}: {response.StatusCode}");
            Assert.Equal("INVALID_SEASON", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
        var empty = await Read(client);
        Assert.Equal(new Clock().GetUtcNow().UtcDateTime, empty.GetProperty("asOfUtc").GetDateTime());
        Assert.Equal("2028-05", empty.GetProperty("period").GetString());
        Assert.Equal("2028-Q2", empty.GetProperty("currentQuarter").GetString());
        Assert.Equal("open", empty.GetProperty("status").GetString());
        Assert.Equal(0, Number(empty, "participants"));
        Assert.Empty(empty.GetProperty("leaders").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("mine").ValueKind);
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("nextPeriod").ValueKind);
        Assert.Equal("2028-04", empty.GetProperty("previousPeriod").GetString());
        Assert.Equal("2027-Q4", (await Read(client, "2028-Q1")).GetProperty("previousPeriod").GetString());
        Assert.Equal("2028-01", (await Read(client, "2027-12")).GetProperty("nextPeriod").GetString());
    }

    [Fact]
    public async Task Utc_boundaries_actual_bounty_and_penalty_exclude_spending_grants_and_future_rows()
    {
        await fx.ClearAsync();
        var jan = new DateTime(2028, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var april = jan.AddMonths(3);
        await Seed(
            Post(jan.AddMilliseconds(-1), 65), Post(jan, 70), Post(jan, -30, type: "skill_purchase:behavior_scan"),
            Post(jan, 15, type: "warmup_pack"), Post(jan.AddMonths(1), -4, type: "monthly_decay"),
            Post(jan.AddMonths(2).AddMilliseconds(-1), 0), Post(april.AddMilliseconds(-1), -2),
            Post(april, 50), Post(april.AddMonths(1), 90), Post(april.AddMonths(1).AddDays(24), 60),
            Post(april, -50, type: "accusation_hit"), Post(april, 10, type: "accusation_miss"),
            Post(april, 0, "rival-zero"), Post(april, 50, ""), Post(april, 10, "rival-gift", "warmup_pack"));

        await using var app = CreateApp();
        using var client = app.CreateClient();
        Login(client);
        var quarter = await Read(client, "2028-Q1");
        Assert.Equal(jan, quarter.GetProperty("startAtUtc").GetDateTime());
        Assert.Equal(april, quarter.GetProperty("endAtUtc").GetDateTime());
        var mine = quarter.GetProperty("mine");
        Assert.Equal(68, Number(mine, "score"));
        Assert.Equal(70, Number(mine, "earned"));
        Assert.Equal(2, Number(mine, "deducted"));
        Assert.Equal(1, Number(mine, "hits"));
        Assert.Equal(1, Number(mine, "penalties"));
        var months = quarter.GetProperty("months").EnumerateArray().ToArray();
        Assert.Equal(new[] { "2028-01", "2028-02", "2028-03" }, months.Select(m => m.GetProperty("period").GetString()));
        Assert.Equal(new long[] { 70, 0, -2 }, months.Select(m => Number(m, "score")));
        Assert.Equal(jan.AddMonths(2), (await Read(client, "2028-02")).GetProperty("endAtUtc").GetDateTime());
        var current = await Read(client, "quarter");
        Assert.Equal("2028-Q2", current.GetProperty("period").GetString());
        Assert.Equal(1, Number(current, "participants"));
        Assert.Equal(140, Number(current.GetProperty("mine"), "score"));
        Assert.Equal(2, current.GetProperty("months").GetArrayLength());
        var month = await Read(client, "month");
        Assert.Equal(90, Number(month.GetProperty("mine"), "score"));
        Assert.Empty(month.GetProperty("months").EnumerateArray());
        Assert.Equal("closed", (await Read(client, "2028-04")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Ties_are_anonymous_and_net_zero_and_negative_scores_still_rank()
    {
        await fx.ClearAsync();
        var time = new DateTime(2028, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        await Seed(Post(time, 100, "rival-a"), Post(time, 100, "rival-b"), Post(time, 5), Post(time, -5),
            Post(time, -3, "rival-negative"), Post(time, 15, "rival-c", "warmup_pack"));
        await using var app = CreateApp();
        using var client = app.CreateClient();
        Login(client);
        var result = await Read(client);
        Assert.Equal(4, Number(result, "participants"));
        var groups = result.GetProperty("leaders").EnumerateArray().ToArray();
        Assert.Equal(new long[] { 1, 3, 4 }, groups.Select(g => Number(g, "rank")));
        Assert.Equal(new long[] { 2, 1, 1 }, groups.Select(g => Number(g, "players")));
        Assert.Equal(new long[] { 100, 0, -3 }, groups.Select(g => Number(g, "score")));
        Assert.All(groups, g => Assert.Equal(3, g.EnumerateObject().Count()));
        Assert.Equal(3, Number(result.GetProperty("mine"), "rank"));
        Login(client, "rival-c", ForumRoleClaim.Admin);
        var other = await Read(client);
        Assert.Equal(JsonValueKind.Null, other.GetProperty("mine").ValueKind);
        Assert.Equal(result.GetProperty("leaders").GetRawText(), other.GetProperty("leaders").GetRawText());
        Assert.All((await Read(client, "quarter")).GetProperty("months").EnumerateArray(), row => Assert.Equal(0, Number(row, "score")));
    }

    [Fact]
    public async Task Personal_rank_survives_the_top_ten_limit_and_large_score_sums()
    {
        await fx.ClearAsync();
        var time = new DateTime(2028, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        await Seed(Enumerable.Range(1, 170).Select(i => Post(time, i, "rival-" + i)).ToArray());
        await Seed(Post(time, -1), Post(time, int.MaxValue, "rival-rich"), Post(time, 8, "rival-rich"));
        await using var app = CreateApp();
        using var client = app.CreateClient();
        Login(client);
        var result = await Read(client);
        Assert.Equal(172, Number(result, "participants"));
        Assert.Equal(172, Number(result.GetProperty("mine"), "rank"));
        var groups = result.GetProperty("leaders");
        Assert.Equal(10, groups.GetArrayLength());
        Assert.Equal(8L + int.MaxValue, Number(groups[0], "score"));
        Assert.Equal(162, Number(groups[9], "score"));
    }
}
