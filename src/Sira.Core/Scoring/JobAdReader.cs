using Sira.Core.Parsing;
using Sira.Core.Skills;
using Sira.Core.Text;

namespace Sira.Core.Scoring;

/// <summary>Finds the requirements in a job advertisement with rules. Claude does the same a little better.</summary>
public sealed class JobAdReader(SkillGraph graph)
{
    private enum Part { Intro, Must, Nice, Tasks, Ignore }

    public static JobAdReader Default { get; } = new(SkillGraph.Default);

    private static readonly Phrases<Part?> Headings = new(
        (Part.Must, "requirements, required, must have, must haves, must-haves, qualifications, required qualifications, minimum qualifications, required skills, what we need, what you need, what you bring, what we are looking for, who you are, your profile, skills, skills and experience, candidate profile, job requirements, key requirements, essential, المتطلبات, متطلبات الوظيفة, الشروط, المؤهلات, المؤهلات المطلوبة, المهارات المطلوبة, المهارات, ما نبحث عنه, الخبرات المطلوبة, الشروط المطلوبة"),
        (Part.Nice, "nice to have, nice to haves, nice-to-have, preferred, preferred qualifications, preferred skills, bonus, bonus points, good to have, desirable, advantages, it would be a plus, plus, مزايا إضافية, يفضل, مهارات إضافية, ميزة إضافية, المؤهلات المفضلة, من المفضل"),
        (Part.Tasks, "responsibilities, your responsibilities, key responsibilities, duties, duties and responsibilities, what you will do, what you'll do, the role, your role, role, about the role, job description, tasks, your tasks, المسؤوليات, المهام, مهام الوظيفة, المهام والمسؤوليات, الوصف الوظيفي, عن الوظيفة, مهامك"),
        (Part.Ignore, "benefits, what we offer, we offer, perks, salary, salary and benefits, package, about us, about the company, who we are, how to apply, our company, المزايا, ما نقدمه, نقدم, الراتب, الراتب والمزايا, من نحن, عن الشركة, نبذة عن الشركة, طريقة التقديم, للتقديم"));

    private static readonly Phrases<bool> NiceWords = new(
        (true, "nice to have, a plus, is plus, plus point, preferred, preferably, an advantage, advantage, desirable, desired, ideally, bonus, good to have, optional, would be great, beneficial, not required, يفضل, ويفضل, ميزة, ميزة إضافية, أفضلية, الأفضلية, مستحسن, مرغوب, إضافة قوية, يعد إضافة"));

    private static readonly Phrases<bool> MustWords = new(
        (true, "must, required, essential, mandatory, minimum, at least, need, needs, is a must, يجب, مطلوب, ضروري, إلزامي, لا تقل عن, على الأقل, يشترط"));

    // "Experience with C#, and knowledge of Docker": the years stop at the second half.
    private static readonly Phrases<bool> YearsEnd = new(
        (true, "knowledge, familiarity, familiar, understanding, plus, including, ideally, preferably, exposure, معرفة, إلمام, إضافة"));

    private static readonly Phrases<bool> Offered = new((true, "provided, sponsor, sponsored, sponsorship, we provide, توفير, نوفر, على حساب الشركة"));

    private static readonly Phrases<bool> OnlyWords = new(
        (true, "only, national, nationals, nationality, nationalities, candidates, citizens, applicants, preferred, فقط, الجنسية, الجنسيات, مواطن, مواطنين, مواطني, للمواطنين, للجنسين"));

    private static readonly Phrases<string> PersonalDemands = new(
        ("gender", "male, female, males, females, ladies, ذكر, ذكور, أنثى, إناث, نساء, رجال"),
        ("age", "age, aged, years old, years of age, under the age of, عمر, العمر, السن, سن"),
        ("nationality", "uae national, uae nationals, uae citizens, emirati, emiratis, emiratisation, saudization, gcc nationals, arab nationals, western, any nationality, إماراتي, إماراتيين, مواطني الدولة, مواطن إماراتي, سعودي, سعوديين, عربي الجنسية"),
        ("marital", "married, unmarried, single, متزوج, أعزب"), ("religion", "muslim, christian, مسلم"),
        ("looks", "good looking, presentable, attractive, recent photo, photo, attach photo, حسن المظهر, صورة شخصية, صورة حديثة"));

    public JobReading Read(string text)
    {
        var lines = text.Replace("\r", "").Split('\n').Select(l => Normal.Clean(l).Trim()).Where(l => l.Length > 0).ToList();
        var parts = new List<(string Text, Part Part)>();
        var part = Part.Intro;
        foreach (var line in lines)
        {
            var bare = line.TrimStart('•', '-', '*', '·', '–', '▪', '●', ' ');
            var tokens = Tokenizer.Tokenize(bare);
            if (tokens.Count == 0) continue;
            if (HeadingOf(tokens, bare) is { } heading)
            {
                part = heading.Part;
                if (heading.After.Length == 0) continue;
                bare = heading.After;
            }
            foreach (var sentence in Sentences(bare)) parts.Add((sentence, part));
        }
        var headed = parts.Exists(p => p.Part == Part.Must);
        var requirements = new List<Requirement>();
        var leftOut = new List<LeftOut>();
        foreach (var (sentence, own) in parts)
        {
            if (own == Part.Ignore) continue;
            // A short text without headings is one list of requirements.
            Collect(sentence, own == Part.Intro && !headed ? Part.Must : own, requirements, leftOut);
        }
        var title = Title(lines);
        return new JobReading(title, JobReading.Tidy(requirements), [.. leftOut.DistinctBy(l => (l.Kind, l.Quote)).Take(20)]);
    }

    private static (Part Part, string After)? HeadingOf(List<Token> tokens, string line)
    {
        if (Headings.At(tokens, 0) is not { Value: { } part } found) return null;
        if (found.Length == tokens.Count) return (part, "");
        // "Requirements: 3 years ..." on one line.
        if (!tokens[found.Length].Before.Contains(':') || part == Part.Must && tokens.Count - found.Length < 1) return null;
        return (part, line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim());
    }

    private static string Title(List<string> lines)
    {
        foreach (var line in lines.Take(4))
        {
            var tokens = Tokenizer.Tokenize(line);
            if (tokens.Count is > 0 and <= 10 && Words.Titles.AnyIn(tokens))
            {
                var text = line;
                foreach (var label in new[] { "Job title:", "Position:", "Vacancy:", "المسمى الوظيفي:", "الوظيفة:" })
                {
                    if (text.StartsWith(label, StringComparison.OrdinalIgnoreCase)) text = text[label.Length..].Trim();
                }
                return Shorten(text, 90);
            }
        }
        return Shorten(lines.FirstOrDefault() ?? "", 90);
    }

    public static string Shorten(string text, int length) => text.Length <= length ? text : text[..(length - 1)].TrimEnd() + "…";

    private static IEnumerable<string> Sentences(string line)
    {
        var start = 0;
        for (var i = 0; i < line.Length; i++)
        {
            var end = line[i] is ';' or '؛' || line[i] is '.' or '!' or '؟' && (i + 1 == line.Length || line[i + 1] == ' ' && i > 2 && !(char.IsUpper(line[i - 1]) && line[i - 2] is '.' or ' '));
            if (!end) continue;
            if (i > start) yield return line[start..i].Trim();
            start = i + 1;
        }
        if (start < line.Length) yield return line[start..].Trim();
    }

    private void Collect(string sentence, Part part, List<Requirement> requirements, List<LeftOut> leftOut)
    {
        var tokens = Tokenizer.Tokenize(sentence);
        if (tokens.Count == 0) return;
        var quote = Shorten(sentence, 220);
        if (IsPersonal(tokens, quote, leftOut)) return;
        var nice = NiceWords.FindIn(tokens).Select(w => w.From).ToList();
        var must = MustWords.FindIn(tokens).Select(w => w.From).ToList();
        Need NeedAt(int token)
        {
            var usual = part is Part.Must ? Need.Must : Need.Nice;
            if (nice.Count == 0) return part is Part.Tasks or Part.Intro && must.Count > 0 ? Need.Must : usual;
            // "Docker is required, Kubernetes is a plus": only the clause with the word is meant.
            if (must.Count == 0 && !Clauses(tokens).Skip(1).Any()) return Need.Nice;
            var clause = Clauses(tokens).First(c => token >= c.From && token <= c.To);
            if (nice.Exists(n => n >= clause.From && n <= clause.To)) return Need.Nice;
            return must.Count > 0 || part == Part.Must && LanguageOnly(clause) ? Need.Must : Need.Nice;
        }

        bool LanguageOnly((int From, int To) clause) => Words.Languages.FindIn(tokens).Any(l => l.From >= clause.From && l.From <= clause.To);

        if (Words.Licence.FindIn(tokens).ToList() is [var licence, ..])
        {
            requirements.Add(new Requirement { Kind = RequirementKind.Licence, Need = NeedAt(licence.From), Quote = quote });
        }
        if (Words.Visas.FindIn(tokens).ToList() is [var visa, ..] && !Offered.AnyIn(tokens))
        {
            requirements.Add(new Requirement { Kind = RequirementKind.Visa, Need = NeedAt(visa.From), Quote = quote });
        }
        var licensed = requirements.Count > 0 && requirements[^1].Kind == RequirementKind.Licence && requirements[^1].Quote == quote;
        foreach (var (language, level, at) in Languages(tokens))
        {
            requirements.Add(new Requirement { Kind = RequirementKind.Language, Need = NeedAt(at), Language = language, Level = level, Quote = quote });
        }
        var degrees = Words.Degrees.FindIn(tokens).ToList();
        var fields = degrees.Count == 0 ? [] : Words.Fields.FindIn(tokens).Where(f => f.From > degrees[0].From).ToList();
        if (degrees.Count > 0)
        {
            requirements.Add(new Requirement
            {
                Kind = RequirementKind.Degree,
                Need = part == Part.Intro && nice.Count == 0 ? Need.Must : NeedAt(degrees[0].From),
                Degree = degrees.Min(d => d.Value), // "Bachelor's or master's": the lower one is enough.
                Fields = [.. fields.Select(f => f.Value).Distinct()],
                Quote = quote,
            });
        }
        var years = Years(tokens);
        var groups = Groups(tokens, degrees.Count > 0, fields).ToList();
        if (years is { } y)
        {
            var end = tokens.FindIndex(y.To + 1, t => YearsEnd.At([t], 0) is not null);
            if (end < 0) end = tokens.Count;
            var owners = groups.Where(g => g.From > y.To && g.From < end).ToList();
            if (owners.Count == 0) owners = [.. groups.Where(g => g.To < y.From).TakeLast(1)];
            // "5 years as an accountant in construction": the profession is what the years are asked for.
            if (owners.Find(g => g.Skills.Exists(s => graph[s].IsDiscipline)) is { Skills: not null } discipline) owners = [discipline];
            if (owners.Count == 0)
            {
                requirements.Add(new Requirement { Kind = RequirementKind.Experience, Need = part == Part.Intro ? Need.Must : NeedAt(y.From), Years = y.Years, Quote = quote });
            }
            foreach (var g in owners) requirements.Add(Skill(g, y.Years, part == Part.Intro ? Need.Must : NeedAt(g.From)));
            groups = [.. groups.Except(owners)];
        }
        if (licensed) groups.RemoveAll(g => g.Skills is ["driving"]);
        foreach (var g in groups)
        {
            // Outside a list of requirements the name of a profession is only the name of the job.
            if (part is Part.Intro or Part.Tasks && g.Skills.TrueForAll(s => graph[s].IsDiscipline)) continue;
            if (g.Skills.TrueForAll(s => graph[s].Category == "soft"))
            {
                leftOut.Add(new LeftOut("soft", quote));
                continue;
            }
            requirements.Add(Skill(g, null, NeedAt(g.From)));
        }

        Requirement Skill((List<string> Skills, int From, int To) g, int? count, Need need) =>
            new() { Kind = RequirementKind.Skill, Need = need, Skills = g.Skills, Years = count, Quote = quote };
    }

    private static List<(int From, int To)> Clauses(List<Token> tokens)
    {
        var clauses = new List<(int, int)>();
        var from = 0;
        for (var i = 1; i < tokens.Count; i++)
        {
            var cut = tokens[i].Before.IndexOfAny([',', '،', '(', ')', '-', '–', '—']) >= 0 || tokens[i].Text is "but" or "while" or "ولكن" or "بينما";
            if (!cut) continue;
            clauses.Add((from, i - 1));
            from = i;
        }
        clauses.Add((from, tokens.Count - 1));
        return clauses;
    }

    private static bool IsPersonal(List<Token> tokens, string quote, List<LeftOut> leftOut)
    {
        var skills = SkillGraph.Default.FindIn(tokens);
        var licence = Words.Licence.FindIn(tokens).ToList();
        // "UAE labour law" and "Emirati driving licence" are no demands about the person.
        bool Free(int at) => !skills.Exists(s => at >= s.From && at <= s.To) && !licence.Exists(l => at >= l.From && at < l.From + l.Length);
        var found = PersonalDemands.FindIn(tokens).Where(p => Free(p.From)).ToList();
        if (Words.Nationalities.FindIn(tokens).Any(n => Free(n.From)) && OnlyWords.AnyIn(tokens) && !Words.Languages.AnyIn(tokens)) found.Add(("nationality", 0, 1));
        if (IsAgeRange(tokens)) found.Add(("age", 0, 1));
        if (found.Count == 0) return false;
        foreach (var kind in found.Select(f => f.Value).Distinct()) leftOut.Add(new LeftOut(kind, quote));
        // "Male or female, with 3 years of sales experience" still says something about the work.
        return !tokens.Exists(t => t.Text.StartsWith("experience", StringComparison.Ordinal) || t.Text.StartsWith("خبر", StringComparison.Ordinal))
            && skills.Count == 0 && licence.Count == 0;
    }

    /// <summary>"Between 25 and 35 years", with nothing about experience near it.</summary>
    private static bool IsAgeRange(List<Token> tokens)
    {
        var at = tokens.FindIndex(t => t.Text is "between" or "بين" or "from" or "من");
        if (at < 0 || !tokens.Exists(t => Words.Years.At([t], 0) is not null)) return false;
        if (tokens.Exists(t => t.Text.StartsWith("experience", StringComparison.Ordinal) || t.Text.StartsWith("خبر", StringComparison.Ordinal))) return false;
        return tokens.Skip(at + 1).Take(4).Count(t => int.TryParse(t.Text, out var n) && n is >= 18 and <= 65) == 2;
    }

    /// <summary>Skills that stand together: "React or Vue" and "databases such as MySQL, Oracle" ask for one of them.</summary>
    private IEnumerable<(List<string> Skills, int From, int To)> Groups(List<Token> tokens, bool degree, List<(string Value, int From, int Length)> fields)
    {
        var hits = graph.FindIn(tokens, inList: tokens.Count <= 4)
            .Where(h => !(degree && (graph[h.Skill].IsDiscipline || fields.Exists(f => h.From < f.From + f.Length && f.From <= h.To))))
            .Where(h => graph[h.Skill].Category != "language" || Words.Languages.At(tokens, h.From) is null).ToList();
        for (var i = 0; i < hits.Count; i++)
        {
            // A list "A, B or C": its last link says whether one is enough.
            var end = i;
            while (end + 1 < hits.Count && Link(tokens, hits[end], hits[end + 1]) is ',') end++;
            var any = end + 1 < hits.Count && Link(tokens, hits[end], hits[end + 1]) == 'o';
            if (any)
            {
                end++;
                while (end + 1 < hits.Count && Link(tokens, hits[end], hits[end + 1]) == 'o') end++;
                yield return ([.. hits[i..(end + 1)].Select(h => h.Skill).Distinct()], hits[i].From, hits[end].To);
                i = end;
                continue;
            }
            var example = end > i && hits[i].From > 1 && (tokens[hits[i].From - 1].Text is "as" && tokens[hits[i].From - 2].Text == "such" || tokens[hits[i].From - 1].Text is "e.g" or "like" or "مثل");
            if (example)
            {
                yield return ([.. hits[i..(end + 1)].Select(h => h.Skill).Distinct()], hits[i].From, hits[end].To);
                i = end;
                continue;
            }
            yield return ([hits[i].Skill], hits[i].From, hits[i].To);
        }
    }

    /// <summary>What links two skills: ',' a comma, 'o' an "or" or a slash, 'x' anything else.</summary>
    private static char Link(List<Token> tokens, SkillHit a, SkillHit b)
    {
        var next = tokens[a.To + 1];
        if (b.From == a.To + 1)
        {
            if (next.Before.Contains('/')) return 'o';
            return next.Before.Trim() is "," or "،" ? ',' : 'x';
        }
        return b.From == a.To + 2 && next.Text is "or" or "او" ? 'o' : 'x';
    }

    private static IEnumerable<(string Language, LanguageLevel Level, int At)> Languages(List<Token> tokens)
    {
        var names = Words.Languages.FindIn(tokens).ToList();
        var levels = Words.Levels.FindIn(tokens).ToList();
        foreach (var (language, from, length) in names)
        {
            var next = tokens.ElementAtOrDefault(from + length).Text;
            if (next is "curriculum" or "market" or "cuisine" or "speaking" && levels.Count == 0 && names.Count == 0) continue;
            var before = levels.Where(l => l.From < from && from - l.From <= 8).Select(l => (LanguageLevel?)l.Value).LastOrDefault();
            var limit = names.Where(n => n.From > from).Select(n => n.From).DefaultIfEmpty(int.MaxValue).First();
            var behind = levels.Where(l => l.From >= from + length && l.From < limit && l.From - from <= 4).ToList();
            // Arabic puts the adjective behind the language, and so does "English (fluent), Arabic (basic)".
            var after = behind.Count > 0 && (Normal.HasArabic(tokens[from].Raw) || tokens[from + length].Before.IndexOfAny(['(', ':', '-', '–']) >= 0);
            yield return (language, (after ? behind[0].Value : before) ?? (behind.Count > 0 ? behind[0].Value : LanguageLevel.Good), from);
        }
    }

    /// <summary>"3+ years", "2-4 years", "at least three years", "خبرة لا تقل عن خمس سنوات".</summary>
    private static (int Years, int From, int To)? Years(List<Token> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Text is "سنتين" or "سنتان" or "عامين") return (2, i, i);
            if (Words.Years.At(tokens, i) is not { } word) continue;
            for (var k = i - 1; k >= 0 && k >= i - 2; k--)
            {
                var number = Number(tokens[k].Text) ?? (Words.Numbers.At([tokens[k]], 0) is { } n && Words.Years.At([tokens[k]], 0) is null ? n.Value : null);
                if (number is not { } last) continue;
                // "2-4 years" asks for two.
                var first = k > 0 && (Dates.IsDash(tokens[k].Before) || k > 1 && tokens[k - 1].Text is "to" or "الي") ? Number(tokens[tokens[k - 1].Text is "to" or "الي" ? k - 2 : k - 1].Text) : null;
                var years = first is { } f && f < last ? f : last;
                if (years is < 1 or > 25) return null;
                return (years, k, i + word.Length - 1);
            }
        }
        return null;

        static int? Number(string text) => int.TryParse(text.Trim('+'), out var n) ? n : null;
    }
}
