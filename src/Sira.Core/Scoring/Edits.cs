using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Text;

namespace Sira.Core.Scoring;

public enum EditKind { Replace, Insert }

/// <param name="Line">A line of the file as it was read. A replacement takes the place of its whole paragraph.</param>
/// <param name="Bullet">An inserted line is a bullet point, as in the description of a job.</param>
public sealed record Edit(int Line, EditKind Kind, string Text, bool Bullet = false);

/// <param name="Origin">For each new line, the line of the file that it was, or that it stands behind.</param>
/// <param name="Changed">New lines that an edit wrote, with the index of the edit.</param>
public sealed record EditedDocument(ReadDocument Document, IReadOnlyList<int> Origin, IReadOnlyDictionary<int, int> Changed);

public static class Edits
{
    /// <summary>The CV with changes in it. The file itself is never changed; the changes lie on top.</summary>
    public static EditedDocument Apply(ReadDocument document, IReadOnlyList<Edit> edits)
    {
        var lines = new List<Line>();
        var origin = new List<int>();
        var changed = new Dictionary<int, int>();
        var para = 0;
        foreach (var group in document.Lines.GroupBy(l => l.Para))
        {
            var own = group.ToList();
            var index = Find(EditKind.Replace, l => own.Exists(o => o.Id == l));
            if (index >= 0)
            {
                Add(Written(own, edits[index].Text, own[0].Bullet), own[0].Id, index);
            }
            else
            {
                foreach (var line in own) Add(line, line.Id, -1);
            }
            para++;
            for (var i = 0; i < edits.Count; i++)
            {
                if (edits[i].Kind != EditKind.Insert || !own.Exists(o => o.Id == edits[i].Line)) continue;
                Add(Written([own[^1]], edits[i].Text, edits[i].Bullet), own[^1].Id, i);
                para++;
            }
        }
        return new EditedDocument(document with { Lines = lines }, origin, changed);

        int Find(EditKind kind, Func<int, bool> line)
        {
            for (var i = 0; i < edits.Count; i++)
            {
                if (edits[i].Kind == kind && line(edits[i].Line)) return i;
            }
            return -1;
        }

        void Add(Line line, int from, int edit)
        {
            if (edit >= 0) changed[lines.Count] = edit;
            lines.Add(line with { Id = lines.Count, Para = para });
            origin.Add(from);
        }
    }

    private static Line Written(List<Line> place, string text, bool bullet)
    {
        var box = place.Skip(1).Aggregate(place[0].Box, (b, l) => b.Union(l.Box));
        var words = Normal.Clean(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => new Word(w, box)).ToList();
        return place[0] with { Words = words, Box = box, Bullet = bullet, Bold = false, Rtl = Normal.MostlyArabic(text), Hidden = null };
    }
}

/// <summary>A document with its structure and its score: what all pages of Sira show.</summary>
public sealed record Analysis(EditedDocument Edited, Cv Cv, Score Score)
{
    public static Analysis Run(ReadDocument document, IReadOnlyList<Edit> edits, IReadOnlyList<Requirement> requirements, DateOnly today)
    {
        var edited = Edits.Apply(document, edits);
        var cv = CvParser.Default.Parse(edited.Document, today);
        return new Analysis(edited, cv, Scorer.Default.Score(cv, edited.Document, requirements));
    }
}
