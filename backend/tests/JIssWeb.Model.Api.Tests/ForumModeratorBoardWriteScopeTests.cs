using System.Net;
using System.Net.Http.Headers;
using System.Text;
using JIssWeb.Common.Security;

namespace JIssWeb.Model.Api.Tests;

// Separate database: marking the tech post sticky must not change list-order fixtures.
public class ForumModeratorBoardWriteScopeTests : IClassFixture<ForumMeIntegrationFixture>
{
    private readonly ForumMeIntegrationFixture _fx;

    public ForumModeratorBoardWriteScopeTests(ForumMeIntegrationFixture fx) => _fx = fx;

    [Theory]
    [InlineData("[\"tech\"]", "me-post-a", HttpStatusCode.Forbidden)]
    [InlineData("[\"tech\"]", "me-post-tech", HttpStatusCode.OK)]
    [InlineData("[]", "me-post-a", HttpStatusCode.OK)]
    [InlineData("[]", "me-post-tech", HttpStatusCode.Forbidden)]
    [InlineData("[null]", "me-post-a", HttpStatusCode.Unauthorized)]
    public async Task Moderator_scope_precedence_applies_to_writes(string scope, string postId, HttpStatusCode status)
    {
        var token = JwtTestTokens.CreateAccessToken("user-mod", ForumRoleClaim.Moderator, forumBoardIdsJson: scope);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/mod/posts/{postId}/sticky")
        {
            Content = new StringContent("{\"isSticky\":true}", Encoding.UTF8, "application/json"),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) }
        };
        using var response = await _fx.Client.SendAsync(request);
        Assert.Equal(status, response.StatusCode);
    }
}
