using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using JIssWeb.Report.Api.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Driver;

namespace JIssWeb.Report.Api.Tests;

public abstract class ArenaReportTestBase : IAsyncLifetime
{
    protected static readonly DateTimeOffset Now = new(2026, 5, 31, 16, 0, 0, TimeSpan.Zero); // 上海六月一日周一零点
    private readonly string _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly WebApplicationFactory<AdminArenaDashboardController> _app;
    private readonly HttpClient _client;
    private readonly MongoClient _mongo;
    protected IMongoDatabase Db { get; }

    protected ArenaReportTestBase(ReportDashboardFixture fixture)
    {
        var database = "arena_view_" + Guid.NewGuid().ToString("N");
        _mongo = new MongoClient(fixture.ConnectionString);
        Db = _mongo.GetDatabase(database);
        _app = new WebApplicationFactory<AdminArenaDashboardController>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Mongo:ConnectionString", fixture.ConnectionString);
            b.UseSetting("Mongo:ModelDatabaseName", database);
            b.UseSetting("Mongo:UserDatabaseName", database + "_user");
            b.UseSetting("Jwt:Issuer", "recap");
            b.UseSetting("Jwt:Audience", "recap");
            b.UseSetting("Jwt:Key", _key);
            b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(new FrozenTime()));
        });
        _client = _app.CreateClient();
    }

    private sealed class FrozenTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        _mongo.Dispose();
    }

    protected async Task<HttpResponseMessage> Request(string url, string? sub = null,
        string role = "member", string type = "human")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (sub is not null)
        {
            var claims = new List<Claim> { new("sub", sub), new("forumRole", role) };
            if (type.Length > 0) claims.Add(new("accountType", type));
            var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_key)), SecurityAlgorithms.HmacSha256);
            var token = new JwtSecurityToken("recap", "recap", claims, expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: credentials);
            request.Headers.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        }
        return await _client.SendAsync(request);
    }
}
