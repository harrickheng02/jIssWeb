using System.Net;
using System.Text.Json;
using JIssWeb.Model.Api.Mongo;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using static JIssWeb.Model.Api.Tests.ExternalAccessFixture;

namespace JIssWeb.Model.Api.Tests;

[Collection("ExternalAccess")]
public sealed class ExternalAgentAdminTests(ExternalAccessFixture fx)
{
    private async Task<JsonElement> Row(string id)
        => (await fx.Send(Agents)).EnumerateArray().Single(x => x.GetProperty("agentUserId").GetString() == id);

    [Theory]
    [InlineData("", "admin", "human", 401)]
    [InlineData("reader", "member", "human", 403)]
    [InlineData("mod", "moderator", "human", 403)]
    [InlineData("robot", "admin", "agent", 403)]
    public async Task OnlyHumanAdminsManageKeys(string sub, string role, string type, int status)
    {
        var id = await fx.Persona();
        await fx.Send(Agents, null, (HttpStatusCode)status, sub, role, type);
        foreach (var operation in new[] { "issue", "rotate", "revoke" })
            await fx.Send($"{Agents}/{id}/{operation}", new { expectedVersion = "none" }, (HttpStatusCode)status, sub, role, type);
        Assert.False((await Row(id)).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task ListsOnlyOperationalFieldsAndReturnsSecretOnce()
    {
        var id = await fx.Persona();
        var initial = await Row(id);
        Assert.Equal("none", initial.GetProperty("version").GetString());
        var issued = await fx.Change(id);
        var key = issued.GetProperty("credential").GetString()!;
        Assert.Matches("^jag1_[A-Za-z0-9_-]{43}$", key);
        var row = await Row(id);
        Assert.Equal(issued.GetProperty("version").GetString(), row.GetProperty("version").GetString());
        Assert.True(row.GetProperty("enabled").GetBoolean());
        Assert.NotEqual("none", row.GetProperty("version").GetString());
        Assert.True(row.GetProperty("changedAtUtc").GetDateTime() > DateTime.UtcNow.AddMinutes(-2));
        Assert.Equal(new[] { "agentUserId", "changedAtUtc", "enabled", "nickname", "personaId", "state", "version" },
            row.EnumerateObject().Select(x => x.Name).Order());
        var dbRow = await fx.Db.GetCollection<BsonDocument>(AgentMongoSetup.PersonasCollectionName)
            .Find(new BsonDocument("_id", id)).FirstAsync();
        Assert.DoesNotContain(key, dbRow.ToJson());
        var digest = dbRow["ExternalAccess"]["Digest"].AsString;
        Assert.NotEmpty(digest);
        var standard = await fx.Send("/api/forum/admin/agent-personas/p-" + id);
        Assert.True(standard.GetProperty("externallyManaged").GetBoolean());
        foreach (var response in new[] { issued, row, standard })
        {
            Assert.DoesNotContain(digest, response.GetRawText());
            Assert.DoesNotContain("accessToken", response.GetRawText());
        }
        Assert.DoesNotContain(key, row.GetRawText() + standard.GetRawText());
    }

    [Fact]
    public async Task RotateRevokeAndReissueRequireCurrentRevision()
    {
        var id = await fx.Persona();
        await fx.Change(id, "rotate", "none", HttpStatusCode.Conflict);
        await fx.Change(id, "revoke", "none", HttpStatusCode.Conflict);
        var issued = await fx.Change(id);
        var v1 = issued.GetProperty("version").GetString()!;
        await fx.Change(id, "issue", v1, HttpStatusCode.Conflict);
        var rotated = await fx.Change(id, "rotate", v1);
        var v2 = rotated.GetProperty("version").GetString()!;
        Assert.NotEqual(issued.GetProperty("credential").GetString(), rotated.GetProperty("credential").GetString());
        Assert.NotEqual(v1, v2);
        await fx.Change(id, "revoke", v1, HttpStatusCode.Conflict);
        var revoked = await fx.Change(id, "revoke", v2);
        Assert.False(revoked.GetProperty("enabled").GetBoolean());
        Assert.False(revoked.TryGetProperty("credential", out var key) && key.ValueKind != JsonValueKind.Null);
        var v3 = revoked.GetProperty("version").GetString()!;
        await fx.Change(id, "issue", "none", HttpStatusCode.Conflict);
        await fx.Change(id, "rotate", v3, HttpStatusCode.Conflict);
        var reissued = await fx.Change(id, "issue", v3);
        Assert.True(reissued.GetProperty("enabled").GetBoolean());
        Assert.NotEqual(v3, reissued.GetProperty("version").GetString());
    }

    [Theory]
    [InlineData("archived")]
    [InlineData("eliminated")]
    public async Task InactivePersonasCannotReceiveCredentials(string state)
    {
        var id = await fx.Persona(state);
        await fx.Change(id, "issue", "none", HttpStatusCode.Conflict);
        fx.Issuer.Verify(x => x.MintAccessTokenAsync(id, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MissingIdentityOrVersionAndUnverifiedAgentAreRejected()
    {
        var id = await fx.Persona();
        await fx.Change(NewId(), "issue", "none", HttpStatusCode.NotFound);
        await fx.Send($"{Agents}/{id}/issue", new { }, HttpStatusCode.BadRequest);
        fx.Issuer.Setup(x => x.MintAccessTokenAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync((Services.AgentAccessToken?)null);
        await fx.Change(id, "issue", "none", HttpStatusCode.Conflict);
        Assert.False((await Row(id)).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task FailedRotationDoesNotRemoveOldKeyAndRevocationDoesNotRequireIssuer()
    {
        var id = await fx.Persona();
        var v = (await fx.Change(id)).GetProperty("version").GetString()!;
        fx.Issuer.Setup(x => x.MintAccessTokenAsync(id, It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException());
        await fx.Change(id, "rotate", v, HttpStatusCode.ServiceUnavailable);
        Assert.Equal(v, (await Row(id)).GetProperty("version").GetString());
        await fx.Change(id, "revoke", v);
    }

    [Theory]
    [InlineData("issue", "issue")]
    [InlineData("rotate", "rotate")]
    [InlineData("rotate", "revoke")]
    public async Task ConcurrentOperatorsHaveOneWinner(string first, string second)
    {
        var id = await fx.Persona();
        var version = first == "issue" ? "none" : (await fx.Change(id)).GetProperty("version").GetString()!;
        async Task<HttpStatusCode> Apply(string action)
        {
            using var request = Request($"{Agents}/{id}/{action}", new { expectedVersion = version });
            using var response = await fx.Client.SendAsync(request);
            return response.StatusCode;
        }
        var results = await Task.WhenAll(Apply(first), Apply(second));
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, results.Order());
    }
}
