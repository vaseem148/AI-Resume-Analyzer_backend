using System.Text.Json.Serialization;

namespace Sira.Core.Reading;

/// <summary>Points (1/72 inch), measured from the top left corner of the page.</summary>
public readonly record struct Box(double X, double Y, double W, double H)
{
    [JsonIgnore] public double Right => X + W;
    [JsonIgnore] public double Bottom => Y + H;

    public Box Union(Box o)
    {
        var x = Math.Min(X, o.X);
        var y = Math.Min(Y, o.Y);
        return new Box(x, y, Math.Max(Right, o.Right) - x, Math.Max(Bottom, o.Bottom) - y);
    }

    public Box Round() => new(Math.Round(X, 1), Math.Round(Y, 1), Math.Round(W, 1), Math.Round(H, 1));

    public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;
}

/// <param name="Wide">A gap much wider than a space comes before the word, as in front of a date at the right margin.</param>
public sealed record Word(string Text, Box Box, bool Wide = false);

public enum FileKind { Pdf, Docx }

public enum LineSource { Body, Header, Footer, TextBox, Table }

public enum HiddenReason { SameColour, Tiny, Invisible, OffPage }

public sealed record Line
{
    /// <summary>Position in reading order. Evidence, edits and findings refer to it.</summary>
    public required int Id { get; init; }
    public required int Page { get; init; }
    /// <summary>Column or table cell.</summary>
    public int Block { get; init; }
    /// <summary>A bullet point that runs over three lines is one paragraph.</summary>
    public int Para { get; init; }
    public required IReadOnlyList<Word> Words { get; init; }
    public required Box Box { get; init; }
    public double Size { get; init; }
    public bool Bold { get; init; }
    public bool Rtl { get; init; }
    public bool Bullet { get; init; }
    public LineSource Source { get; init; }
    public HiddenReason? Hidden { get; init; }

    [JsonIgnore] public string Text => string.Join(' ', Words.Select(w => w.Text));
}

public sealed record PageSize(double Width, double Height);

public sealed record Picture(int Page, Box Box);

/// <summary>A line as a simple program reads it: straight across the page, whatever the columns are.</summary>
/// <param name="Mixed">Joins words of different columns.</param>
public sealed record PlainLine(string Text, bool Mixed);

public enum Severity { Good, Note, Warning, Problem }

/// <param name="Code">Translated by the web app, with the parameters filled in.</param>
public sealed record Finding(string Code, Severity Severity, int? Line = null, int? Page = null, Box? Box = null)
{
    public IReadOnlyDictionary<string, string> Params { get; init; } = new Dictionary<string, string>();
}

public sealed record ReadDocument
{
    public required FileKind Kind { get; init; }
    public required IReadOnlyList<PageSize> Pages { get; init; }
    public required IReadOnlyList<Line> Lines { get; init; }
    public IReadOnlyList<PlainLine> Plain { get; init; } = [];
    public IReadOnlyList<Picture> Pictures { get; init; } = [];
    public IReadOnlyList<Finding> Findings { get; init; } = [];

    [JsonIgnore] public IEnumerable<Line> Visible => Lines.Where(l => l.Hidden is null);
}

/// <summary>What reading gives: the text with its positions, and pages to show. A PDF is shown as it is.</summary>
public sealed record ReadResult(ReadDocument Document, byte[]? View);

/// <summary>A file that cannot be read, with a code that people get as a sentence that says what to do.</summary>
public sealed class UnreadableFileException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
