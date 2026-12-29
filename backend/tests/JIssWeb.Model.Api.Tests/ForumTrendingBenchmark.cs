using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using JIssWeb.Model.Api.Models;
using JIssWeb.Model.Api.Mongo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Mongo2Go;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit.Abstractions;

namespace JIssWeb.Model.Api.Tests;

// Always use a fresh, local mongod. Never accept a caller-supplied connection for profiling.
internal static class TrendingTestHost
{
    internal static WebApplicationFactory<Program> Create(IMongoDatabase db) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Mongo:DatabaseName", db.DatabaseNamespace.DatabaseName);
            builder.UseSetting("Redis:ConnectionString", "");
            builder.UseSetting("AgentScheduler:Enabled", "false");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IMongoClient>();
                services.AddSingleton(db.Client);
            });
        });
}

[Collection("Isolated timing")]
public class ForumTrendingBenchmark(ITestOutputHelper output)
{
    private sealed class LocalBenchmarkAttribute : FactAttribute
    {
        public LocalBenchmarkAttribute()
        {
            if (Environment.GetEnvironmentVariable("JISS_TRENDING_BENCH") is not ("1" or "baseline"))
                Skip = "Set JISS_TRENDING_BENCH=1 to run the isolated 100k post benchmark";
        }
    }

    [LocalBenchmark]
    public async Task MeasurePublicList()
    {
        using var mongo = MongoDbRunner.Start();
        var db = new MongoClient(mongo.ConnectionString).GetDatabase("trending_benchmark");
        await using var app = TrendingTestHost.Create(db);
        using var client = app.CreateClient();
        var posts = db.GetCollection<ForumPostRecord>(ForumMongoSetup.PostsCollectionName);
        // Only this private Mongo2Go collection is ever modified. The baseline has all prior indexes.
        if (Environment.GetEnvironmentVariable("JISS_TRENDING_BENCH") == "baseline")
            await posts.Indexes.DropOneAsync("board_state");

        var random = new Random(901);
        var candidates = new List<(string Id, string Board, bool Sticky, double Score, DateTime Created)>();
        var epoch = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        string[] boards = ["综合", "技术", "游戏", "吐槽", "问答"];
        foreach (var size in new[] { 10_000, 100_000 })
        {
            var insertMs = 0.0;
            var previousSize = (int)await posts.CountDocumentsAsync(_ => true);
            for (var offset = previousSize; offset < size; offset += 500)
            {
                var batch = new List<ForumPostRecord>();
                for (var id = offset; id < offset + 500; id++)
                {
                    var body = string.Concat(Enumerable.Range(0, 40).Select(n =>
                        $"第{n}段：用例 {id} 在第 {random.Next(10000)} 次更新后，如何保留历史讨论记录？\n"));
                    var p = new ForumPostRecord
                    {
                        Id = id.ToString("D8"), Title = $"主题 {id}", Board = boards[id % boards.Length],
                        Body = body, Excerpt = body[..150], AuthorSubId = $"user-{id % 500}",
                        CreatedAtUtc = epoch.AddMinutes(-random.Next(90 * 24 * 60)),
                        State = id % 13 == 0 ? "draft" : "published", IsSticky = id % 20_001 == 0,
                        LikeCount = random.Next(100), CommentCount = random.Next(50), ViewCount = random.Next(5000)
                    };
                    batch.Add(p);
                    if (p.State == "published")
                    {
                        // Evaluate the public formula independently of the MongoDB log-space key.
                        var weight = 1 + 3 * p.LikeCount + 2 * p.CommentCount + 0.01 * p.ViewCount;
                        var score = weight * Math.Pow(2, (p.CreatedAtUtc - epoch).TotalDays);
                        candidates.Add((p.Id, p.Board, p.IsSticky, score, p.CreatedAtUtc));
                    }
                }
                var timer = Stopwatch.StartNew();
                await posts.InsertManyAsync(batch);
                insertMs += timer.Elapsed.TotalMilliseconds;
            }

            // Flush WiredTiger so indexSizes reflects the current on-disk allocation.
            await db.Client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument("fsync", 1));
            var stats = await db.RunCommandAsync<BsonDocument>(new BsonDocument("collStats", ForumMongoSetup.PostsCollectionName));
            var indexBytes = stats["indexSizes"].AsBsonDocument.GetValue("board_state", 0);
            output.WriteLine($"{size} inserted={size - previousSize} writeMs={insertMs:F1} avgObjSize={stats["avgObjSize"]} board_stateBytes={indexBytes}");

            foreach (var (board, page) in new[] { (false, 1), (true, 1), (true, 50) })
            {
                var selected = candidates.Where(x => !board || x.Board == "综合").ToArray();
                var expected = selected.OrderByDescending(x => x.Sticky).ThenByDescending(x => x.Score)
                    .ThenByDescending(x => x.Created).ThenBy(x => x.Id, StringComparer.Ordinal)
                    .Skip((page - 1) * 20).Take(20).Select(x => x.Id).ToArray();
                var path = $"/api/forum/posts?sort=trending&page={page}" + (board ? "&boardId=general" : "");
                var times = new List<double>();
                for (var run = -2; run < 9; run++)
                {
                    var watch = Stopwatch.StartNew();
                    var response = await client.GetFromJsonAsync<JsonElement>(path);
                    watch.Stop();
                    var data = response.GetProperty("data");
                    Assert.Equal(selected.Length, data.GetProperty("totalCount").GetInt32());
                    Assert.Equal(expected, data.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetString()));
                    if (run >= 0) times.Add(watch.Elapsed.TotalMilliseconds);
                }
                times.Sort();
                output.WriteLine($"{size} board={board} page={page} matches={selected.Length} min/median/max ms {times[0]:F1}/{times[4]:F1}/{times[^1]:F1}");
                await ReportPlan(db, client, path);
            }
        }
    }

    private async Task ReportPlan(IMongoDatabase db, HttpClient client, string path)
    {
        await db.RunCommandAsync<BsonDocument>(new BsonDocument("profile", 2));
        try
        {
            using var response = await client.GetAsync(path);
            response.EnsureSuccessStatusCode();
        }
        finally
        {
            await db.RunCommandAsync<BsonDocument>(new BsonDocument("profile", 0));
        }
        var latest = await db.GetCollection<BsonDocument>("system.profile")
            .Find(new BsonDocument("command.aggregate", ForumMongoSetup.PostsCollectionName))
            .Sort(new BsonDocument("$natural", -1)).Limit(2).ToListAsync();
        Assert.Equal(2, latest.Count);
        foreach (var op in latest)
            output.WriteLine($"  {op["planSummary"]} docs={op["docsExamined"]} keys={op["keysExamined"]} ms={op["millis"]}");
    }
}
