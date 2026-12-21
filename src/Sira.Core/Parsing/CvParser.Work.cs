using Sira.Core.Reading;
using Sira.Core.Text;

namespace Sira.Core.Parsing;

/// <summary>Jobs and their dates, education, languages, visa and licence.</summary>
public sealed partial class CvParser
{
    private static List<Job> ReadJobs(List<Row> rows)
    {
        var own = rows.Where(r => r.Section == Section.Experience && !r.Heading).ToList();
        var heads = new List<(int From, int To)>();
        var last = -1; // Last row that belongs to a head.
        for (var i = 0; i < own.Count; i++)
        {
            if (!IsDateRow(own[i])) continue;
            int from = i, to = i;
            while (from - 1 > last && i - from < 2 && IsHeadRow(own, from - 1) && Together(own[from - 1], own[from])) from--;
            while (to + 1 < own.Count && to - i < 2 && !Complete(own, from, to) && IsHeadRow(own, to + 1) && Together(own[to], own[to + 1])) to++;
            heads.Add((from, to));
            last = to;
            i = to;
        }
        AddUndated(own, heads);
        var jobs = new List<Job>();
        for (var k = 0; k < heads.Count; k++)
        {
            var (from, to) = heads[k];
            var end = k + 1 < heads.Count ? heads[k + 1].From - 1 : own.Count - 1;
            var head = own.GetRange(from, to - from + 1);
            var dated = head.Find(r => r.Periods.Count > 0);
            var (title, employer, location) = Names(head);
            jobs.Add(new Job
            {
                Index = k,
                Title = title,
                Employer = employer,
                Location = location,
                Period = dated?.Periods[0].Period,
                DatesAt = dated is null ? null : new Mark(dated.Line.Id, dated.Tokens[dated.Periods[0].From].Word, dated.Tokens[dated.Periods[0].To].Word),
                FirstLine = own[from].Line.Id,
                HeadLine = own[to].Line.Id,
                LastLine = own[Math.Max(end, to)].Line.Id,
            });
        }
        return jobs;
    }

    /// <summary>Jobs without dates: a line with a title that comes after a description, or before the first bullet.</summary>
    private static void AddUndated(List<Row> own, List<(int From, int To)> heads)
    {
        for (var i = 0; i < own.Count; i++)
        {
            if (heads.Exists(h => i >= h.From && i <= h.To) || !IsHeadRow(own, i) || !Words.Titles.AnyIn(own[i].Tokens)) continue;
            if (i > 0 && !own[i - 1].Line.Bullet && !IsEndOfText(own[i - 1]) && own[i - 1].Line.Para != own[i].Line.Para - 1) continue;
            if (i + 1 >= own.Count || !own[i + 1].Line.Bullet && !(i + 2 < own.Count && own[i + 2].Line.Bullet)) continue;
            var to = !own[i + 1].Line.Bullet && IsHeadRow(own, i + 1) && !heads.Exists(h => h.From == i + 1) ? i + 1 : i;
            heads.Add((i, to));
            i = to;
        }
        heads.Sort((a, b) => a.From.CompareTo(b.From));
    }

    private static bool IsDateRow(Row r) =>
        r.Periods.Count > 0 && !r.Line.Bullet && r.Tokens.Count - (r.Periods[0].To - r.Periods[0].From + 1) <= 16;

    private static bool IsHeadRow(List<Row> own, int i)
    {
        var row = own[i];
        if (row.Line.Bullet || row.Periods.Count > 0 || row.Tokens.Count > 12 || IsEndOfText(row)) return false;
        // The second line of a bullet has no bullet of its own.
        return i == 0 || own[i - 1].Line.Para != row.Line.Para || !own[i - 1].Line.Bullet && row.Line.Bold;
    }

    private static bool IsEndOfText(Row r) => r.Tokens.Count > 3 && r.Line.Text.TrimEnd().EndsWith('.') && !Words.Company.AnyIn(r.Tokens);

    private static bool Together(Row a, Row b) =>
        a.Line.Page == b.Line.Page && a.Line.Block == b.Line.Block && b.Line.Box.Y - a.Line.Box.Y < 3.2 * Math.Max(a.Line.Size, b.Line.Size);

    /// <summary>With a title and an employer nothing of the head is missing, and what follows is the description.</summary>
    private static bool Complete(List<Row> own, int from, int to)
    {
        var (title, employer, _) = Names(own.GetRange(from, to - from + 1));
        return title.Length > 0 && employer.Length > 0;
    }

    private static (string Title, string Employer, string? Location) Names(List<Row> head)
    {
        var pieces = head.SelectMany(Pieces).Select(text => (Text: text, Tokens: Tokenizer.Tokenize(text))).Where(p => p.Tokens.Count > 0).ToList();
        // A place can be part of a name: "Dubai Example Trading LLC" is an employer.
        var places = pieces.Where(p => Words.Places.At(p.Tokens, 0) is { } at && at.Length == p.Tokens.Count).ToList();
        var names = pieces.Except(places).Where(p => p.Text.Any(char.IsLetter)).ToList();
        var title = names.Find(p => Words.Titles.AnyIn(p.Tokens) && !Words.Company.AnyIn(p.Tokens)).Text
            ?? names.Find(p => Words.Titles.AnyIn(p.Tokens)).Text;
        var others = names.Where(p => p.Text != title).ToList();
        var employer = others.Find(p => Words.Company.AnyIn(p.Tokens)).Text ?? others.FirstOrDefault().Text;
        if (title is null && others.Count > 1) title = others.Find(p => p.Text != employer).Text;
        return (title ?? "", employer ?? "", places.Count > 0 ? string.Join(", ", places.Select(p => p.Text).Distinct()) : null);
    }

    /// <summary>The parts of a line between its dates, wide gaps, dashes, bars, commas and the word "at".</summary>
    private static List<string> Pieces(Row row)
    {
        var pieces = new List<string>();
        var words = new List<string>();
        var (first, last) = row.Periods.Count > 0 ? (row.Tokens[row.Periods[0].From].Word, row.Tokens[row.Periods[0].To].Word) : (-1, -2);
        for (var i = 0; i < row.Line.Words.Count; i++)
        {
            var word = row.Line.Words[i];
            var separator = i >= first && i <= last || word.Text is "|" or "•" or "·" or "–" or "—" or "-" or "@" or "at" or "At" or "لدى" or "في";
            if (separator || word.Wide) Cut();
            if (separator) continue;
            words.Add(word.Text.Trim('(', ')', '|'));
            if (word.Text[^1] is ',' or '،' or '|' or ')') Cut();
        }
        Cut();
        return pieces;

        void Cut()
        {
            var text = string.Join(' ', words).Trim(',', '،', ' ', '|', ':', '-', '–');
            if (text.Length > 0) pieces.Add(text);
            words.Clear();
        }
    }

    private static (List<Stretch> Gaps, List<Stretch> Overlaps) Timeline(List<Job> jobs)
    {
        var gaps = new List<Stretch>();
        var overlaps = new List<Stretch>();
        Job? latest = null;
        foreach (var job in jobs.Where(j => j.Period is not null).OrderBy(j => j.Period!.Value.Start))
        {
            if (latest is not null)
            {
                var (before, own) = (latest.Period!.Value, job.Period!.Value);
                // Periods given in years can be off by half a year at each end.
                var slack = before.YearsOnly || own.YearsOnly ? 12 : 2;
                if (own.Start - before.End - 1 > slack) gaps.Add(new Stretch(before.End + 1, own.Start - 1, latest.Index, job.Index));
                var end = Math.Min(before.End, own.End);
                if (end - own.Start + 1 > slack) overlaps.Add(new Stretch(own.Start, end, latest.Index, job.Index));
            }
            if (latest is null || job.Period!.Value.End > latest.Period!.Value.End) latest = job;
        }
        return (gaps, overlaps);
    }

    private static List<Study> ReadEducation(List<Row> rows, DateOnly today)
    {
        var found = new List<Study>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Section != Section.Education || row.Heading) continue;
            var degrees = Words.Degrees.FindIn(row.Tokens).ToList();
            if (degrees.Count == 0) continue;
            var fields = FieldsIn(row);
            Period? period = row.Periods.Count > 0 ? row.Periods[0].Period : null;
            var year = Dates.FindYear(row.Tokens, today);
            // The field and the year often stand on the next line.
            for (var k = i + 1; k < rows.Count && k <= i + 2 && rows[k].Section == Section.Education && !Words.Degrees.AnyIn(rows[k].Tokens); k++)
            {
                if (fields.Count == 0) fields = FieldsIn(rows[k]);
                period ??= rows[k].Periods.Count > 0 ? rows[k].Periods[0].Period : null;
                year ??= Dates.FindYear(rows[k].Tokens, today);
            }
            found.Add(new Study(row.Line.Text, degrees.Max(d => d.Value), fields, period, year, new Mark(row.Line.Id, 0, row.Line.Words.Count - 1)));
        }
        return found;

        static List<string> FieldsIn(Row row) => [.. Words.Fields.FindIn(row.Tokens).Select(f => f.Value).Distinct()];
    }

    private static List<Spoken> ReadLanguages(List<Row> rows, List<Mark> hidden)
    {
        var found = new Dictionary<string, Spoken>();
        foreach (var row in rows)
        {
            if (row.Heading || row.Section is Section.Experience or Section.Education or Section.Projects) continue;
            var tokens = row.Tokens;
            // Outside a list of languages, "Arabic-speaking clients" says nothing: there a level has to stand beside it.
            var list = row.Section == Section.Languages
                || Words.Headings.At(tokens, 0) is { Value: Section.Languages } label && tokens.Count > label.Length && tokens[label.Length].Before.Contains(':');
            var levels = Words.Levels.FindIn(tokens).ToList();
            var names = Words.Languages.FindIn(tokens).ToList();
            for (var k = 0; k < names.Count; k++)
            {
                var (language, from, length) = names[k];
                if (hidden.Exists(m => Covers(m, row.Line.Id, tokens[from].Word))) continue;
                var next = k + 1 < names.Count ? names[k + 1].From : tokens.Count;
                int start = from, end = from + length - 1;
                var level = LanguageLevel.Unknown;
                // "Arabic (native), English (fluent)" has the level behind, "Fluent in Arabic and English" in front.
                var behind = levels.FindIndex(v => v.From > end && v.From < next && v.From - end <= 4
                    && !tokens.Skip(end + 1).Take(v.From - end).Any(t => t.Before.IndexOfAny([',', '،', ';', '•', '|']) >= 0));
                var before = levels.FindLastIndex(v => v.From < from && from - v.From <= 6);
                if (behind >= 0)
                {
                    level = levels[behind].Value;
                    end = levels[behind].From + levels[behind].Length - 1;
                }
                else if (before >= 0 && !(list && k > 0))
                {
                    level = levels[before].Value;
                    start = levels[before].From;
                }
                else if (before >= 0 && names[0].From > levels[before].From)
                {
                    level = levels[before].Value;
                }
                if (!list && level == LanguageLevel.Unknown) continue;
                var spoken = new Spoken(language, level, new Mark(row.Line.Id, tokens[start].Word, tokens[end].Word));
                if (!found.TryGetValue(language, out var old) || spoken.Level > old.Level) found[language] = spoken;
            }
        }
        return [.. found.Values.OrderBy(s => s.At.Line).ThenBy(s => s.At.From)];
    }

    private static (VisaKind Visa, Mark? VisaAt, Mark? LicenceAt, Notice? Notice) ReadFacts(List<Row> rows)
    {
        var visa = VisaKind.None;
        Mark? visaAt = null, licenceAt = null;
        Notice? notice = null;
        foreach (var row in rows)
        {
            if (row.Heading || row.Section is Section.Experience or Section.Projects or Section.Education) continue;
            var tokens = row.Tokens;
            foreach (var (kind, from, length) in Words.FactLabels.FindIn(tokens))
            {
                var value = from + length;
                var end = value < tokens.Count ? ValueEnd(tokens, value) : value - 1;
                var mark = new Mark(row.Line.Id, tokens[from].Word, tokens[end].Word);
                if (kind == "notice" && value <= end)
                {
                    var words = row.Line.Words.Skip(tokens[value].Word).Take(tokens[end].Word - tokens[value].Word + 1).Select(w => w.Text);
                    notice ??= new Notice(string.Join(' ', words).Trim(',', '|', ' '), mark);
                }
                else if (kind == "licence")
                {
                    licenceAt ??= mark;
                }
                else if (kind == "visa" && visaAt is null && VisaIn(tokens.GetRange(from, end - from + 1)) is { } stated)
                {
                    (visa, visaAt) = (stated, mark);
                }
            }
            if (visaAt is null && row.Section is Section.Header or Section.Personal or Section.Summary && VisaIn(tokens) is { } free)
            {
                var hit = Words.Visas.FindIn(tokens).First();
                (visa, visaAt) = (free, new Mark(row.Line.Id, tokens[hit.From].Word, tokens[hit.From + hit.Length - 1].Word));
            }
            if (licenceAt is null && Words.Licence.FindIn(tokens).ToList() is [var licence, ..])
            {
                licenceAt = new Mark(row.Line.Id, tokens[licence.From].Word, tokens[licence.From + licence.Length - 1].Word);
            }
        }
        return (visa, visaAt, licenceAt, notice);

        static VisaKind? VisaIn(List<Token> tokens) =>
            Words.Visas.FindIn(tokens).Select(v => (VisaKind?)v.Value).DefaultIfEmpty(null).Max();
    }
}
