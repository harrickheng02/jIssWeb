using JIssWeb.Application;
using JIssWeb.Common.Hosting;
using JIssWeb.Common.Middleware;
using JIssWeb.Infrastructure;
using JIssWeb.User.Api;
using JIssWeb.User.Api.Controllers;
using JIssWeb.User.Api.Mongo;
using JIssWeb.User.Api.Options;
using JIssWeb.User.Api.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
builder.UseJIssWebHttpPort(5097);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddJIssWebCoreApi(builder.Configuration);
builder.Services.Configure<EmailVerificationSettings>(builder.Configuration.GetSection("EmailVerification"));
builder.Services.Configure<PasswordResetSettings>(builder.Configuration.GetSection("PasswordReset"));
builder.Services.Configure<SmtpEmailSettings>(builder.Configuration.GetSection("SmtpEmail"));
builder.Services.Configure<LoginSecuritySettings>(builder.Configuration.GetSection("LoginSecurity"));
builder.Services.Configure<ForumOptions>(builder.Configuration.GetSection(ForumOptions.SectionName));
builder.Services.Configure<InternalServiceOptions>(builder.Configuration.GetSection(InternalServiceOptions.SectionName));
builder.Services.Configure<CaptchaSettings>(builder.Configuration.GetSection(CaptchaSettings.SectionName));
builder.Services.Configure<RegistrationSettings>(builder.Configuration.GetSection(RegistrationSettings.SectionName));
builder.Services.PostConfigure<RegistrationSettings>(o =>
{
    // 负值归零（0 表示该维度不限制）；空时区回落默认值，避免日界落到 UTC 造成「上午归零」。
    if (o.DailyCap < 0) o.DailyCap = 0;
    if (o.PerIpDailyCap < 0) o.PerIpDailyCap = 0;
    if (string.IsNullOrWhiteSpace(o.TimeZoneId)) o.TimeZoneId = "Asia/Shanghai";
});
if (builder.Configuration.GetValue<bool>($"{RegistrationSettings.SectionName}:{nameof(RegistrationSettings.TrustForwardedHeaders)}"))
{
    // 仅显式启用时信任代理头（Compose 中 user-api 只绑定回环，外部流量必经网关）。
    // YARP 默认把真实客户端 IP 追加在 X-Forwarded-For 最右端；ForwardLimit=1 只取该跳，
    // 不采信客户端自带的左侧伪造值。网关与 User.Api 之间必须没有其他未声明代理。
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
        o.ForwardLimit = 1;
        o.KnownProxies.Clear();
        o.KnownNetworks.Clear();
    });
}
builder.Services.AddSingleton<RegistrationGate>();
builder.Services.AddHttpClient("turnstile", c =>
    c.BaseAddress = new Uri("https://challenges.cloudflare.com"));
builder.Services.AddSingleton<TurnstileCaptchaVerifier>();
builder.Services.AddSingleton<ICaptchaVerifier>(sp => sp.GetRequiredService<TurnstileCaptchaVerifier>());
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<UserSanctionService>();
builder.Services.AddSingleton<ConsoleVerificationEmailSender>();
builder.Services.AddSingleton<SmtpVerificationEmailSender>();
builder.Services.AddSingleton<IVerificationEmailSender>(sp =>
{
    var settings = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SmtpEmailSettings>>().Value;
    return settings.Enabled
        ? sp.GetRequiredService<SmtpVerificationEmailSender>()
        : sp.GetRequiredService<ConsoleVerificationEmailSender>();
});

var app = builder.Build();
UserMongoSetup.EnsureIndexes(app.Services);

if (app.Services.GetRequiredService<IOptions<RegistrationSettings>>().Value.TrustForwardedHeaders)
    app.UseForwardedHeaders();

var captchaSettings = app.Services.GetRequiredService<IOptions<CaptchaSettings>>().Value;
if (captchaSettings.Enabled && string.IsNullOrWhiteSpace(captchaSettings.SecretKey))
    app.Logger.LogWarning("CAPTCHA is enabled but Captcha:SecretKey is not configured — all registration attempts will be rejected");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseExceptionHandling();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

public partial class Program { }
