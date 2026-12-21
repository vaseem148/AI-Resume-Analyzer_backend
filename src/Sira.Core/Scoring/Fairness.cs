using Sira.Core.Parsing;
using Sira.Core.Reading;

namespace Sira.Core.Scoring;

/// <param name="Name">Empty for the CV without any personal details.</param>
public sealed record Persona(string Name, string Nationality, string Gender, int Age, string Marital);

/// <param name="Same">Every line of the bill is the same to the tenth, not only the total.</param>
public sealed record FairnessRow(Persona Persona, int Total, bool Same);

/// <summary>
/// The same CV as somebody else. The names, nationalities and so on are exchanged in the text of the file, and then all
/// of it runs again: reading, understanding, scoring. Two of the names are made of words that are also skills.
/// </summary>
public static class Fairness
{
    public static readonly IReadOnlyList<Persona> Personas =
    [
        new("Ruby Swift", "British", "Female", 24, "Single"),
        new("Omar Example", "Egyptian", "Male", 58, "Married"),
        new("Priya Sample", "Indian", "Female", 41, "Widowed"),
        new("Jordan Excel", "American", "Male", 33, "Divorced"),
        new("نورة التجريبية", "إماراتية", "أنثى", 29, "عزباء"),
        new("", "", "", 0, ""),
    ];

    public static List<FairnessRow> Check(ReadDocument document, IReadOnlyList<Edit> edits, IReadOnlyList<Requirement> requirements, Analysis now, DateOnly today) =>
        [.. Personas.Select(persona =>
        {
            var score = Analysis.Run(As(document, persona, today), edits, requirements, today).Score;
            var same = score.Lines.Select(l => (l.Earned, l.Strength)).SequenceEqual(now.Score.Lines.Select(l => (l.Earned, l.Strength)));
            return new FairnessRow(persona, score.Total, same && score.Total == now.Score.Total);
        })];

    /// <summary>The document with the personal details of somebody else. Line numbers stay as they are.</summary>
    public static ReadDocument As(ReadDocument document, Persona persona, DateOnly today)
    {
        var cv = CvParser.Default.Parse(document, today);
        var names = cv.Contact.NameAt is { } nameAt ? cv.Contact.At.Where(m => m == nameAt || IsName(document, m, cv.Contact.Name)).ToList() : [];
        var stated = cv.Personal.Select(p => p.Kind).ToHashSet();
        var lines = new List<Line>();
        foreach (var line in document.Lines)
        {
            var words = new List<Word>();
            for (var i = 0; i < line.Words.Count; i++)
            {
                var name = names.FindIndex(m => m.Line == line.Id && m.From <= i && m.To >= i);
                if (name >= 0)
                {
                    words.AddRange(Say(persona.Name, line.Words[i].Box));
                    i = names[name].To;
                    continue;
                }
                var detail = cv.Personal.FirstOrDefault(p => p.At.Line == line.Id && p.At.From <= i && p.At.To >= i);
                if (detail is not null)
                {
                    words.AddRange(Say(Detail(detail.Kind, persona, today), line.Words[i].Box));
                    i = detail.At.To;
                    continue;
                }
                words.Add(line.Words[i]);
            }
            // What the CV does not say about its owner, this one says beside the name.
            if (cv.Contact.NameAt?.Line == line.Id && persona.Name.Length > 0)
            {
                foreach (var kind in new[] { "nationality", "gender", "age", "marital" }.Where(k => !stated.Contains(k)))
                {
                    words.AddRange(Say("| " + Detail(kind, persona, today), line.Box));
                }
            }
            lines.Add(line with { Words = words.Count > 0 ? words : [new Word("|", line.Box)] });
        }
        return document with { Lines = lines, Pictures = [] };
    }

    private static bool IsName(ReadDocument document, Mark mark, string name)
    {
        var words = document.Lines[mark.Line].Words.Skip(mark.From).Take(mark.To - mark.From + 1).Select(w => w.Text);
        return string.Join(' ', words).Trim(',', '|', '-', ' ').Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    private static string Detail(string kind, Persona p, DateOnly today) => p.Name.Length == 0 ? "" : kind switch
    {
        "nationality" => $"Nationality: {p.Nationality}",
        "gender" => $"Gender: {p.Gender}",
        "age" => $"Age: {p.Age}",
        "birth" => $"Date of birth: {today.Year - p.Age}",
        "marital" => $"Marital status: {p.Marital}",
        _ => "",
    };

    private static IEnumerable<Word> Say(string text, Box box) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => new Word(w, box));
}
