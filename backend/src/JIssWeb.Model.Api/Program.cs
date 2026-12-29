using JIssWeb.Application;
using JIssWeb.Common.Hosting;
using JIssWeb.Common.Middleware;
using JIssWeb.Common.Options;
using JIssWeb.Infrastructure;
using JIssWeb.Model.Api.Authorization;
using JIssWeb.Model.Api.Middleware;
using JIssWeb.Model.Api.Mongo;
using JIssWeb.Model.Api.Options;
using JIssWeb.Model.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
if (!AppDomain.CurrentDomain.GetAssemblies().Any(static a =>
        a.GetName().Name?.EndsWith(".Tests", StringComparison.Ordinal) == true))
{
    builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
}
builder.UseJIssWebHttpPort(5099);

builder.Services.AddOptions<ForumTrendingOptions>()
    .Bind(builder.Configuration.GetSection(ForumTrendingOptions.SectionName))
    .Validate(o => o.IsValid(), "Forum:Trending requires a half-life of 1–720 hours and weights in [0,100] with at least one positive value.")
    .ValidateOnStart();
builder.Services.AddOptions<ForumBoardsOptions>()
    .Bind(builder.Configuration.GetSection(ForumBoardsOptions.SectionName))
    .PostConfigure(o => o.Boards ??= new())
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<ForumBoardsOptions>, ForumBoardsDuplicateTitleValidator>();
builder.Services.Configure<ForumModerationOptions>(builder.Configuration.GetSection(ForumModerationOptions.SectionName));
builder.Services.PostConfigure<ForumModerationOptions>(o => o.Moderators ??= new());
builder.Services.Configure<ForumSearchRateLimitOptions>(builder.Configuration.GetSection(ForumSearchRateLimitOptions.SectionName));
builder.Services.Configure<ForumBlockedWordsOptions>(builder.Configuration.GetSection(ForumBlockedWordsOptions.SectionName));
builder.Services.PostConfigure<ForumBlockedWordsOptions>(o => o.Words ??= new());
builder.Services.Configure<ForumPostRateLimitOptions>(builder.Configuration.GetSection(ForumPostRateLimitOptions.SectionName));
builder.Services.Configure<ForumRateLimitOptions>(builder.Configuration.GetSection(ForumRateLimitOptions.SectionName));
builder.Services.Configure<ForumBehaviorSignalsOptions>(builder.Configuration.GetSection(ForumBehaviorSignalsOptions.SectionName));
builder.Services.Configure<ForumClientIpOptions>(builder.Configuration.GetSection(ForumClientIpOptions.SectionName));
builder.Services.Configure<ForumReportRetentionOptions>(builder.Configuration.GetSection(ForumReportRetentionOptions.SectionName));
builder.Services.Configure<ForumModerationAuditOptions>(builder.Configuration.GetSection(ForumModerationAuditOptions.SectionName));
builder.Services.Configure<InternalServiceOptions>(builder.Configuration.GetSection(InternalServiceOptions.SectionName));
builder.Services.Configure<UserServiceOptions>(builder.Configuration.GetSection(UserServiceOptions.SectionName));
builder.Services.Configure<AgentSchedulerOptions>(builder.Configuration.GetSection(AgentSchedulerOptions.SectionName));
builder.Services.PostConfigure<AgentSchedulerOptions>(o =>
{
    o.AllowedBoardIds ??= new();
    o.DeepSeek ??= new DeepSeekOptions();
});
builder.Services.Configure<ArenaRevealOptions>(builder.Configuration.GetSection(ArenaRevealOptions.SectionName));
builder.Services.Configure<ArenaBountyOptions>(builder.Configuration.GetSection(ArenaBountyOptions.SectionName));
builder.Services.Configure<AgentExperienceInheritanceOptions>(builder.Configuration.GetSection(AgentExperienceInheritanceOptions.SectionName));
builder.Services.Configure<AgentRotationOptions>(builder.Configuration.GetSection(AgentRotationOptions.SectionName));
builder.Services.Configure<ForumContentModerationOptions>(builder.Configuration.GetSection(ForumContentModerationOptions.SectionName));
builder.Services.PostConfigure<ForumContentModerationOptions>(o =>
{
    // 兜底：配置里写成空数组时回退到默认白名单，避免「开启后永不自动隐藏」的静默失效。
    if (o.AutoHideVerdicts is null || o.AutoHideVerdicts.Count == 0)
        o.AutoHideVerdicts = new ForumContentModerationOptions().AutoHideVerdicts;
    if (o.TimeoutMs <= 0) o.TimeoutMs = 2500;
    if (o.DailyLlmCallCap < 0) o.DailyLlmCallCap = 0;
    if (o.DuplicateWindowHours <= 0) o.DuplicateWindowHours = 24;
});
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<IUserSanctionClient, UserSanctionClient>((sp, client) =>
{
    var opts = sp.GetRequiredService<IOptions<UserServiceOptions>>().Value;
    var baseUrl = (opts.BaseUrl ?? "").Trim().TrimEnd('/');
    if (baseUrl.Length > 0)
        client.BaseAddress = new Uri(baseUrl + "/");
});
builder.Services.AddHttpClient<ILlmChatClient, DeepSeekChatClient>();
builder.Services.AddHttpClient<IAgentUserInternalClient, AgentUserInternalClient>((sp, client) =>
{
    var baseUrl = sp.GetRequiredService<IOptions<UserServiceOptions>>().Value.BaseUrl?.Trim().TrimEnd('/');
    if (!string.IsNullOrWhiteSpace(baseUrl))
        client.BaseAddress = new Uri(baseUrl + "/");
});
builder.Services.AddHttpClient<IAgentForumHttpClient, AgentForumHttpClient>((sp, client) =>
{
    var baseUrl = sp.GetRequiredService<IOptions<AgentSchedulerOptions>>().Value.ForumBaseUrl?.Trim().TrimEnd('/');
    if (!string.IsNullOrWhiteSpace(baseUrl))
        client.BaseAddress = new Uri(baseUrl + "/");
});
builder.Services.AddSingleton<IAgentLlmConfigResolver, AgentLlmConfigResolver>();
builder.Services.AddSingleton<AgentPromptBuilder>();
builder.Services.AddSingleton<AgentHotPostSelector>();
builder.Services.AddSingleton<IAgentMemoryExtractor, LlmMemoryExtractor>();
builder.Services.AddSingleton<AgentMemoryUpdater>();
builder.Services.AddSingleton<IAgentExperienceExtractor, LlmExperienceExtractor>();
builder.Services.AddSingleton<IExperienceInheritanceService, ExperienceInheritanceService>();
builder.Services.AddSingleton<IAgentProvisioningService, AgentProvisioningService>();
builder.Services.AddSingleton<IAgentRotationService, AgentRotationService>();
// AI 版主阶段一：ILlmChatClient 是 typed HttpClient（transient），故分类器与门禁同为 transient。
builder.Services.AddTransient<IContentModerator, LlmContentModerator>();
builder.Services.AddTransient<IDuplicateContentDetector, DuplicateContentDetector>();
builder.Services.AddSingleton<DiscussionReminderDelivery>();
builder.Services.AddHostedService<DiscussionReminderDeliveryWorker>();
builder.Services.AddTransient<IContentModerationGate, ContentModerationGate>();
builder.Services.AddSingleton<AgentSchedulerEngine>();
builder.Services.AddHostedService<AgentSchedulerBackgroundService>();
builder.Services.AddHostedService<ForumReportRetentionPurgeHostedService>();
builder.Services.Configure<ForumSoftDeleteOptions>(builder.Configuration.GetSection(ForumSoftDeleteOptions.SectionName));
builder.Services.AddHostedService<DraftCleanupBackgroundService>();
builder.Services.AddHostedService<ArenaRevealBackgroundService>();
builder.Services.AddHostedService<AgentExperienceDecayService>();
builder.Services.AddHostedService<AgentRotationBackgroundService>();
builder.Services.Configure<RedisSettings>(builder.Configuration.GetSection(RedisSettings.SectionName));
// Shared Redis connection — registered only when reachable.
// Consumers resolve via GetService<IConnectionMultiplexer>() (returns null when absent → fail-open).
{
    var redisOpts = builder.Configuration.GetSection(RedisSettings.SectionName).Get<RedisSettings>() ?? new RedisSettings();
    var conn = redisOpts.ConnectionString?.Trim() ?? "";
    if (!string.IsNullOrWhiteSpace(conn))
    {
        try
        {
            var options = ConfigurationOptions.Parse(conn);
            if (!string.IsNullOrEmpty(redisOpts.Password))
                options.Password = redisOpts.Password;
            builder.Services.AddSingleton<IConnectionMultiplexer>(ConnectionMultiplexer.Connect(options));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[WARN] Redis connection failed; features will degrade gracefully. {ex.Message}");
        }
    }
}
builder.Services.AddSingleton<InProcessSlidingWindowRateLimiter>();
builder.Services.AddSingleton<IForumRateLimitBackend>(sp =>
{
    var opts = sp.GetRequiredService<IOptions<ForumRateLimitOptions>>().Value;
    if (!opts.UseRedis)
        return new InProcessRateLimitBackend(sp.GetRequiredService<InProcessSlidingWindowRateLimiter>());
    return new RedisRateLimitBackend(
        sp.GetService<IConnectionMultiplexer>(),
        sp.GetRequiredService<IOptions<RedisSettings>>(),
        sp.GetRequiredService<ILogger<RedisRateLimitBackend>>());
});
builder.Services.AddSingleton<ForumBlockedWordFilter>();
builder.Services.AddSingleton<IForumBlockedWordFilter>(sp => sp.GetRequiredService<ForumBlockedWordFilter>());
builder.Services.AddSingleton<IForumPostRateLimitService, ForumPostRateLimitService>();
builder.Services.AddTransient<IForumBehaviorSignalService, ForumBehaviorSignalService>();
builder.Services.AddScoped<ForumAuthorDisplayResolver>();
builder.Services.AddSingleton<ForumReportTargetResolver>();
builder.Services.AddSingleton<IArenaAccusationRateLimiter, ArenaAccusationInMemoryRateLimiter>();
builder.Services.AddScoped<IArenaAccusationService, ArenaAccusationService>();
builder.Services.AddScoped<IArenaRevealService, ArenaRevealService>();
builder.Services.AddSingleton<IArenaBountyService, ArenaBountyService>();
builder.Services.AddSingleton<IArenaConfessionGenerator, LlmArenaConfessionGenerator>();
builder.Services.AddSingleton<IArenaAccusationArchiveService, ArenaAccusationArchiveService>();
builder.Services.AddHostedService<ArenaAccusationArchiveBackgroundService>();
builder.Services.AddSingleton<ForumModerationAccessService>();
builder.Services.AddSingleton<ForumEngagementLikeCountCache>(sp =>
    new ForumEngagementLikeCountCache(
        sp.GetService<IConnectionMultiplexer>(),
        sp.GetRequiredService<IOptions<RedisSettings>>(),
        sp.GetRequiredService<ILogger<ForumEngagementLikeCountCache>>()));
builder.Services.AddScoped<ForumEngagementService>();
builder.Services.AddScoped<ForumModerationDeleteService>();
builder.Services.AddScoped<ForumReviewDecisionService>();
builder.Services.AddScoped<IForumNotificationWriter, ForumNotificationWriter>();
builder.Services.AddScoped<ArenaSkillEffectsService>(sp =>
{
    var client = sp.GetRequiredService<IMongoClient>();
    var opts = sp.GetRequiredService<IOptions<MongoSettings>>();
    return new ArenaSkillEffectsService(client.GetDatabase(opts.Value.DatabaseName),
        sp.GetRequiredService<IContentModerationGate>(), sp.GetRequiredService<IOptions<ForumBoardsOptions>>().Value,
        sp.GetRequiredService<ILogger<ArenaSkillEffectsService>>(), sp.GetRequiredService<DiscussionReminderDelivery>());
});
builder.Services.AddApplication();
builder.Services.AddMongoInfrastructure(builder.Configuration);
builder.Services.AddJIssWebCoreApi(builder.Configuration);
builder.Services.AddExternalAgentWrites();

if (builder.Configuration.GetValue<bool>($"{ForumClientIpOptions.SectionName}:{nameof(ForumClientIpOptions.TrustForwardedHeaders)}"))
{
    // 仅显式启用时信任代理头（Compose 中 model-api 宿主端口只绑定回环，外部流量必经网关）。
    // YARP 将真实客户端 IP 追加在 X-Forwarded-For 最右端；ForwardLimit=1 只取该跳，不采信左侧伪造值。
    // 网关与 Model.Api 之间必须没有其他未声明代理。
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
        o.ForwardLimit = 1;
        o.KnownProxies.Clear();
        o.KnownNetworks.Clear();
    });
}

var app = builder.Build();

app.UseForwardedHeaders();
ForumMongoSetup.EnsureIndexes(app.Services);
await ForumMongoSetup.EnsureStateFieldAsync(app.Services);
await ForumMongoSetup.SeedInitialTagsAsync(app.Services);
await ForumMongoSetup.SeedBlockedWordsFromConfigAsync(app.Services);
await AgentMongoSetup.MigrateLegacyLlmAsync(app.Services);

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseExceptionHandling();
app.UseCors();
if (!app.Environment.IsDevelopment())
{
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/api/forum/__debug"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next();
    });
}

app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<ForumSearchRateLimitMiddleware>();
app.MapControllers();
app.Run();

public partial class Program { }
