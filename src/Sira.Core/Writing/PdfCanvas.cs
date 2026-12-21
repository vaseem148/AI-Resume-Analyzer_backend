using System.Collections.Concurrent;
using Sira.Core.Reading;
using Sira.Core.Text;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;
using Word = Sira.Core.Reading.Word;

namespace Sira.Core.Writing;

public enum Typeface { Sans, Serif, Arabic }

/// <summary>
/// Draws text on A4 pages and remembers where each word stands. Used for the pages of Word files, for the blacked out
/// copies of blind hiring and for the sample CVs.
/// </summary>
public sealed class PdfCanvas : IDisposable
{
    public const double Width = 595.3, Height = 841.9;

    private static readonly ConcurrentDictionary<string, byte[]> Files = new();
    private static readonly ConcurrentDictionary<(string, char), bool> Known = new();

    private readonly PdfDocumentBuilder _builder = new();
    private readonly Dictionary<string, (PdfDocumentBuilder.AddedFont Font, string File)> _fonts = [];
    private readonly Dictionary<(string, string), double> _widths = [];
    private readonly Typeface _face;
    private PdfPageBuilder _page = null!;

    public PdfCanvas(Typeface face, double width = Width, double height = Height)
    {
        _face = face;
        NewPage(width, height);
    }

    public int PageIndex { get; private set; } = -1;

    public void NewPage(double width = Width, double height = Height)
    {
        _page = _builder.AddPage(width, height);
        PageHeight = height;
        PageIndex++;
    }

    public double PageHeight { get; private set; }

    public void Rect(double x, double y, double w, double h, Rgb fill)
    {
        SetColour(fill);
        _page.DrawRectangle(new PdfPoint(x, PageHeight - y - h), w, h, 0.01, true);
    }

    public void Picture(byte[] png, double x, double y, double w, double h) =>
        _page.AddPng(png, new PdfRectangle(x, PageHeight - y - h, x + w, PageHeight - y));

    public double Measure(string text, double size, bool bold = false)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Sum(w => WordWidth(w, size, bold)) + Math.Max(0, words.Length - 1) * Space(size);
    }

    /// <summary>One line of text. From the right to the left, <paramref name="x"/> is its right end.</summary>
    /// <returns>The words with their boxes, in reading order.</returns>
    public List<Word> Text(string text, double x, double baseline, double size, bool bold, Rgb colour, bool rtl = false)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        if (rtl) x -= Measure(text, size, bold);
        SetColour(colour);
        var placed = new Word[words.Length];
        foreach (var i in Bidi.Reorder(words, rtl))
        {
            var width = WordWidth(words[i], size, bold);
            Draw(words[i], x, baseline, size, bold);
            placed[i] = new Word(Normal.Clean(words[i]), new Box(x, baseline - 0.8 * size, width, 1.05 * size));
            x += width + Space(size);
        }
        return [.. placed];
    }

    /// <summary>Breaks a text into lines that fit.</summary>
    public List<string> Wrap(string text, double width, double size, bool bold = false)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Measure(longer, size, bold) > width)
            {
                lines.Add(line);
                line = word;
            }
            else
            {
                line = longer;
            }
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }

    public byte[] Build() => _builder.Build();

    public void Dispose() => _builder.Dispose();

    private static double Space(double size) => 0.26 * size;

    private void SetColour(Rgb c)
    {
        var (r, g, b) = ((byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255));
        _page.SetTextAndFillColor(r, g, b);
        _page.SetStrokeColor(r, g, b);
    }

    private double WordWidth(string word, double size, bool bold)
    {
        var key = (bold ? "b" + word : "r" + word, "");
        if (_widths.TryGetValue(key, out var unit)) return unit * size;
        unit = Pieces(word, bold).Sum(p => Advance(_page.MeasureText(p.Text, 100, new PdfPoint(0, 0), p.Font))) / 100;
        _widths[key] = unit;
        return unit * size;
    }

    private void Draw(string word, double x, double baseline, double size, bool bold)
    {
        foreach (var piece in Pieces(word, bold))
        {
            var letters = _page.AddText(piece.Text, size, new PdfPoint(x, PageHeight - baseline), piece.Font);
            x += Advance(letters);
        }
    }

    /// <summary>From the start of the first letter to the end of the last; the width that a letter states is not its own.</summary>
    private static double Advance(IReadOnlyList<Letter> letters) => letters.Count == 0 ? 0 : letters[^1].EndBaseLine.X - letters[0].StartBaseLine.X;

    /// <summary>A word as the page needs it: joined Arabic letters from left to right, each part with a font that has it.</summary>
    private IEnumerable<(string Text, PdfDocumentBuilder.AddedFont Font)> Pieces(string word, bool bold)
    {
        var text = Normal.HasArabic(word) ? Reverse(ArabicShaper.Shape(word)) : word;
        var start = 0;
        for (var i = 1; i <= text.Length; i++)
        {
            if (i < text.Length && Normal.IsArabic(text[i]) == Normal.IsArabic(text[start])) continue;
            var (font, file) = Font(Normal.IsArabic(text[start]), bold);
            var part = string.Concat(text[start..i].Select(c => Has(font, file, c) ? c : '?'));
            yield return (part, font);
            start = i;
        }
    }

    private static string Reverse(string shaped)
    {
        var chars = shaped.ToCharArray();
        Array.Reverse(chars);
        // Numbers inside an Arabic word still run from left to right.
        for (var i = 0; i < chars.Length; i++)
        {
            if (Normal.IsArabic(chars[i]) && !char.IsDigit(chars[i])) continue;
            var end = i;
            while (end + 1 < chars.Length && (!Normal.IsArabic(chars[end + 1]) || char.IsDigit(chars[end + 1]))) end++;
            Array.Reverse(chars, i, end - i + 1);
            i = end;
        }
        return new string(chars);
    }

    private (PdfDocumentBuilder.AddedFont Font, string File) Font(bool arabic, bool bold)
    {
        var file = (arabic ? "PlexArabic" : _face switch
        {
            Typeface.Serif => "PTSerif",
            Typeface.Arabic => "PlexArabic",
            _ => "Lato",
        }) + (bold ? "-Bold.ttf" : "-Regular.ttf");
        // The writer can hold 255 characters of a font, so Arabic and Latin letters never share one.
        var key = (arabic ? "a:" : "l:") + file;
        if (!_fonts.TryGetValue(key, out var font))
        {
            var bytes = Files.GetOrAdd(file, static name => WholeGlyphs.Of(Load(name)));
            _fonts[key] = font = (_builder.AddTrueTypeFont(bytes), file);
        }
        return font;
    }

    private bool Has(PdfDocumentBuilder.AddedFont font, string file, char c) => Known.GetOrAdd((file, c), _ =>
    {
        try
        {
            _page.MeasureText(c.ToString(), 10, new PdfPoint(0, 0), font);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    });

    public static byte[] Load(string name)
    {
        using var stream = typeof(PdfCanvas).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Font {name} is missing.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
