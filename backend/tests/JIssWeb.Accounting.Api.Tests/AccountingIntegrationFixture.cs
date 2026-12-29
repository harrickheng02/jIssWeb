using JIssWeb.Accounting.Api.Mongo;
using Mongo2Go;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;
using Xunit;

namespace JIssWeb.Accounting.Api.Tests;

public sealed class AccountingIntegrationFixture : IAsyncLifetime
{
    private MongoDbRunner? _mongoRunner;

    public string ConnectionString { get; private set; } = "";
    public string DatabaseName { get; private set; } = "";

    public Task InitializeAsync()
    {
        _mongoRunner = MongoDbRunner.Start();
        ConnectionString = _mongoRunner.ConnectionString;
        DatabaseName = "accounting_test_" + Guid.NewGuid().ToString("N");
        var client = new MongoClient(ConnectionString);
        AccountingMongoSetup.EnsureIndexes(client.GetDatabase(DatabaseName));
        return Task.CompletedTask;
    }

    public IMongoClient GetClient() => new MongoClient(ConnectionString);

    public IMongoDatabase GetDatabase() => GetClient().GetDatabase(DatabaseName);

    public Task PublishWeekAsync(string week) =>
        GetDatabase().GetCollection<BsonDocument>("arena_reveal_jobs")
            .UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("WeekKey", week),
                Builders<BsonDocument>.Update.Set("State", "completed").Set("PublishedAtUtc", DateTime.UtcNow)
                    .Set("DeliveredAtUtc", DateTime.UtcNow),
                new UpdateOptions { IsUpsert = true });

    public async Task ClearAsync()
    {
        var db = GetDatabase();
        var names = new[]
        {
            AccountingMongoSetup.LedgerCollectionName,
            AccountingMongoSetup.TransactionsCollectionName,
            AccountingMongoSetup.SeasonArchivesCollectionName,
            AccountingMongoSetup.ConsumedEventsCollectionName,
            AccountingMongoSetup.ConsumerStateCollectionName,
            AccountingMongoSetup.DecayRunsCollectionName,
            AccountingMongoSetup.MetricRunsCollectionName,
            AccountingMongoSetup.AiqiResultsCollectionName,
            AccountingMongoSetup.NetflowResultsCollectionName,
            AccountingMongoSetup.SkillInventoryCollectionName,
            "arena_reveal_jobs",
            "arena_points_events",
        };
        foreach (var name in names)
            await db.GetCollection<BsonDocument>(name).DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
    }

    // 在批处理读完候选账户之后、提交第一笔余额变更之前，执行另一客户端的真实操作。
    public async Task BeforeFirstLedgerWriteAsync(Func<IMongoDatabase, Task> batch, Func<Task> concurrent)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        var settings = MongoClientSettings.FromConnectionString(ConnectionString);
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(e =>
        {
            if (e.CommandName is "update" or "findAndModify" &&
                e.Command.GetElement(0).Value == AccountingMongoSetup.LedgerCollectionName && ready.TrySetResult())
                resume.Wait(TimeSpan.FromSeconds(15));
        });
        using var client = new MongoClient(settings);
        var processing = Task.Run(() => batch(client.GetDatabase(DatabaseName)));
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await concurrent();
        }
        finally
        {
            resume.Set();
            await processing;
        }
    }

    public Task DisposeAsync()
    {
        _mongoRunner?.Dispose();
        return Task.CompletedTask;
    }
}

[CollectionDefinition("Accounting")]
public class AccountingCollection : ICollectionFixture<AccountingIntegrationFixture>
{
}
