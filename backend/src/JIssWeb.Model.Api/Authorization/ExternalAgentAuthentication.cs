using System.Net.Http.Headers;
using JIssWeb.Common.Helpers;
using JIssWeb.Common.Options;
using JIssWeb.Common.Security;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace JIssWeb.Model.Api.Authorization;

/// <summary>只有显式标注的创建动作可以使用外部凭证。其他端点没有此身份。</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class ExternalAgentWriteAttribute : Attribute;

internal static class ExternalAgentAuthentication
{
    private sealed record Binding(string AgentId, string Digest);
    private const string Invalid = "invalid_agent_credential";

    public static void AddExternalAgentWrites(this IServiceCollection services)
    {
        // 沿用共享 Bearer 的签名、过期、角色和 sub 校验。内网令牌不替换请求头，也不返回给客户端。
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            var original = options.Events.OnMessageReceived;
            var validate = options.Events.OnTokenValidated;
            options.Events.OnMessageReceived = async context =>
            {
                await original(context);
                var http = context.HttpContext;
                var headers = http.Request.Headers.Authorization;
                if (headers.Count > 1)
                {
                    context.Fail(Invalid);
                    return;
                }
                if (headers.Count != 1 || !AuthenticationHeaderValue.TryParse(headers[0], out var auth)
                    || !auth.Scheme.Equals("Agent", StringComparison.OrdinalIgnoreCase)) return;
                if (http.GetEndpoint()?.Metadata.GetMetadata<ExternalAgentWriteAttribute>() is null
                    || ExternalAgentAccess.DigestOf(auth.Parameter ?? "") is not { } digest)
                {
                    context.Fail(Invalid);
                    return;
                }

                var ct = http.RequestAborted;
                var id = await Personas(http).Find(p => p.ExternalAccess!.Digest == digest && p.State == AgentPersonaState.Active
                        && p.Id == p.AgentUserId)
                    .Project(p => p.Id).FirstOrDefaultAsync(ct);
                if (string.IsNullOrWhiteSpace(id))
                {
                    context.Fail(Invalid);
                    return;
                }
                var issuer = http.RequestServices.GetRequiredService<IAgentUserInternalClient>();
                try
                {
                    var token = await issuer.MintAccessTokenAsync(id, ct);
                    if (token is null || token.AgentUserId != id || string.IsNullOrWhiteSpace(token.Token))
                    {
                        context.Fail(Invalid);
                        return;
                    }
                    http.Features.Set(new Binding(id, digest));
                    context.Token = token.Token;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException
                    or OperationCanceledException or InvalidOperationException or System.Text.Json.JsonException or NotSupportedException)
                {
                    context.Fail(Invalid);
                }
            };
            options.Events.OnTokenValidated = async context =>
            {
                await validate(context);
                var http = context.HttpContext;
                if (context.Result is not null || http.Features.Get<Binding>() is not { } binding) return;
                var user = context.Principal!;
                // 换票期间发生轮换、撤销或淘汰时放弃本次写入。
                if (user.GetUserId() != binding.AgentId ||
                    !user.FindAll(AccountTypeClaim.Name).Select(c => c.Value).SequenceEqual([AccountTypeClaim.Agent]) ||
                    !await Personas(http).Find(p => p.Id == binding.AgentId && p.AgentUserId == binding.AgentId
                        && p.State == AgentPersonaState.Active && p.ExternalAccess!.Digest == binding.Digest)
                        .AnyAsync(http.RequestAborted))
                    context.Fail(Invalid);
            };
        });
    }

    private static IMongoCollection<AgentPersonaRecord> Personas(HttpContext http)
    {
        var services = http.RequestServices;
        var mongo = services.GetRequiredService<IOptions<MongoSettings>>().Value;
        return services.GetRequiredService<IMongoClient>().GetDatabase(mongo.DatabaseName)
            .GetCollection<AgentPersonaRecord>(AgentMongoSetup.PersonasCollectionName);
    }
}
