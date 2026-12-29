using JIssWeb.Accounting.Api.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace JIssWeb.Accounting.Api.Services;

public sealed class ArenaSeasonService(IMongoDatabase db, TimeProvider clock)
{
    private readonly ArenaSeasonScores _scores = new(db);

    public async Task<ArenaSeasonStatement?> ReadAsync(string caller, string? key, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (ArenaSeasonPeriod.Resolve(key, now) is not { } period) return null;
        Board? board = null;
        var status = period.End > now ? "open" : "closed";
        if (ArenaSeasonPeriod.Quarter(period.Start).End <= now)
        {
            var archived = await RankAsync(_scores.Archived(period), period, caller, ct);
            // 对只追加流水，缺少任意一行或任一补记都会少一笔。未完整时不能拼接两次读取。
            if (archived.Entries == await _scores.CountAsync(period, ct))
            {
                board = archived;
                status = "archived";
            }
        }
        board ??= await RankAsync(_scores.Live(period, now), period, caller, ct);
        var months = new List<SeasonMonth>();
        if (period.IsQuarter)
        {
            for (var time = period.Start; time < period.End && time <= now; time = time.AddMonths(1))
            {
                var month = ArenaSeasonPeriod.MonthKey(time);
                months.Add(board.Months.FirstOrDefault(m => m.Period == month) ?? new SeasonMonth(month, 0, 0, 0, 0));
            }
        }

        return new ArenaSeasonStatement(period.Key, status, now, period.Start, period.End,
            ArenaSeasonPeriod.MonthKey(now), ArenaSeasonPeriod.QuarterKey(now), period.Previous, period.Next(now),
            board.Participants, board.Mine, board.Leaders, months);
    }

    private sealed record Board(long Entries, long Participants, SeasonPlayer? Mine, List<SeasonStanding> Leaders, List<SeasonMonth> Months);

    private static async Task<Board> RankAsync(IAggregateFluent<BsonDocument> players, ArenaSeasonPeriod period, string caller, CancellationToken ct)
    {
        // 先在数据库去除身份。并列组里只保留调用者的分月收支，绝不传出所有人的明细。
        var isMine = new BsonDocument("$eq", new BsonArray { "$_id.UserId", new BsonDocument("$literal", caller) });
        using var cursor = await players.Group<BsonDocument>(new BsonDocument
        {
            { "_id", "$Score" },
            { "Entries", new BsonDocument("$sum", "$Entries") },
            { "Players", new BsonDocument("$sum", 1L) },
            { "Mine", new BsonDocument("$max", new BsonDocument("$cond", new BsonArray { isMine, "$Months", BsonNull.Value })) },
        }).Sort(Builders<BsonDocument>.Sort.Descending("_id")).ToCursorAsync(ct);

        long participants = 0, entries = 0;
        var leaders = new List<SeasonStanding>();
        SeasonPlayer? mine = null;
        var months = new List<SeasonMonth>();
        while (await cursor.MoveNextAsync(ct))
        {
            foreach (var row in cursor.Current)
            {
                entries += row["Entries"].ToInt64();
                var rank = participants + 1;
                var playersAtRank = row["Players"].ToInt64();
                participants += playersAtRank;
                if (leaders.Count < 10)
                    leaders.Add(new SeasonStanding(rank, row["_id"].ToInt64(), playersAtRank));
                if (row["Mine"] is not BsonArray details) continue;
                foreach (var entry in details)
                {
                    months.Add(new SeasonMonth(FormattableString.Invariant($"{period.Start.Year:D4}-{entry["Month"].AsInt32:D2}"),
                        entry["Earned"].ToInt64(), entry["Deducted"].ToInt64(), entry["Hits"].ToInt64(), entry["Penalties"].ToInt64()));
                }
                mine = new SeasonPlayer(rank, months.Sum(m => m.Earned), months.Sum(m => m.Deducted),
                    months.Sum(m => m.Hits), months.Sum(m => m.Penalties));
            }
        }
        return new Board(entries, participants, mine, leaders, months);
    }
}
