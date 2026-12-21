using Sira.Core.Text;

namespace Sira.Core.Skills;

public sealed record Skill(string Id, string Name, string Arabic, string Category, IReadOnlyList<string> Implies, IReadOnlyList<string> Related)
{
    public bool IsCertificate => Category == "certificate";
    public bool IsDiscipline => Category == "discipline";
}

/// <param name="From">Index of the first token.</param>
/// <param name="To">Index of the last token.</param>
public readonly record struct SkillHit(string Skill, int From, int To);

/// <summary>
/// The skills that Sira knows, with their spellings in two languages and how they relate: who has worked with
/// Entity Framework has worked with an ORM, and PostgreSQL is close to MySQL but not the same.
/// </summary>
public sealed class SkillGraph
{
    private enum Need { None, Case, Context }

    private readonly record struct Spelling(string[] Tokens, string[] Raw, string Skill, Need Need);

    private readonly Dictionary<string, Skill> _skills = [];
    private readonly Dictionary<string, List<Spelling>> _byFirst = [];
    private readonly Dictionary<string, IReadOnlySet<string>> _closure = [];

    public static SkillGraph Default { get; } = Load();

    public IReadOnlyCollection<Skill> All => _skills.Values;

    public int Spellings => _byFirst.Values.Sum(l => l.Count);

    public Skill this[string id] => _skills[id];

    public Skill? Find(string id) => _skills.GetValueOrDefault(id);

    /// <summary>The skill and everything that it proves.</summary>
    public IReadOnlySet<string> Proves(string id) => _closure[id];

    public bool AreRelated(string a, string b) => _skills[a].Related.Contains(b) || _skills[b].Related.Contains(a);

    /// <summary>Skills in a text. The longest spelling wins: "React Native" is not also "React".</summary>
    /// <param name="inList">In a list of skills "Go" and "R" are languages; in a sentence they need a neighbour.</param>
    public List<SkillHit> FindIn(IReadOnlyList<Token> tokens, bool inList = false)
    {
        var hits = new List<SkillHit>();
        var unsure = new List<SkillHit>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!_byFirst.TryGetValue(tokens[i].Text, out var spellings)) continue;
            foreach (var s in spellings)
            {
                if (!Matches(tokens, i, s)) continue;
                var hit = new SkillHit(s.Skill, i, i + s.Tokens.Length - 1);
                if (s.Need == Need.Context && !inList) unsure.Add(hit);
                else hits.Add(hit);
                i = hit.To;
                break;
            }
        }
        // "Built services in Go and Kafka": the neighbour says that Go is a language here.
        foreach (var hit in unsure)
        {
            if (hits.Any(h => Near(tokens, h, hit)) || EndsPhrase(tokens, hit)) hits.Add(hit);
        }
        hits.Sort((a, b) => a.From.CompareTo(b.From));
        return hits;
    }

    /// <summary>The skill that a short name stands for, if it stands for one.</summary>
    public Skill? Lookup(string name)
    {
        var tokens = Tokenizer.Tokenize(name);
        var hits = FindIn(tokens, inList: true);
        return hits.Count == 1 && hits[0].From == 0 && hits[0].To == tokens.Count - 1 ? _skills[hits[0].Skill] : null;
    }

    private static bool Near(IReadOnlyList<Token> tokens, SkillHit a, SkillHit b)
    {
        var (first, second) = a.From < b.From ? (a, b) : (b, a);
        var between = second.From - first.To - 1;
        if (between > 1) return false;
        for (var i = first.To + 1; i <= second.From; i++)
        {
            if (tokens[i].Before.Contains('.') || tokens[i].Before.Contains(';')) return false;
        }
        return between == 0
            ? tokens[second.From].Before.IndexOfAny([',', '/', '|', '،', '•', '·', '&', '(']) >= 0
            : tokens[first.To + 1].Text is "and" or "or" or "with" or "او";
    }

    /// <summary>"Built the admin pages in React." But "opened in Spring" is a season.</summary>
    private static bool EndsPhrase(IReadOnlyList<Token> tokens, SkillHit hit) =>
        hit.From > 1 && tokens[hit.From - 1].Text is ("in" or "using") && tokens[hit.From].Before.Trim().Length == 0 && tokens[hit.From].Raw != "Spring"
        && (hit.To == tokens.Count - 1 || tokens[hit.To + 1].Before.IndexOfAny([',', '.', ';', ')']) >= 0);

    private static bool Matches(IReadOnlyList<Token> tokens, int at, Spelling s)
    {
        if (at + s.Tokens.Length > tokens.Count) return false;
        for (var k = 0; k < s.Tokens.Length; k++)
        {
            if (tokens[at + k].Text != s.Tokens[k]) return false;
            if (s.Need != Need.None && !tokens[at + k].Raw.Equals(s.Raw[k], StringComparison.Ordinal)) return false;
            // A full stop or a comma ends a name: "in React. Native speaker" is not React Native.
            if (k > 0 && tokens[at + k].Before.IndexOfAny(['.', ',', ';', '،', '|', '(', ')', ':']) >= 0) return false;
        }
        return true;
    }

    private static SkillGraph Load()
    {
        var assembly = typeof(SkillGraph).Assembly;
        return Parse(string.Join('\n', assembly.GetManifestResourceNames().Where(n => n.EndsWith(".skills", StringComparison.Ordinal)).Order().Select(name =>
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            return reader.ReadToEnd();
        })));
    }

    public static SkillGraph Parse(string text)
    {
        var graph = new SkillGraph();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split('|');
            if (parts.Length != 6) throw new FormatException($"Six parts expected: {line}");
            var arabic = parts[3].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var links = parts[5].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var skill = new Skill(parts[0], parts[1], arabic.FirstOrDefault() ?? parts[1], parts[4],
                [.. links.Where(l => l[0] == '>').Select(l => l[1..])], [.. links.Where(l => l[0] == '~').Select(l => l[1..])]);
            graph._skills.Add(skill.Id, skill);
            var others = parts[2].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            // A name that is an ordinary word too is listed among the spellings with its condition.
            if (!others.Exists(o => o[0] is '?' or '=' && o[1..] == skill.Name)) others.Add(skill.Name);
            foreach (var spelling in others.Concat(arabic)) graph.Add(spelling, skill.Id);
        }
        foreach (var skill in graph._skills.Values)
        {
            foreach (var link in skill.Implies.Concat(skill.Related))
            {
                if (!graph._skills.ContainsKey(link)) throw new FormatException($"{skill.Id} points to {link}, which does not exist.");
            }
            graph._closure[skill.Id] = graph.Close(skill.Id);
        }
        foreach (var list in graph._byFirst.Values) list.Sort((a, b) => b.Tokens.Length.CompareTo(a.Tokens.Length));
        return graph;
    }

    private void Add(string spelling, string skill)
    {
        var need = spelling[0] switch { '=' => Need.Case, '?' => Need.Context, _ => Need.None };
        var tokens = Tokenizer.Tokenize(need == Need.None ? spelling : spelling[1..]);
        if (tokens.Count == 0) return;
        if (!_byFirst.TryGetValue(tokens[0].Text, out var list)) _byFirst[tokens[0].Text] = list = [];
        var entry = new Spelling([.. tokens.Select(t => t.Text)], [.. tokens.Select(t => t.Raw)], skill, need);
        if (!list.Exists(s => s.Tokens.SequenceEqual(entry.Tokens))) list.Add(entry);
    }

    private HashSet<string> Close(string id)
    {
        var seen = new HashSet<string> { id };
        var queue = new Queue<string>([id]);
        while (queue.TryDequeue(out var next))
        {
            foreach (var implied in _skills[next].Implies)
            {
                if (seen.Add(implied)) queue.Enqueue(implied);
            }
        }
        return seen;
    }
}
