using System.Security.Claims;
using System.Text;
using System.Text.Json;
using JIssWeb.Common;
using JIssWeb.Common.Options;
using JIssWeb.Common.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

namespace JIssWeb.Common.Hosting;

public static class WebApiHostExtensions
{
    public static WebApplicationBuilder UseJIssWebHttpPort(this WebApplicationBuilder builder, int port)
    {
        builder.WebHost.UseSetting("urls", $"http://0.0.0.0:{port}");
        return builder;
    }

    public static IServiceCollection AddJIssWebCoreApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddControllers();
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(c =>
        {
            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description = "JWT Authorization header using the Bearer scheme.",
                Name = "Authorization",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT"
            });
            c.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
                    },
                    Array.Empty<string>()
                }
            });
        });

        services.Configure<JwtSettings>(configuration.GetSection(JwtSettings.SectionName));
        var jwt = configuration.GetSection(JwtSettings.SectionName).Get<JwtSettings>() ?? new JwtSettings();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key))
                };
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        var logger = context.HttpContext.RequestServices
                            .GetRequiredService<ILoggerFactory>()
                            .CreateLogger("JwtIdentityValidation");
                        var sub = context.Principal?.FindFirst("sub")?.Value;
                        var userId = context.Principal?.FindFirst("userId")?.Value;
                        if (string.IsNullOrWhiteSpace(sub))
                        {
                            logger.LogWarning("JWT missing sub claim");
                            context.Fail("invalid_token_sub_missing");
                            return Task.CompletedTask;
                        }

                        if (!string.IsNullOrWhiteSpace(userId) && !string.Equals(sub, userId, StringComparison.Ordinal))
                        {
                            logger.LogWarning("JWT sub/userId mismatch sub={Sub} userId={UserId}", sub, userId);
                            context.Fail("invalid_token_identity_mismatch");
                            return Task.CompletedTask;
                        }

                        if (!TryReadForumRole(context, out var forumRole))
                        {
                            logger.LogWarning("JWT invalid forumRole claim");
                            context.Fail("invalid_token_forum_role");
                            return Task.CompletedTask;
                        }
                        if (forumRole == ForumRoleClaim.Moderator && !ValidateModeratorScope(context))
                        {
                            logger.LogWarning("JWT invalid forumBoardIds claim");
                            context.Fail("invalid_token_forum_board_ids");
                            return Task.CompletedTask;
                        }

                        var accountType = context.Principal?.FindFirst(AccountTypeClaim.Name)?.Value;
                        if (!string.IsNullOrWhiteSpace(accountType)
                            && !AccountTypeClaim.IsValid(accountType))
                        {
                            logger.LogWarning("JWT invalid accountType claim value={Value}", accountType);
                            context.Fail("invalid_token_account_type");
                            return Task.CompletedTask;
                        }

                        return Task.CompletedTask;
                    },
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.ContentType = "application/json; charset=utf-8";
                        var body = JsonSerializer.Serialize(ApiResult.Fail("未授权", "UNAUTHORIZED"));
                        await context.Response.WriteAsync(body);
                    }
                };
            });

        // 旧用户令牌没有 accountType。存在该声明时，不能让混合类型取得人类权限。
        services.AddAuthorizationBuilder().AddPolicy(AccountTypeClaim.HumanPolicy, policy =>
            policy.RequireAuthenticatedUser().RequireAssertion(context =>
                context.User.FindAll(AccountTypeClaim.Name).All(c =>
                    string.Equals(c.Value.Trim(), AccountTypeClaim.Human, StringComparison.OrdinalIgnoreCase))));
        services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

        return services;
    }

    // JwtBearer may flatten an array into zero or multiple claims. An omitted
    // role is valid for legacy members, but a present role must be a single string.
    private static bool TryReadForumRole(TokenValidatedContext context, out string? role)
    {
        role = null;
        if (context.SecurityToken is not JsonWebToken token || context.Principal is null)
            return false;

        var claims = context.Principal.FindAll(ForumRoleClaim.Name).Take(2).ToArray();
        if (!token.TryGetPayloadValue<object>(ForumRoleClaim.Name, out var value))
            return claims.Length == 0;

        role = value as string;
        return role is ForumRoleClaim.Member or ForumRoleClaim.Moderator or ForumRoleClaim.Admin
            && claims.Length == 1 && claims[0].Value == role;
    }

    private static bool ValidateModeratorScope(TokenValidatedContext context)
    {
        if (context.SecurityToken is not JsonWebToken token || context.Principal?.Identity is not ClaimsIdentity identity)
            return false;

        // JWT bearer flattens native arrays into individual claims (none for []).
        // Inspect the validated payload before distinguishing absent, empty and invalid.
        const string name = ForumBoardIdsClaim.Name;
        if (!token.TryGetPayloadValue<object>(name, out var value))
            return identity.FindFirst(name) is null;

        // User.Api encodes the whole JSON list in a string claim.
        if (value is string raw)
            return ForumBoardIdsClaimJson.TryDeserialize(raw, out _);

        if (value is not JsonElement { ValueKind: JsonValueKind.Array } array)
            return false;
        var json = array.GetRawText();
        if (!ForumBoardIdsClaimJson.TryDeserialize(json, out _))
            return false;

        // Downstream readers consume one JSON string, including for native arrays.
        foreach (var claim in identity.FindAll(name).ToArray())
            identity.RemoveClaim(claim);
        identity.AddClaim(new Claim(name, json, ClaimValueTypes.String, token.Issuer));
        return true;
    }
}
