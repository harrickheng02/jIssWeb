using System.Linq;
using System.Security.Claims;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Options;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Options;
using Microsoft.Extensions.Options;

namespace JIssWeb.Model.Api.Services;

public sealed class ForumModerationAccessService
{
    private readonly IOptions<ForumModerationOptions> _moderation;
    private readonly IOptions<ForumBoardsOptions> _boards;

    public ForumModerationAccessService(
        IOptions<ForumModerationOptions> moderation,
        IOptions<ForumBoardsOptions> boards)
    {
        _moderation = moderation;
        _boards = boards;
    }

    internal bool CanModerateThread(ClaimsPrincipal user, string? sub, ForumPostRecord post)
    {
        if (string.IsNullOrWhiteSpace(sub)) return false;
        return user.GetForumPrincipalRole() switch
        {
            ForumPrincipalRole.Admin => true,
            ForumPrincipalRole.Moderator => CanModeratePostAsModerator(user, sub, post),
            _ => false,
        };
    }

    public bool CanModeratePostAsModerator(ClaimsPrincipal? user, string moderatorSub, ForumPostRecord post)
    {
        if (string.IsNullOrWhiteSpace(moderatorSub) || post is null) return false;

        var boardIds = ResolveModeratorBoardIds(user, moderatorSub);
        if (boardIds is null) return false;

        return PostBoardInModeratorScope(boardIds, post);
    }

    /// <summary>
    /// When the post document is gone, scope checks can use the persisted board label (e.g. from audit metadata) with the same rules as <see cref="CanModeratePostAsModerator"/>.
    /// </summary>
    public bool CanModerateBoardTitleAsModerator(ClaimsPrincipal? user, string moderatorSub, string boardTitle)
    {
        if (string.IsNullOrWhiteSpace(moderatorSub)) return false;

        var boardIds = ResolveModeratorBoardIds(user, moderatorSub);
        if (boardIds is null) return false;

        var title = (boardTitle ?? "").Trim();
        return PostBoardInModeratorScope(boardIds, new ForumPostRecord { Board = title });
    }

    /// <summary>
    /// Prefer when audit metadata carries stable <paramref name="boardId"/> (matches configured board id entries).
    /// </summary>
    public bool CanModerateBoardIdAsModerator(ClaimsPrincipal? user, string moderatorSub, string boardId)
    {
        if (string.IsNullOrWhiteSpace(moderatorSub) || string.IsNullOrWhiteSpace(boardId)) return false;

        var boardIds = ResolveModeratorBoardIds(user, moderatorSub);
        if (boardIds is null || boardIds.Count == 0) return false;

        var id = boardId.Trim();
        return boardIds.Any(b => string.Equals((b ?? "").Trim(), id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Returns a non-null, non-empty board id list when the moderator has a usable scope; otherwise null (caller should respond with forbidden).
    /// </summary>
    public IReadOnlyList<string>? GetModeratorBoardIdScope(ClaimsPrincipal? user, string moderatorSub)
    {
        var boardIds = ResolveModeratorBoardIds(user, moderatorSub);
        if (boardIds is null || boardIds.Count == 0) return null;
        return boardIds;
    }

    /// <summary>
    /// Only a missing or empty JWT scope may fall back to the server roster,
    /// then to all configured boards for an otherwise unscoped moderator.
    /// </summary>
    private IReadOnlyList<string>? ResolveModeratorBoardIds(ClaimsPrincipal? user, string moderatorSub)
    {
        if (user?.Identity?.IsAuthenticated != true || user.GetForumPrincipalRole() != ForumPrincipalRole.Moderator)
            return null;
        try
        {
            if (!string.Equals(user.GetUserId(), moderatorSub, StringComparison.Ordinal)) return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        var claims = user.FindAll(ForumBoardIdsClaim.Name).Take(2).ToArray();
        if (claims.Length > 1) return null;
        if (claims.Length == 1)
        {
            if (!ForumBoardIdsClaimJson.TryDeserialize(claims[0].Value, out var ids)) return null;
            if (ids.Count > 0) return ids.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        var entry = _moderation.Value.Moderators
            .FirstOrDefault(x => string.Equals((x.Sub ?? "").Trim(), moderatorSub.Trim(), StringComparison.Ordinal));
        if (entry?.BoardIds is { Count: > 0 })
        {
            var roster = entry.BoardIds
                .Select(id => (id ?? "").Trim())
                .Where(id => id.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return roster.Count > 0 ? roster : null;
        }

        var allBoardIds = AllConfiguredBoardIds();
        return allBoardIds.Count > 0 ? allBoardIds : null;
    }

    private List<string> AllConfiguredBoardIds() =>
        _boards.Value.Boards
            .Select(b => (b.Id ?? "").Trim())
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private bool PostBoardInModeratorScope(IReadOnlyList<string>? boardIds, ForumPostRecord post)
    {
        if (boardIds is null || boardIds.Count == 0) return false;
        var postBoard = (post.Board ?? "").Trim();
        if (postBoard.Length == 0) return false;

        var matches = ForumBoardIdLookup.MatchingBoardIds(_boards.Value, postBoard);
        if (matches.Length > 0)
            return matches.All(id => id.Length > 0 && boardIds.Contains(id, StringComparer.OrdinalIgnoreCase));

        // Historical labels with no current title may match a retired scope
        // token. Do not reinterpret a configured ID as an arbitrary label.
        return boardIds.Contains(postBoard, StringComparer.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(ForumBoardIdLookup.ResolveConfiguredBoardTitle(_boards.Value, postBoard));
    }
}
