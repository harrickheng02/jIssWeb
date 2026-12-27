using System.Security.Claims;
using JIssWeb.Common.Options;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Options;
using JIssWeb.Model.Api.Services;

namespace JIssWeb.Model.Api.Tests;

public sealed class ForumModerationAccessServiceTests
{
    private const string Subject = "mod-1";

    private static ForumModerationAccessService Create(params string[] roster)
    {
        var moderation = new ForumModerationOptions();
        if (roster.Length > 0)
            moderation.Moderators.Add(new ForumModeratorEntry { Sub = Subject, BoardIds = roster.ToList() });
        var boards = new ForumBoardsOptions
        {
            Boards =
            {
                new ForumBoardEntry { Id = "general", Title = "综合" },
                new ForumBoardEntry { Id = "tech", Title = "技术" },
            },
        };
        return new ForumModerationAccessService(
            Microsoft.Extensions.Options.Options.Create(moderation),
            Microsoft.Extensions.Options.Options.Create(boards));
    }

    private static ClaimsPrincipal Principal(string? scope = null, string? role = ForumRoleClaim.Moderator,
        string sub = Subject, bool authenticated = true)
    {
        var identity = new ClaimsIdentity(authenticated ? "test" : null);
        identity.AddClaim(new Claim("sub", sub));
        if (role is not null) identity.AddClaim(new Claim(ForumRoleClaim.Name, role));
        if (scope is not null) identity.AddClaim(new Claim(ForumBoardIdsClaim.Name, scope));
        return new ClaimsPrincipal(identity);
    }

    [Theory]
    [InlineData("[\"general\"]", false)]
    [InlineData("[\"tech\"]", false)]
    [InlineData("[\"general\",\"tech\"]", true)]
    public void SharedBoardTitleRequiresEveryMatchingBoardAndHasNoCanonicalId(string scope, bool allowed)
    {
        var boards = new ForumBoardsOptions
        {
            Boards =
            {
                new ForumBoardEntry { Id = "general", Title = "相同名称" },
                new ForumBoardEntry { Id = "tech", Title = "相同名称 " },
            },
        };
        var access = new ForumModerationAccessService(
            Microsoft.Extensions.Options.Options.Create(new ForumModerationOptions()),
            Microsoft.Extensions.Options.Options.Create(boards));
        var actor = Principal(scope);
        var post = new ForumPostRecord { Board = " 相同名称" };
        Assert.Equal(allowed, access.CanModeratePostAsModerator(actor, Subject, post));
        Assert.Equal(allowed, access.CanModerateBoardTitleAsModerator(actor, Subject, post.Board));
        Assert.Null(ForumBoardIdLookup.ResolveBoardIdFromTitle(boards, post.Board));
    }

    [Fact]
    public void ExplicitScopeWinsOverRosterForFeedAuditAndPosts()
    {
        var access = Create("general", "tech");
        var user = Principal("[\" tech \",\"TECH\"]");
        Assert.Equal(new[] { "tech" }, access.GetModeratorBoardIdScope(user, Subject));
        Assert.True(access.CanModerateBoardIdAsModerator(user, Subject, " TECH "));
        Assert.True(access.CanModerateBoardTitleAsModerator(user, Subject, "技术"));
        Assert.True(access.CanModeratePostAsModerator(user, Subject, new ForumPostRecord { Board = "技术" }));
        Assert.False(access.CanModerateBoardIdAsModerator(user, Subject, "general"));
        Assert.False(access.CanModerateBoardTitleAsModerator(user, Subject, "综合"));
        Assert.False(access.CanModeratePostAsModerator(user, Subject, new ForumPostRecord { Board = "综合" }));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("[]")]
    public void MissingOrEmptyScopeUsesRosterThenAllConfiguredBoards(string? scope)
    {
        var user = Principal(scope);
        Assert.Equal(new[] { "tech" }, Create(" tech ", "TECH").GetModeratorBoardIdScope(user, Subject));
        Assert.Equal(new[] { "general", "tech" }, Create().GetModeratorBoardIdScope(user, Subject));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[\"tech\",42]")]
    public void InvalidScopeCannotFallBackToRosterOrAllBoards(string scope)
    {
        var user = Principal(scope);
        Assert.Null(Create("general").GetModeratorBoardIdScope(user, Subject));
        Assert.Null(Create().GetModeratorBoardIdScope(user, Subject));
    }

    [Fact]
    public void MalformedRosterIsNotAnUnscopedModerator()
    {
        Assert.Null(Create(" ").GetModeratorBoardIdScope(Principal("[]"), Subject));
    }

    [Fact]
    public void MultipleScopeClaimsAreNotAnEmptyScope()
    {
        var user = Principal("[]");
        ((ClaimsIdentity)user.Identity!).AddClaim(new Claim(ForumBoardIdsClaim.Name, "[\"tech\"]"));
        Assert.Null(Create("general").GetModeratorBoardIdScope(user, Subject));
    }

    [Fact]
    public void HistoricalIdRemainsScopedAndCannotActAsAnotherConfiguredBoardsTitle()
    {
        var access = Create("general");
        var user = Principal("[\"retired\",\"综合\"]");
        Assert.True(access.CanModerateBoardIdAsModerator(user, Subject, "retired"));
        Assert.False(access.CanModerateBoardIdAsModerator(user, Subject, "general"));
        Assert.False(access.CanModerateBoardTitleAsModerator(user, Subject, "综合"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ForumRoleClaim.Member)]
    [InlineData(ForumRoleClaim.Admin)]
    [InlineData("unknown")]
    public void RosterDoesNotGrantModeratorScopeToOtherRoles(string? role)
    {
        Assert.Null(Create("tech").GetModeratorBoardIdScope(Principal(role: role), Subject));
    }

    [Fact]
    public void RosterRequiresAnAuthenticatedMatchingSubject()
    {
        var access = Create("tech");
        var conflicting = Principal();
        ((ClaimsIdentity)conflicting.Identity!).AddClaim(new Claim("userId", "different"));
        Assert.Null(access.GetModeratorBoardIdScope(conflicting, Subject));
        Assert.Null(access.GetModeratorBoardIdScope(null, Subject));
        Assert.Null(access.GetModeratorBoardIdScope(Principal(authenticated: false), Subject));
        Assert.Null(access.GetModeratorBoardIdScope(Principal(sub: "MOD-1"), Subject));
        Assert.Null(access.GetModeratorBoardIdScope(Principal("[\"tech\"]"), ""));
    }
}
