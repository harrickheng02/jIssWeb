// Each integration fixture can own a mongod and an ASP.NET host. Bound the number of
// concurrent fixtures on high-core machines without changing concurrency inside a test.
[assembly: CollectionBehavior(MaxParallelThreads = 4)]

namespace JIssWeb.Model.Api.Tests;

// Keep the 100k-post benchmark and assertions with a real-time window free of other fixture startup.
[CollectionDefinition("Isolated timing", DisableParallelization = true)]
public sealed class IsolatedTimingCollection { }
