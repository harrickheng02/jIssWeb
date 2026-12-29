using System.Net;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using static JIssWeb.Model.Api.Tests.ExternalAccessFixture;

namespace JIssWeb.Model.Api.Tests;

[Collection("ExternalAccess")]
public sealed class ResearchAccessTests(ExternalAccessFixture fx)
{
    private const string Account = "/api/forum/research-access";
    private const string Admin = "/api/forum/admin/research-access";
    private IMongoCollection<BsonDocument> Grants => fx.Db.GetCollection<BsonDocument>("research_access");

    private Task<JsonElement> Me(string sub) => fx.Send(Account + "/me", sub: sub, role: "member");
    private Task<JsonElement> Apply(string sub) => fx.Send(Account + "/request", new { }, sub: sub, role: "member");
    private Task<JsonElement> Decide(string requestId, string action, string status, HttpStatusCode expected = HttpStatusCode.OK)
        => fx.Send($"{Admin}/{requestId}/{action}", new { expectedStatus = status }, expected);

    [Theory]
    [InlineData("", "human", 401)]
    [InlineData("robot", "agent", 403)]
    [InlineData("robot", "AGENT", 403)]
    public async Task OnlyHumanApplicants(string sub, string type, int status)
    {
        await fx.Send(Account + "/me", null, (HttpStatusCode)status, sub, type: type);
        await fx.Send(Account + "/request", new { }, (HttpStatusCode)status, sub, type: type);
        Assert.False(await Grants.Find(new BsonDocument("_id", sub)).AnyAsync());
    }

    [Theory]
    [InlineData("", "admin", "human", 401)]
    [InlineData("member1", "member", "human", 403)]
    [InlineData("moderator1", "moderator", "human", 403)]
    [InlineData("bot", "admin", "agent", 403)]
    public async Task OnlyHumanAdministratorsCanSeeOrDecideOthers(string sub, string role, string type, int status)
    {
        var owner = NewId();
        var request = (await Apply(owner)).GetProperty("requestId").GetString();
        await fx.Send(Admin, null, (HttpStatusCode)status, sub, role, type);
        foreach (var action in new[] { "approve", "revoke" })
            await fx.Send($"{Admin}/{request}/{action}", new { expectedStatus = "pending" }, (HttpStatusCode)status, sub, role, type);
        Assert.Equal("pending", (await Me(owner)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task ClaimsOwnTheRequestAndReadsArePrivate()
    {
        var user = NewId();
        var other = NewId();
        Assert.Equal("none", (await Me(user)).GetProperty("status").GetString());
        var initial = await fx.Send(Account + "/request", new { userId = other, status = "approved" },
            sub: user, role: "member", type: "");
        Assert.Equal("pending", initial.GetProperty("status").GetString());
        var requested = initial.GetProperty("requestId").GetString()!;
        Assert.Matches("^[a-f0-9]{32}$", requested);
        Assert.Equal(initial.GetRawText(), (await Me(user)).GetRawText());
        Assert.Equal("none", (await fx.Send(Account + "/me?sub=" + user, sub: other)).GetProperty("status").GetString());
        Assert.False(await Grants.Find(new BsonDocument("_id", other)).AnyAsync());
        Assert.DoesNotContain(user, initial.GetRawText());
        var all = await fx.Send(Admin + "?status=pending&page=1&pageSize=50");
        var entry = all.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("requestId").GetString() == requested);
        Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("displayName").GetString()));
        Assert.False(entry.TryGetProperty("email", out _));
    }

    [Fact]
    public async Task RepeatedRequestsAreStableEvenWhenConcurrent()
    {
        var user = NewId();
        var all = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Apply(user)));
        var unique = Assert.Single(all.Select(x => x.GetRawText()).Distinct());
        Assert.Equal(unique, (await Me(user)).GetRawText());
        Assert.Equal(1, await Grants.CountDocumentsAsync(new BsonDocument("_id", user)));
    }

    [Fact]
    public async Task ApprovalAndWithdrawalAreExplicitAndDoNotLeakOperatorIdentity()
    {
        var user = NewId();
        Assert.Equal("none", (await fx.Send(Account + "/me", sub: user)).GetProperty("status").GetString());
        var req = (await Apply(user)).GetProperty("requestId").GetString()!;
        await Decide(req, "approve", "pending");
        var approved = await Me(user);
        Assert.Equal("approved", approved.GetProperty("status").GetString());
        Assert.Equal(approved.GetRawText(), (await Apply(user)).GetRawText());
        Assert.DoesNotContain("operator", approved.GetRawText());
        await Decide(req, "revoke", "pending", HttpStatusCode.Conflict);
        await Decide(req, "approve", "pending", HttpStatusCode.Conflict);
        await Decide(req, "revoke", "approved");
        var revoked = await Me(user);
        Assert.Equal("revoked", revoked.GetProperty("status").GetString());
        Assert.DoesNotContain("operator", revoked.GetRawText());
        var stored = await Grants.Find(new BsonDocument("_id", user)).SingleAsync();
        Assert.Equal("operator", stored["ApprovedBy"].AsString);
        Assert.Equal("operator", stored["RevokedBy"].AsString);
        Assert.True(stored["RevokedAtUtc"].ToUniversalTime() >= stored["ApprovedAtUtc"].ToUniversalTime());
    }

    [Fact]
    public async Task ReapplicationGetsNewIdentityAndOldApprovalsCannotGrantIt()
    {
        var user = NewId();
        var id = (await Apply(user)).GetProperty("requestId").GetString()!;
        await Decide(id, "revoke", "pending");
        var all = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Apply(user)));
        Assert.Single(all.Select(x => x.GetRawText()).Distinct());
        Assert.NotEqual(id, all[0].GetProperty("requestId").GetString());
        await Decide(id, "approve", "pending", HttpStatusCode.Conflict);
        Assert.Equal("pending", (await Me(user)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task CompetingDecisionsCannotBothSucceed()
    {
        var id = (await Apply(NewId())).GetProperty("requestId").GetString()!;
        async Task<HttpStatusCode> Act(string verb)
        {
            using var request = Request($"{Admin}/{id}/{verb}", new { expectedStatus = "pending" });
            using var result = await fx.Client.SendAsync(request);
            return result.StatusCode;
        }
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, (await Task.WhenAll(Act("approve"), Act("revoke"))).Order());
    }

    [Fact]
    public async Task FullApplicationReferenceIsMatchedBeforePagingAndWithinTheRequestedStatus()
    {
        var applicant = NewId();
        var id = (await Apply(applicant)).GetProperty("requestId").GetString()!;
        await Apply(NewId());
        var filtered = await fx.Send(Admin + "?pageSize=1&requestId=" + id.ToUpperInvariant());
        Assert.Equal(1, filtered.GetProperty("totalCount").GetInt32());
        Assert.Equal(id, filtered.GetProperty("items")[0].GetProperty("requestId").GetString());
        await fx.Send(Admin + "?requestId=" + id, null, HttpStatusCode.Forbidden, applicant, "member");
        await Decide(id, "approve", "pending");
        var stale = await fx.Send(Admin + "?requestId=" + id);
        Assert.Equal(0, stale.GetProperty("totalCount").GetInt32());
        Assert.Empty(stale.GetProperty("items").EnumerateArray());
        var approved = await fx.Send(Admin + "?requestId=" + id + "&status=approved");
        Assert.Equal(id, approved.GetProperty("items")[0].GetProperty("requestId").GetString());
    }

    [Fact]
    public async Task FilterAndCountBeforePagingAndReturnStableDisplayOrder()
    {
        var ids = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var request = (await Apply(NewId())).GetProperty("requestId").GetString()!;
            await Decide(request, "approve", "pending");
            ids.Add(request);
        }
        var all = await fx.Send(Admin + "?status=approved&pageSize=50");
        var rows = all.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(rows.Length, all.GetProperty("totalCount").GetInt32());
        Assert.All(rows, row => Assert.Equal("approved", row.GetProperty("status").GetString()));
        Assert.All(ids, id => Assert.Contains(rows, r => r.GetProperty("requestId").GetString() == id));
        var page = await fx.Send(Admin + "?status=approved&page=2&pageSize=1");
        Assert.Equal(rows[1].GetRawText(), page.GetProperty("items")[0].GetRawText());
        Assert.Equal(rows.Length, page.GetProperty("totalCount").GetInt32());
    }

    [Theory]
    [InlineData("?requestId=")]
    [InlineData("?requestId=partial")]
    [InlineData("?requestId=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa&requestId=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    [InlineData("?requestId=aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa")]
    [InlineData("?status=admin")]
    [InlineData("?status=")]
    [InlineData("?status=pending&status=approved")]
    [InlineData("?page=0")]
    [InlineData("?page=2147483647")]
    [InlineData("?pageSize=51")]
    public async Task RejectsInvalidLists(string query)
        => await fx.Send(Admin + query, null, HttpStatusCode.BadRequest);

    [Fact]
    public async Task InvalidDecisionInputsDoNotChangeAGrant()
    {
        var user = NewId();
        var id = (await Apply(user)).GetProperty("requestId").GetString()!;
        await Decide(id, "approve", "approved", HttpStatusCode.BadRequest);
        await Decide(id, "revoke", "revoked", HttpStatusCode.BadRequest);
        await fx.Send($"{Admin}/{id}/approve", new { }, HttpStatusCode.BadRequest);
        Assert.Equal("pending", (await Me(user)).GetProperty("status").GetString());
    }
}
