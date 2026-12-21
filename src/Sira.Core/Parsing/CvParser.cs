using Sira.Core.Reading;
using Sira.Core.Skills;
using Sira.Core.Text;

namespace Sira.Core.Parsing;

/// <summary>Turns lines into a CV with structure. Everything it finds points back to the words that say so.</summary>
public sealed partial class CvParser(SkillGraph graph)
{
    private sealed record Row(Line Line, List<Token> Tokens, Section Section, bool Heading, List<FoundPeriod> Periods);

    public static CvParser Default { get; } = new(SkillGraph.Default);

    public Cv Parse(ReadDocument document, DateOnly today)
    {
        var rows = Rows(document, today);
        var contact = ReadContact(rows);
        var personal = ReadPersonal(rows, contact);
        // From here on the name, the contact details and the personal details do not exist. That somebody called
        // Ruby Swift gets no points for two programming languages follows from this line and not from a special case.
        var hidden = personal.Select(p => p.At).Concat(contact.At).ToList();
        var jobs = ReadJobs(rows);
        var (gaps, overlaps) = Timeline(jobs);
        var facts = ReadFacts(rows);
        return new Cv
        {
            AsOf = today,
            Arabic = rows.Count(r => r.Line.Rtl) * 2 > rows.Count,
            Contact = contact,
            Personal = personal,
            Jobs = jobs,
            Education = ReadEducation(rows, today),
            Languages = ReadLanguages(rows, hidden),
            Skills = ReadSkills(rows, jobs, [.. hidden, .. EmployerNames(rows, jobs)]),
            Visa = facts.Visa,
            VisaAt = facts.VisaAt,
            LicenceAt = facts.LicenceAt,
            Notice = facts.Notice,
            Gaps = gaps,
            Overlaps = overlaps,
            Months = Period.Union(jobs.Where(j => j.Period is not null).Select(j => j.Period!.Value)),
            Sections = rows.ToDictionary(r => r.Line.Id, r => r.Section),
            HeadingLines = rows.Where(r => r.Heading).Select(r => r.Line.Id).ToHashSet(),
        };
    }

    private static List<Row> Rows(ReadDocument document, DateOnly today)
    {
        var rows = new List<Row>();
        var seen = new Dictionary<(int Page, int Block), (Section Section, Box Box)>();
        (int Page, int Block)? block = null;
        var current = Section.Header;
        foreach (var line in document.Lines)
        {
            if (line.Hidden is not null) continue;
            var tokens = Tokenizer.Tokenize([.. line.Words.Select(w => w.Text)]);
            if (tokens.Count == 0) continue;
            var own = (line.Page, line.Block);
            if (block is { } before && before != own) current = SectionOfNewBlock(before, line);
            block = own;
            var heading = HeadingOf(line, tokens);
            if (heading is { } found) current = found;
            seen[own] = (current, seen.TryGetValue(own, out var old) ? old.Box.Union(line.Box) : line.Box);
            rows.Add(new Row(line, tokens, current, heading is not null, Dates.FindPeriods(tokens, today)));
        }
        return rows;

        // A new column starts afresh. On a new page a column goes on with what stood in the same place, and under a
        // heading that runs across both columns the text goes on in the block below it.
        Section SectionOfNewBlock((int Page, int Block) before, Line line)
        {
            if (line.Page > before.Page)
            {
                return seen.Where(s => s.Key.Page == line.Page - 1 && Beside(s.Value.Box, line.Box)).OrderByDescending(s => s.Key.Block)
                    .Select(s => s.Value.Section).DefaultIfEmpty(current).First();
            }
            if (line.Source is LineSource.Header or LineSource.Footer or LineSource.TextBox) return Section.Header;
            var above = seen[before];
            return line.Source == LineSource.Table || above.Box.Bottom <= line.Box.Y + 4 && Beside(above.Box, line.Box) ? current : Section.Header;
        }

        static bool Beside(Box a, Box b) => a.X < b.Right && b.X < a.Right;
    }

    private static Section? HeadingOf(Line line, List<Token> tokens)
    {
        if (tokens.Count > 6 || line.Bullet) return null;
        if (Words.Headings.Whole(tokens) is { } whole) return whole;
        // "Skills & tools" or "Experience (5 years)", but not "Languages: Arabic, English" with its value beside it.
        if (Words.Headings.At(tokens, 0) is not { } start || tokens.Count > start.Length + 3) return null;
        var rest = tokens[start.Length].Before;
        return rest.Contains('(') || rest.Contains('&') || rest.Contains('/') ? start.Value : null;
    }

    /// <summary>A value ends at the next label, at a bar or bullet, or with the line.</summary>
    private static int ValueEnd(List<Token> tokens, int from)
    {
        var end = Math.Min(from, tokens.Count - 1);
        for (var i = from + 1; i < tokens.Count && i - from < 6; i++)
        {
            if (tokens[i].Before.IndexOfAny(['|', '•', '·', ';']) >= 0) break;
            if (Words.PersonalLabels.At(tokens, i) is not null || Words.FactLabels.At(tokens, i) is not null) break;
            end = i;
        }
        return end;
    }

    private static bool Covers(Mark mark, int line, int word) => mark.Line == line && mark.From <= word && mark.To >= word;

    /// <summary>Who drove a van for "Example Logistics" is no logistics expert: the name of an employer proves nothing.</summary>
    private static IEnumerable<Mark> EmployerNames(List<Row> rows, List<Job> jobs)
    {
        foreach (var job in jobs.Where(j => j.Employer.Length > 0))
        {
            var name = Tokenizer.Tokenize(job.Employer).Select(t => t.Text).ToList();
            foreach (var row in rows.Where(r => r.Line.Id >= job.FirstLine && r.Line.Id <= job.HeadLine))
            {
                for (var i = 0; i + name.Count <= row.Tokens.Count; i++)
                {
                    if (!row.Tokens.Skip(i).Take(name.Count).Select(t => t.Text).SequenceEqual(name)) continue;
                    yield return new Mark(row.Line.Id, row.Tokens[i].Word, row.Tokens[i + name.Count - 1].Word);
                    break;
                }
            }
        }
    }

    private List<SkillUse> ReadSkills(List<Row> rows, List<Job> jobs, List<Mark> hidden)
    {
        var uses = new List<SkillUse>();
        foreach (var para in rows.GroupBy(r => r.Line.Para))
        {
            var first = para.First();
            if (first.Heading || first.Section == Section.Languages) continue;
            // One stream of words for the whole paragraph: "Entity" can end a line and "Framework" begin the next.
            var words = new List<string>();
            var at = new List<(int Line, int Word)>();
            foreach (var line in para.Select(r => r.Line))
            {
                for (var i = 0; i < line.Words.Count; i++)
                {
                    words.Add(hidden.Exists(m => Covers(m, line.Id, i)) ? "|" : line.Words[i].Text);
                    at.Add((line.Id, i));
                }
            }
            var job = first.Section == Section.Experience ? jobs.Find(j => first.Line.Id >= j.FirstLine && first.Line.Id <= j.LastLine) : null;
            var place = first.Section switch
            {
                Section.Experience when job is not null => Place.Job,
                Section.Projects => Place.Project,
                Section.Certificates => Place.Certificate,
                Section.Education => Place.Education,
                Section.Skills => Place.List,
                _ => Place.Summary,
            };
            var tokens = Tokenizer.Tokenize(words);
            foreach (var hit in graph.FindIn(tokens, first.Section == Section.Skills))
            {
                var marks = new List<Mark>();
                for (var w = tokens[hit.From].Word; w <= tokens[hit.To].Word; w++)
                {
                    var (line, word) = at[w];
                    if (marks.Count > 0 && marks[^1].Line == line) marks[^1] = marks[^1] with { To = word };
                    else marks.Add(new Mark(line, word, word));
                }
                uses.Add(new SkillUse(hit.Skill, place, job?.Index, marks));
            }
        }
        return uses;
    }
}
