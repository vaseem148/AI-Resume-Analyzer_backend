using System.Text.RegularExpressions;
using Sira.Core.Text;

namespace Sira.Core.Parsing;

/// <summary>From the first to the last month, both counted. Months are numbered from year 0, so that they can be subtracted.</summary>
/// <param name="YearsOnly">
/// "2019 – 2021" without months. Counted from the middle of the first year to the middle of the last, which is right on
/// average and never far off.
/// </param>
public readonly record struct Period(int Start, int End, bool Present, bool YearsOnly)
{
    public int Months => Math.Max(1, End - Start + 1);

    public static int Month(int year, int month) => year * 12 + month - 1;

    public static int Month(DateOnly date) => Month(date.Year, date.Month);

    public static string Show(int month) => $"{month / 12:0000}-{month % 12 + 1:00}";

    /// <summary>Months covered by at least one of the periods.</summary>
    public static int Union(IEnumerable<Period> periods)
    {
        int total = 0, reach = int.MinValue;
        foreach (var p in periods.OrderBy(p => p.Start))
        {
            if (p.End < p.Start) continue;
            var from = Math.Max(p.Start, reach + 1);
            if (p.End >= from) total += p.End - from + 1;
            reach = Math.Max(reach, p.End);
        }
        return total;
    }
}

/// <param name="From">First token.</param>
/// <param name="To">Last token.</param>
public readonly record struct FoundPeriod(Period Period, int From, int To);

public static partial class Dates
{
    private readonly record struct Point(int Year, int? Month, int Length);

    /// <summary>The periods in a line: "Jan 2020 – Present", "03/2019 - 11/2021", "من مارس 2019 حتى الآن".</summary>
    public static List<FoundPeriod> FindPeriods(IReadOnlyList<Token> tokens, DateOnly today)
    {
        var found = new List<FoundPeriod>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var since = Words.Since.At(tokens, i) is not null;
            var at = since ? i + 1 : i;
            if (PointAt(tokens, at) is not { } start) continue;
            var next = at + start.Length;
            if (since)
            {
                found.Add(new FoundPeriod(Make(start, null, today), i, next - 1));
                i = next - 1;
                continue;
            }
            var dash = next < tokens.Count && IsDash(tokens[next].Before);
            if (Words.To.At(tokens, next) is { } to)
            {
                dash = true;
                // "حتى الآن" is one phrase that means "present", so it is looked up before the word "until" is skipped.
                if (Words.Present.At(tokens, next) is null) next += to.Length;
            }
            if (!dash) continue;
            if (Words.Present.At(tokens, next) is { } now)
            {
                found.Add(new FoundPeriod(Make(start, null, today), i, next + now.Length - 1));
                i = next + now.Length - 1;
            }
            else if (PointAt(tokens, next) is { } end && Make(start, end, today) is { } period && period.End >= period.Start)
            {
                found.Add(new FoundPeriod(period, i, next + end.Length - 1));
                i = next + end.Length - 1;
            }
        }
        return found;
    }

    /// <summary>A year that stands alone, as behind a degree.</summary>
    public static int? FindYear(IReadOnlyList<Token> tokens, DateOnly today) =>
        tokens.Select(t => YearOf(t.Text)).LastOrDefault(y => y is not null && y <= today.Year + 6);

    private static Period Make(Point start, Point? end, DateOnly today)
    {
        var now = Period.Month(today);
        var yearsOnly = start.Month is null || end is { Month: null };
        if (end is null) return new Period(Math.Min(Period.Month(start.Year, start.Month ?? 7), now), now, true, start.Month is null);
        if (start.Month is null && end.Value.Month is null && start.Year == end.Value.Year)
        {
            return new Period(Period.Month(start.Year, 1), Math.Min(Period.Month(start.Year, 12), now), false, true);
        }
        return new Period(Period.Month(start.Year, start.Month ?? 7), Period.Month(end.Value.Year, end.Value.Month ?? 6), false, yearsOnly);
    }

    private static Point? PointAt(IReadOnlyList<Token> tokens, int i)
    {
        if (i >= tokens.Count) return null;
        if (Words.Months.At(tokens, i) is { } month && i + month.Length < tokens.Count && YearOf(tokens[i + month.Length].Text) is { } y)
        {
            return new Point(y, month.Value, month.Length + 1);
        }
        var text = tokens[i].Text;
        if (Dotted().Match(text) is { Success: true } dotted && YearOf(dotted.Groups[2].Value) is { } dy && Valid(dotted.Groups[1].Value) is { } dm)
        {
            return new Point(dy, dm, 1);
        }
        if (i + 1 < tokens.Count && tokens[i + 1].Before is "/" or "-" or "." or "–")
        {
            if (Valid(text) is { } m && YearOf(tokens[i + 1].Text) is { } y2) return new Point(y2, m, 2);
            // "2020-05", but "2020-2021" and "2019-11/2020" are something else.
            if (YearOf(text) is { } y3 && tokens[i + 1].Text.Length == 2 && Valid(tokens[i + 1].Text) is { } m3
                && !(i + 2 < tokens.Count && tokens[i + 2].Before == "/")) return new Point(y3, m3, 2);
        }
        return YearOf(text) is { } year ? new Point(year, null, 1) : null;
    }

    private static int? Valid(string month) => month.Length is 1 or 2 && int.TryParse(month, out var m) && m is >= 1 and <= 12 ? m : null;

    private static int? YearOf(string text) => text.Length == 4 && int.TryParse(text, out var y) && y is >= 1950 and <= 2100 ? y : null;

    public static bool IsDash(string before) => before.Any(c => c is '-' or '–' or '—' or '−' or '‒' or '~');

    [GeneratedRegex(@"^(\d{1,2})\.(\d{4})$")]
    private static partial Regex Dotted();
}
