using System.Globalization;
using Sira.Core.Reading;

namespace Sira.Core.Parsing;

/// <summary>What a machine does not find in a CV, although a person might see it.</summary>
public static class ContentFindings
{
    public static List<Finding> Find(ReadDocument document, Cv cv)
    {
        var findings = new List<Finding>();
        var byId = document.Lines.ToDictionary(l => l.Id);
        var first = document.Visible.FirstOrDefault();
        if (cv.Contact.Name.Length == 0) findings.Add(new Finding("contact.noName", Severity.Problem, first?.Id, first?.Page, first?.Box));
        if (cv.Contact.Email is null) findings.Add(new Finding("contact.noEmail", Severity.Problem));
        if (cv.Contact.Phone is null)
        {
            // A phone number has the shape of a line of text. Word files do not say where a picture stands.
            var picture = document.Pictures.FirstOrDefault(p => p.Page == 0 && p.Box.H is > 5 and < 40 && p.Box.W > 3 * p.Box.H);
            findings.Add(picture is null && !document.Pictures.Any(p => p.Box.W == 0)
                ? new Finding("contact.noPhone", Severity.Warning)
                : new Finding("contact.phonePicture", Severity.Problem, null, picture?.Page, picture?.Box));
        }
        if (cv.Jobs.Count == 0) findings.Add(new Finding("jobs.none", Severity.Problem));
        foreach (var job in cv.Jobs)
        {
            var line = byId[job.FirstLine];
            if (job.Period is null)
            {
                findings.Add(new Finding("jobs.noDates", Severity.Problem, line.Id, line.Page, line.Box) { Params = Named(Name(job, line)) });
            }
            else if (job.Period is { YearsOnly: true })
            {
                findings.Add(new Finding("jobs.vagueDates", Severity.Note, line.Id, line.Page, line.Box) { Params = Named(Name(job, line)) });
            }
        }
        foreach (var gap in cv.Gaps.Where(g => g.Months >= 3))
        {
            var line = byId[cv.Jobs[gap.After].FirstLine];
            findings.Add(new Finding("time.gap", Severity.Note, line.Id, line.Page, line.Box) { Params = Span(gap) });
        }
        foreach (var overlap in cv.Overlaps.Where(o => o.Months >= 2))
        {
            var line = byId[cv.Jobs[overlap.After].FirstLine];
            findings.Add(new Finding("time.overlap", Severity.Note, line.Id, line.Page, line.Box) { Params = Span(overlap) });
        }
        if (cv.Personal.Count > 0)
        {
            var line = byId[cv.Personal[0].At.Line];
            findings.Add(new Finding("personal.shown", Severity.Note, line.Id, line.Page, line.Box) { Params = new Dictionary<string, string> { ["kinds"] = string.Join(',', cv.Personal.Select(p => p.Kind).Distinct()) } });
        }
        if (cv.Skills.Count == 0) findings.Add(new Finding("skills.none", Severity.Warning));
        return findings;
    }

    private static string Name(Job job, Line line) => job.Title.Length > 0 ? job.Title : line.Text;

    private static Dictionary<string, string> Named(string text) => new() { ["text"] = text };

    private static Dictionary<string, string> Span(Stretch s) => new()
    {
        ["count"] = s.Months.ToString(CultureInfo.InvariantCulture),
        ["from"] = Period.Show(s.Start),
        ["to"] = Period.Show(s.End),
    };
}
