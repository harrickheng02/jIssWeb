using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using JIssWeb.Common;
using JIssWeb.Common.Hosting;
using JIssWeb.Common.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace JIssWeb.User.Api.Tests;

public class ForumBoardIdsClaimTests
{
    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("[\"\"]")]
    [InlineData("[\"general\", \"  \"]")]
    [InlineData("[\"general\", null]")]
    [InlineData("[\"general\", 1]")]
    [InlineData("[true]")]
    [InlineData("[[]]")]
    public void InvalidListDoesNotYieldAPartialScope(string raw)
    {
        Assert.False(ForumBoardIdsClaimJson.TryDeserialize(raw, out var ids));
        Assert.Empty(ids);
    }

    [Fact]
    public void ValidListRetainsTrimmedIdsAndAllowsEmptyArray()
    {
        Assert.True(ForumBoardIdsClaimJson.TryDeserialize("[]", out var empty));
        Assert.Empty(empty);
        Assert.True(ForumBoardIdsClaimJson.TryDeserialize("[\" general \", \"tech\"]", out var ids));
        Assert.Equal(new[] { "general", "tech" }, ids);
    }

    [Theory]
    [InlineData("moderator")]
    [InlineData("admin")]
    [InlineData("member")]
    public async Task MissingClaimRemainsAbsent(string role)
    {
        using var response = await AuthorizeAsync(role, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<string[]>())!);
    }

    [Theory]
    [InlineData("[]", false)]
    [InlineData("[]", true)]
    [InlineData("[\"general\",\"tech\"]", false)]
    [InlineData("[\"general\",\"tech\"]", true)]
    public async Task ModeratorScopeIsOneJsonClaimForDownstreamReaders(string array, bool nativeArray)
    {
        var ids = JsonSerializer.Deserialize<string[]>(array)!;
        var literal = nativeArray ? array : JsonSerializer.Serialize(ForumBoardIdsClaimJson.Serialize(ids));
        using var response = await AuthorizeAsync("moderator", literal);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = Assert.Single((await response.Content.ReadFromJsonAsync<string[]>())!);
        Assert.True(ForumBoardIdsClaimJson.TryDeserialize(raw, out var actual));
        Assert.Equal(ids, actual);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"not-json\"")]
    [InlineData("\"[null]\"")]
    [InlineData("\"[true]\"")]
    [InlineData("null")]
    [InlineData("false")]
    [InlineData("1")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("[\"general\",false]")]
    [InlineData("[\"general\",\" \"]")]
    [InlineData("[[]]")]
    public async Task InvalidModeratorScopeUsesUnauthorizedEnvelope(string literal)
    {
        using var response = await AuthorizeAsync("moderator", literal);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ApiResult>();
        Assert.False(result!.Success);
        Assert.Equal("UNAUTHORIZED", result.Code);
    }

    [Fact]
    public async Task MissingRoleIsAcceptedForLegacyMembers()
    {
        using var response = await AuthorizeAsync(null, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"Moderator\"")]
    [InlineData("\" admin \"")]
    [InlineData("[\"moderator\"]")]
    [InlineData("[\"member\",\"admin\"]")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("false")]
    public async Task PresentRoleMustBeOneCanonicalString(string literal)
    {
        using var response = await AuthorizeAsync(JsonSerializer.Deserialize<JsonElement>(literal), null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ApiResult>();
        Assert.Equal("UNAUTHORIZED", result!.Code);
    }

    // Exercise the real JWT bearer handler in memory; no user store or listening socket.
    private static async Task<HttpResponseMessage> AuthorizeAsync(object? role, string? literal)
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "test-user",
            ["Jwt:Audience"] = "test-api",
            ["Jwt:Key"] = key
        }).Build();
        using var server = new TestServer(new WebHostBuilder()
            .ConfigureServices(services => services.AddJIssWebCoreApi(config))
            .Configure(app =>
            {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(routes => routes.MapGet("/", ctx =>
                    ctx.Response.WriteAsJsonAsync(ctx.User.FindAll(ForumBoardIdsClaim.Name).Select(c => c.Value)))
                    .RequireAuthorization());
            }));
        var payload = new Dictionary<string, object>
        {
            ["iss"] = "test-user",
            ["aud"] = "test-api",
            ["sub"] = "test-id",
            ["exp"] = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds(),
        };
        if (role is not null) payload[ForumRoleClaim.Name] = role;
        if (literal is not null)
            payload[ForumBoardIdsClaim.Name] = JsonSerializer.Deserialize<JsonElement>(literal);

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        var token = new JsonWebTokenHandler().CreateToken(JsonSerializer.Serialize(payload),
            new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.GetAsync("/");
    }
}
