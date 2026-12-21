using System.Globalization;
using Sira.Core.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Exceptions;

namespace Sira.Core.Reading;

public static class PdfReader
{
    public const int MaxPages = 12;
    private const int MaxGlyphs = 120_000;

    public static ReadDocument Read(byte[] file, CancellationToken stop = default)
    {
        PdfDocument pdf;
        try
        {
            pdf = PdfDocument.Open(file, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new UnreadableFileException("file.password");
        }
        using (pdf)
        {
            if (pdf.IsEncrypted && pdf.NumberOfPages == 0) throw new UnreadableFileException("file.password");
            if (pdf.NumberOfPages == 0) throw new UnreadableFileException("file.damaged");
            if (pdf.NumberOfPages > MaxPages) throw new UnreadableFileException("file.pages");
            var pages = new List<PageSize>();
            var lines = new List<Line>();
            var plain = new List<PlainLine>();
            var pictures = new List<Picture>();
            int glyphs = 0, unreadable = 0, rotated = 0;
            var block = 0;
            for (var n = 1; n <= pdf.NumberOfPages; n++)
            {
                stop.ThrowIfCancellationRequested();
                var page = pdf.GetPage(n);
                var frame = Upright(page.CropBox.Bounds);
                pages.Add(new PageSize(Math.Round(frame.Width, 1), Math.Round(frame.Height, 1)));
                pictures.AddRange(Pictures(page, frame, n - 1));
                var read = Glyphs(page, frame, ref unreadable, ref rotated);
                glyphs += read.Count;
                if (glyphs > MaxGlyphs) throw new UnreadableFileException("file.text");
                ReadPage(read, n - 1, ref block, lines, plain);
            }
            var numbered = LineBuilder.Number(lines);
            var document = new ReadDocument { Kind = FileKind.Pdf, Pages = pages, Lines = numbered, Plain = plain, Pictures = pictures };
            if (glyphs == 0) throw new UnreadableFileException(pictures.Count > 0 ? "file.scan" : "file.empty");
            if (unreadable * 2 > glyphs) throw new UnreadableFileException("file.fonts");
            return document with { Findings = Layout.Findings(document, unreadable, rotated) };
        }
    }

    private static void ReadPage(List<Glyph> glyphs, int page, ref int block, List<Line> lines, List<PlainLine> plain)
    {
        var visible = Segment.FromGlyphs(glyphs.Where(g => g.Hidden is null));
        var arabic = visible.Count(s => s.Words.Any(w => w.Any(g => Normal.HasArabic(g.Text))));
        var rtl = arabic * 2 > visible.Count;
        var home = new Dictionary<Segment, int>(ReferenceEqualityComparer.Instance);
        foreach (var rows in Columns.Split(visible, rtl))
        {
            foreach (var row in rows)
            {
                foreach (var segment in row) home[segment] = block;
                if (LineBuilder.Build(row, page, block, rtl, null) is { } line) lines.Add(line);
            }
            block++;
        }
        foreach (var reason in glyphs.Where(g => g.Hidden is not null).GroupBy(g => g.Hidden))
        {
            foreach (var row in Segment.Rows(Segment.FromGlyphs(reason), s => s.Baseline, s => s.Size))
            {
                if (LineBuilder.Build(row, page, block, rtl, reason.Key) is { } line) lines.Add(line);
            }
            block++;
        }
        // Straight across the page: hidden text included, columns ignored. This is what a simple parser gets.
        foreach (var row in Segment.Rows(Segment.FromGlyphs(glyphs), s => s.Baseline, s => s.Size))
        {
            var ordered = row.OrderBy(s => s.X).ToList();
            var text = string.Join(' ', ordered.SelectMany(s => s.Words).Select(w => string.Concat(w.Select(g => g.Text))));
            var blocks = visible.Where(s => home.ContainsKey(s) && ordered.Any(o => Overlaps(o, s))).Select(s => home[s]).Distinct().Count();
            plain.Add(new PlainLine(text, blocks > 1));
        }

        static bool Overlaps(Segment a, Segment b) =>
            Math.Abs(a.Baseline - b.Baseline) < 0.35 * Math.Min(a.Size, b.Size) && a.X < b.Right && b.X < a.Right;
    }

    private static List<Glyph> Glyphs(Page page, PdfRectangle frame, ref int unreadable, ref int rotated)
    {
        var fills = Fills(page, frame);
        var result = new List<Glyph>(page.Letters.Count);
        foreach (var letter in page.Letters)
        {
            if (letter.TextOrientation is not (TextOrientation.Horizontal or TextOrientation.Other))
            {
                rotated++;
                continue;
            }
            var value = letter.Value ?? "";
            var start = letter.StartBaseLine;
            var end = letter.EndBaseLine;
            var size = Math.Abs(letter.PointSize);
            if (!double.IsFinite(size) || !double.IsFinite(start.X) || !double.IsFinite(start.Y) || !double.IsFinite(end.X)) continue;
            if (size < 0.1) size = 0.1;
            double x = Math.Min(start.X, end.X) - frame.Left, right = Math.Max(start.X, end.X) - frame.Left;
            var y = frame.Top - start.Y;
            // The baseline of a letter without a width still has to take up some room.
            if (right - x < 0.01) right = x + Math.Max(letter.BoundingBox.Width, 0.1 * size);
            if (value.Length == 0 || value.All(c => c == '\uFFFD' || char.IsControl(c)))
            {
                if (value.Trim().Length == 0 && value.Length > 0) continue;
                unreadable++;
                value = "\uFFFD";
            }
            else if (value.Length == 1 && value[0] is >= '\uE000' and <= '\uF8FF')
            {
                unreadable++;
            }
            if (value.Contains('\0')) value = value.Replace("\0", "");
            result.Add(new Glyph(value, x, right, y, size, IsBold(letter), Hidden(letter, x, right, y, size, frame, fills)));
        }
        return result;
    }

    private static bool IsBold(Letter letter)
    {
        var name = letter.FontName ?? "";
        return letter.FontDetails?.IsBold == true || name.Contains("bold", StringComparison.OrdinalIgnoreCase)
            || name.Contains("black", StringComparison.OrdinalIgnoreCase) || name.Contains("semib", StringComparison.OrdinalIgnoreCase);
    }

    private static HiddenReason? Hidden(Letter letter, double x, double right, double y, double size, PdfRectangle frame, List<(Box Box, Rgb Colour)> fills)
    {
        if (right < 0 || x > frame.Width || y < 0 || y - size > frame.Height) return HiddenReason.OffPage;
        if (size < 3) return HiddenReason.Tiny;
        if (letter.RenderingMode is TextRenderingMode.Neither or TextRenderingMode.NeitherClip) return HiddenReason.Invisible;
        var ink = Rgb.From(letter.Color) ?? Rgb.Black;
        var under = Rgb.White;
        var area = double.MaxValue;
        foreach (var (box, colour) in fills)
        {
            // The smallest filled shape behind the letter is the one that is seen.
            if (box.W * box.H <= area && box.Contains((x + right) / 2, y - 0.3 * size))
            {
                area = box.W * box.H;
                under = colour;
            }
        }
        return ink.Contrast(under) < 1.25 ? HiddenReason.SameColour : null;
    }

    private static List<(Box, Rgb)> Fills(Page page, PdfRectangle frame)
    {
        var fills = new List<(Box, Rgb)>();
        foreach (var path in page.Paths)
        {
            if (!path.IsFilled || path.IsClipping || fills.Count > 2000) continue;
            if (path.GetBoundingRectangle() is not { } r || Rgb.From(path.FillColor) is not { } colour) continue;
            r = Upright(r);
            fills.Add((new Box(r.Left - frame.Left, frame.Top - r.Top, r.Width, r.Height), colour));
        }
        return fills;
    }

    private static IEnumerable<Picture> Pictures(Page page, PdfRectangle frame, int index)
    {
        foreach (var image in page.GetImages().Take(200))
        {
            var r = Upright(image.BoundingBox);
            if (r.Width < 12 || r.Height < 6) continue;
            yield return new Picture(index, new Box(r.Left - frame.Left, frame.Top - r.Top, r.Width, r.Height).Round());
        }
    }

    /// <summary>A rectangle can be stored with any corner first.</summary>
    private static PdfRectangle Upright(PdfRectangle r) => new(
        Math.Min(r.BottomLeft.X, r.TopRight.X), Math.Min(r.BottomLeft.Y, r.TopRight.Y),
        Math.Max(r.BottomLeft.X, r.TopRight.X), Math.Max(r.BottomLeft.Y, r.TopRight.Y));
}

public readonly record struct Rgb(double R, double G, double B)
{
    public static readonly Rgb Black = new(0, 0, 0);
    public static readonly Rgb White = new(1, 1, 1);

    public static Rgb? From(UglyToad.PdfPig.Graphics.Colors.IColor? colour)
    {
        if (colour is null) return null;
        try
        {
            var (r, g, b) = colour.ToRGBValues();
            return new Rgb(r, g, b);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return null; // A pattern has no single colour.
        }
    }

    /// <summary>"FF8800" or "auto" as in Word files.</summary>
    public static Rgb? FromHex(string? hex)
    {
        if (hex is not { Length: 6 } || !int.TryParse(hex, NumberStyles.HexNumber, null, out var v)) return null;
        return new Rgb((v >> 16) / 255.0, (v >> 8 & 255) / 255.0, (v & 255) / 255.0);
    }

    /// <summary>1 for the same colour, 21 for black on white (WCAG).</summary>
    public double Contrast(Rgb other)
    {
        double a = Luminance, b = other.Luminance;
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private double Luminance => 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);

    private static double Channel(double v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
}
