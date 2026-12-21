using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Sira.Core.Text;
using Sira.Core.Writing;
using A = DocumentFormat.OpenXml.Drawing;

namespace Sira.Core.Reading;

/// <summary>
/// A Word file has no fixed pages. Sira sets the text itself, plainly, so that every word has a place on a page that
/// can be shown and marked.
/// </summary>
public static class DocxReader
{
    internal sealed record Piece(string Text, bool Bold, double Size, Rgb Colour, HiddenReason? Hidden, bool Tab);

    internal sealed record Para(List<Piece> Pieces, bool Bullet, bool Heading, bool Rtl);

    public static ReadResult Read(byte[] file)
    {
        using var stream = new MemoryStream(file, false);
        using var docx = WordprocessingDocument.Open(stream, false, new OpenSettings { MaxCharactersInPart = 10_000_000 });
        var main = docx.MainDocumentPart ?? throw new UnreadableFileException("file.damaged");
        var body = main.Document?.Body ?? throw new UnreadableFileException("file.damaged");
        var styles = new Styles(main);
        using var setter = new DocxLayout();
        var pictures = 0;

        foreach (var header in main.HeaderParts) Boxed(header.Header, LineSource.Header);
        foreach (var element in Flatten(body)) Element(element);
        foreach (var footer in main.FooterParts) Boxed(footer.Footer, LineSource.Footer);

        var (document, view) = setter.Finish(pictures);
        return new ReadResult(document with { Findings = [.. Layout.Findings(document, 0, 0), .. External(main)] }, view);

        void Element(OpenXmlElement element)
        {
            if (element is Table table)
            {
                setter.Table([.. table.Elements<TableRow>().Select(row => row.Elements<TableCell>().Select(cell => new DocxLayout.Cell(
                    [.. cell.Descendants<Paragraph>().Where(p => !InTextBox(p)).Select(p => styles.Read(p, Shade(cell)))],
                    double.TryParse(cell.TableCellProperties?.TableCellWidth?.Width?.Value?.TrimEnd('%'), out var w) ? w : 0, Shade(cell))).ToList())]);
                foreach (var p in table.Descendants<Paragraph>()) Inside(p);
            }
            else if (element is Paragraph paragraph)
            {
                setter.Paragraph(styles.Read(paragraph, null), LineSource.Body);
                Inside(paragraph);
            }
        }

        // Pictures and text boxes hang on a paragraph.
        void Inside(Paragraph paragraph)
        {
            if (InTextBox(paragraph)) return;
            pictures += paragraph.Descendants<A.Blip>().Count();
            foreach (var box in paragraph.Descendants<TextBoxContent>().Where(b => !b.Ancestors<AlternateContentFallback>().Any()))
            {
                foreach (var p in box.Descendants<Paragraph>()) setter.Paragraph(styles.Read(p, null), LineSource.TextBox);
            }
        }

        void Boxed(OpenXmlElement? part, LineSource source)
        {
            foreach (var p in part?.Descendants<Paragraph>() ?? []) setter.Paragraph(styles.Read(p, null), source);
        }
    }

    private static IEnumerable<OpenXmlElement> Flatten(OpenXmlElement parent)
    {
        foreach (var child in parent.ChildElements)
        {
            if (child is Paragraph or DocumentFormat.OpenXml.Wordprocessing.Table) yield return child;
            else if (child is SdtBlock or SdtContentBlock or CustomXmlBlock)
            {
                foreach (var inner in Flatten(child)) yield return inner;
            }
        }
    }

    private static bool InTextBox(OpenXmlElement e) => e.Ancestors<TextBoxContent>().Any();

    private static Rgb? Shade(TableCell cell) => Rgb.FromHex(cell.TableCellProperties?.Shading?.Fill?.Value);

    /// <summary>Parts that a file wants to load from elsewhere are named and never loaded.</summary>
    private static IEnumerable<Finding> External(MainDocumentPart main)
    {
        var count = main.ExternalRelationships.Count(r => !r.RelationshipType.EndsWith("/hyperlink", StringComparison.Ordinal));
        if (count > 0) yield return new Finding("layout.external", Severity.Note) { Params = new Dictionary<string, string> { ["count"] = count.ToString() } };
    }

    private sealed class Styles(MainDocumentPart main)
    {
        private readonly Dictionary<string, Style> _styles = main.StyleDefinitionsPart?.Styles?.Elements<Style>()
            .Where(s => s.StyleId?.Value is not null).GroupBy(s => s.StyleId!.Value!).ToDictionary(g => g.Key, g => g.First()) ?? [];

        private readonly RunPropertiesBaseStyle? _defaults = main.StyleDefinitionsPart?.Styles?.DocDefaults?.RunPropertiesDefault?.RunPropertiesBaseStyle;

        public Para Read(Paragraph p, Rgb? shade)
        {
            var chain = Chain(p.ParagraphProperties?.ParagraphStyleId?.Val?.Value).ToList();
            var name = string.Join(' ', chain.Select(s => s.StyleName?.Val?.Value ?? s.StyleId?.Value));
            var bullet = p.ParagraphProperties?.NumberingProperties is not null
                || chain.Any(s => s.StyleParagraphProperties?.NumberingProperties is not null) || name.Contains("List", StringComparison.OrdinalIgnoreCase);
            var heading = name.Contains("heading", StringComparison.OrdinalIgnoreCase) || name.Contains("title", StringComparison.OrdinalIgnoreCase);
            var under = Rgb.FromHex(p.ParagraphProperties?.Shading?.Fill?.Value) ?? shade ?? Rgb.White;
            var pieces = new List<Piece>();
            foreach (var run in p.Descendants<Run>())
            {
                if (run.Ancestors<TextBoxContent>().Count() != p.Ancestors<TextBoxContent>().Count() || run.Ancestors<DeletedRun>().Any()) continue;
                var properties = run.RunProperties;
                var runChain = Chain(properties?.RunStyle?.Val?.Value).Concat(chain).Select(s => s.StyleRunProperties).ToList();
                var bold = On(properties?.Bold) ?? runChain.Select(s => On(s?.Bold)).FirstOrDefault(b => b is not null) ?? heading;
                var half = properties?.FontSize?.Val?.Value ?? runChain.Select(s => s?.FontSize?.Val?.Value).FirstOrDefault(v => v is not null)
                    ?? _defaults?.FontSize?.Val?.Value;
                var size = double.TryParse(half, out var h) ? h / 2 : 11;
                var colour = Rgb.FromHex(properties?.Color?.Val?.Value ?? runChain.Select(s => s?.Color?.Val?.Value).FirstOrDefault(v => v is not null)) ?? Rgb.Black;
                var vanish = On(properties?.Vanish) ?? runChain.Select(s => On(s?.Vanish)).FirstOrDefault(b => b is not null) ?? false;
                HiddenReason? hidden = vanish ? HiddenReason.Invisible : size < 3 ? HiddenReason.Tiny
                    : colour.Contrast(Rgb.FromHex(properties?.Shading?.Fill?.Value) ?? under) < 1.25 ? HiddenReason.SameColour : null;
                foreach (var child in run.ChildElements)
                {
                    if (child is DocumentFormat.OpenXml.Wordprocessing.Text t) pieces.Add(new Piece(t.Text, bold, Math.Clamp(size, 1, 30), colour, hidden, false));
                    else if (child is TabChar) pieces.Add(new Piece(" ", bold, size, colour, hidden, true));
                    else if (child is Break or CarriageReturn) pieces.Add(new Piece("\n", bold, size, colour, hidden, false));
                    else if (child is NoBreakHyphen) pieces.Add(new Piece("-", bold, size, colour, hidden, false));
                }
            }
            var text = string.Concat(pieces.Select(x => x.Text));
            var bidi = p.ParagraphProperties?.BiDi is { } b2 && (b2.Val is null || b2.Val.Value);
            return new Para(pieces, bullet, heading, Normal.HasArabic(text) ? Normal.MostlyArabic(text) || bidi : bidi && !text.Any(char.IsLetter));
        }

        private IEnumerable<Style> Chain(string? id)
        {
            for (var i = 0; i < 12 && id is not null && _styles.TryGetValue(id, out var style); i++)
            {
                yield return style;
                id = style.BasedOn?.Val?.Value;
            }
        }

        private static bool? On(OnOffType? value) => value is null ? null : value.Val is null || value.Val.Value;
    }
}
