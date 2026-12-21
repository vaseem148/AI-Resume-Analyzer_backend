using System.Globalization;

namespace Sira.Core.Reading;

/// <summary>What the layout of a file does to programs that read it.</summary>
internal static class Layout
{
    public static List<Finding> Findings(ReadDocument document, int unreadable, int rotated)
    {
        var findings = new List<Finding>();
        var mixed = document.Plain.Count(p => p.Mixed);
        if (mixed > 0)
        {
            findings.Add(new Finding(document.Kind == FileKind.Docx ? "layout.table" : "layout.columns", Severity.Warning)
            {
                Params = new Dictionary<string, string> { ["count"] = Text(mixed) },
            });
        }
        foreach (var group in document.Lines.Where(l => l.Hidden is not null).GroupBy(l => l.Hidden!.Value))
        {
            var words = string.Join(' ', group.Select(l => l.Text));
            findings.Add(new Finding("hidden." + Camel(group.Key.ToString()), Severity.Problem, group.First().Id, group.First().Page, group.First().Box)
            {
                Params = new Dictionary<string, string> { ["text"] = words.Length > 240 ? words[..240] + "…" : words },
            });
        }
        if (unreadable > 0)
        {
            findings.Add(new Finding("layout.fonts", unreadable > 20 ? Severity.Problem : Severity.Note)
            {
                Params = new Dictionary<string, string> { ["count"] = Text(unreadable) },
            });
        }
        if (rotated > 0) findings.Add(new Finding("layout.rotated", Severity.Warning) { Params = new Dictionary<string, string> { ["count"] = Text(rotated) } });
        foreach (var (source, code) in new[]
        {
            (LineSource.Header, "layout.header"), (LineSource.Footer, "layout.footer"), (LineSource.TextBox, "layout.textBox"),
        })
        {
            if (document.Visible.FirstOrDefault(l => l.Source == source) is { } line)
            {
                findings.Add(new Finding(code, Severity.Warning, line.Id, line.Page, line.Box)
                {
                    Params = new Dictionary<string, string> { ["text"] = line.Text },
                });
            }
        }
        if (document.Pages.Count > 3) findings.Add(new Finding("layout.long", Severity.Note) { Params = new Dictionary<string, string> { ["count"] = Text(document.Pages.Count) } });
        return findings;
    }

    private static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Camel(string s) => char.ToLowerInvariant(s[0]) + s[1..];
}
