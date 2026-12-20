using JIssWeb.Common;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Options;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace JIssWeb.Model.Api.Authorization;

/// <summary>
/// 全局论坛治理权限：admin，或 moderator 的板块范围覆盖当前配置的全部板块。
/// 防止仅负责单个板块的版主修改/删除影响全站的屏蔽词注册表。
/// </summary>
public sealed class RequireForumGlobalModeratorAttribute : Attribute, IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
            return Task.CompletedTask;

        var role = user.GetForumPrincipalRole();
        if (role == ForumPrincipalRole.Admin)
            return Task.CompletedTask;

        if (role == ForumPrincipalRole.Moderator)
        {
            var configuredBoardIds = context.HttpContext.RequestServices
                .GetRequiredService<IOptions<ForumBoardsOptions>>().Value.Boards
                .Select(b => (b.Id ?? "").Trim())
                .Where(id => id.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var access = context.HttpContext.RequestServices.GetRequiredService<ForumModerationAccessService>();
            var sub = user.GetUserId();
            var scope = access.GetModeratorBoardIdScope(user, sub);
            if (configuredBoardIds.Count > 0 && scope is not null &&
                configuredBoardIds.All(id => scope.Contains(id, StringComparer.OrdinalIgnoreCase)))
            {
                return Task.CompletedTask;
            }
        }

        context.Result = new ObjectResult(ApiResult.Fail("无权访问", "FORBIDDEN"))
        {
            StatusCode = StatusCodes.Status403Forbidden,
        };
        return Task.CompletedTask;
    }
}
