using System.Globalization;

namespace JIssWeb.Accounting.Api.Models;

/// <summary>账务周期始终按 UTC 切分。接口使用全年的月份编号、自然季度编号。</summary>
public readonly record struct ArenaSeasonPeriod(DateTime Start, bool IsQuarter)
{
    private int Months => IsQuarter ? 3 : 1;
    public DateTime End => Start.AddMonths(Months);
    public string Key => IsQuarter ? QuarterKey(Start) : MonthKey(Start);
    public string? Previous => Start == DateTime.MinValue ? null : new ArenaSeasonPeriod(Start.AddMonths(-Months), IsQuarter).Key;
    public string? Next(DateTime now) => End > now ? null : new ArenaSeasonPeriod(End, IsQuarter).Key;

    public static string MonthKey(DateTime utc) => utc.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    public static string QuarterKey(DateTime utc) => FormattableString.Invariant($"{utc.Year:D4}-Q{(utc.Month - 1) / 3 + 1}");

    public static ArenaSeasonPeriod Quarter(DateTime utc) =>
        new(new DateTime(utc.Year, (utc.Month - 1) / 3 * 3 + 1, 1, 0, 0, 0, DateTimeKind.Utc), true);

    public static ArenaSeasonPeriod? Resolve(string? key, DateTime now)
    {
        if (key is null or "month") key = MonthKey(now);
        if (key == "quarter") return Quarter(now);
        if (key.Length != 7 || key[4] != '-' ||
            !int.TryParse(key.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year) ||
            year == 0 || year > now.Year) return null;

        var quarter = key[5] == 'Q';
        if (!int.TryParse(key.AsSpan(quarter ? 6 : 5), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
            number < 1 || number > (quarter ? 4 : 12)) return null;
        var start = new DateTime(year, quarter ? (number - 1) * 3 + 1 : number, 1, 0, 0, 0, DateTimeKind.Utc);
        return start <= now ? new ArenaSeasonPeriod(start, quarter) : null;
    }
}

public record SeasonScore(long Earned, long Deducted, long Hits, long Penalties)
{
    public long Score => Earned - Deducted;
}

public sealed record SeasonMonth(string Period, long Earned, long Deducted, long Hits, long Penalties)
    : SeasonScore(Earned, Deducted, Hits, Penalties);

public sealed record SeasonPlayer(long Rank, long Earned, long Deducted, long Hits, long Penalties)
    : SeasonScore(Earned, Deducted, Hits, Penalties);

public sealed record SeasonStanding(long Rank, long Score, long Players);

public sealed record ArenaSeasonStatement(
    string Period,
    string Status,
    DateTime AsOfUtc,
    DateTime StartAtUtc,
    DateTime EndAtUtc,
    string CurrentMonth,
    string CurrentQuarter,
    string? PreviousPeriod,
    string? NextPeriod,
    long Participants,
    SeasonPlayer? Mine,
    IReadOnlyList<SeasonStanding> Leaders,
    IReadOnlyList<SeasonMonth> Months);
