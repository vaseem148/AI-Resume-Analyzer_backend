using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Text;

namespace Sira.Core.Writing;

/// <summary>
/// The CV in one column, with real headings and lists, in the order in which programs expect it. Nationality, age and
/// the like are left out, and so is hidden text.
/// </summary>
public static class DocxExport
{
    private static readonly Section[] Order =
    [
        Section.Header, Section.Summary, Section.Experience, Section.Projects, Section.Skills, Section.Education,
        Section.Certificates, Section.Languages, Section.Personal, Section.Other,
    ];

    private static readonly Dictionary<Section, (string English, string Arabic)> Headings = new()
    {
        [Section.Summary] = ("Summary", "نبذة"),
        [Section.Experience] = ("Experience", "الخبرة العملية"),
        [Section.Projects] = ("Projects", "المشاريع"),
        [Section.Skills] = ("Skills", "المهارات"),
        [Section.Education] = ("Education", "التعليم"),
        [Section.Certificates] = ("Certificates", "الشهادات"),
        [Section.Languages] = ("Languages", "اللغات"),
        [Section.Personal] = ("Additional information", "معلومات إضافية"),
        [Section.Other] = ("Other", "أخرى"),
    };

    public static byte[] Write(ReadDocument document, Cv cv)
    {
        using var stream = new MemoryStream();
        using (var docx = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = docx.AddMainDocumentPart();
            AddStyles(main);
            AddBullets(main);
            var body = new Body();
            var paras = document.Lines.Where(l => l.Hidden is null && cv.Sections.ContainsKey(l.Id)).GroupBy(l => l.Para)
                .Select(g => (Lines: g.ToList(), Section: cv.Sections[g.First().Id])).ToList();
            foreach (var section in Order)
            {
                var own = paras.Where(p => p.Section == section && !p.Lines.Exists(l => cv.HeadingLines.Contains(l.Id))).ToList();
                var texts = own.Select(p => (p.Lines, Words: Clean(p.Lines, cv))).Where(p => p.Words.Exists(w => w.Text.Any(char.IsLetterOrDigit))).ToList();
                if (texts.Count == 0) continue;
                if (section == Section.Header)
                {
                    // The name first, wherever it stood.
                    texts = [.. texts.OrderByDescending(p => p.Lines.Exists(l => l.Id == cv.Contact.NameAt?.Line))];
                }
                else
                {
                    var heading = Headings[section];
                    body.Append(Para([new Word(cv.Arabic ? heading.Arabic : heading.English, default)], "Heading1", cv.Arabic));
                }
                foreach (var (lines, words) in texts)
                {
                    var name = lines.Exists(l => l.Id == cv.Contact.NameAt?.Line);
                    var head = section == Section.Experience && cv.Jobs.Any(j => lines[0].Id >= j.FirstLine && lines[0].Id <= j.HeadLine);
                    body.Append(Para(words, name ? "Title" : head ? "Heading2" : lines[0].Bullet ? "ListBullet" : null, lines[0].Rtl));
                }
            }
            body.Append(new SectionProperties(new DocumentFormat.OpenXml.Wordprocessing.PageSize { Width = 11906, Height = 16838 }, new PageMargin { Top = 1000, Bottom = 1000, Left = 1100, Right = 1100 }));
            main.Document = new Document(body);
        }
        return stream.ToArray();
    }

    /// <summary>The words of a paragraph without the personal details in it, and without the bars that stood between them.</summary>
    private static List<Word> Clean(List<Line> lines, Cv cv)
    {
        var words = new List<Word>();
        foreach (var line in lines)
        {
            var first = true;
            for (var i = 0; i < line.Words.Count; i++)
            {
                if (cv.Personal.Any(p => p.At.Line == line.Id && p.At.From <= i && p.At.To >= i)) continue;
                var bar = line.Words[i].Text is "|" or "•" or "·";
                if (bar && (words.Count == 0 || words[^1].Text is "|" or "•" or "·" || i == line.Words.Count - 1)) continue;
                words.Add(line.Words[i] with { Wide = line.Words[i].Wide && !first });
                first = false;
            }
        }
        while (words.Count > 0 && words[^1].Text is "|" or "•" or "·") words.RemoveAt(words.Count - 1);
        return words;
    }

    private static Paragraph Para(List<Word> words, string? style, bool rtl)
    {
        var properties = new ParagraphProperties();
        if (style is not null) properties.Append(new ParagraphStyleId { Val = style });
        if (words.Exists(w => w.Wide)) properties.Append(new Tabs(new TabStop { Val = TabStopValues.Right, Position = 9700 }));
        if (rtl) properties.Append(new BiDi());
        var paragraph = new Paragraph(properties);
        var text = "";
        foreach (var word in words)
        {
            if (word.Wide)
            {
                Flush();
                paragraph.Append(new Run(new TabChar()));
            }
            text += (text.Length > 0 ? " " : "") + word.Text;
        }
        Flush();
        return paragraph;

        void Flush()
        {
            if (text.Length == 0) return;
            var run = new Run();
            if (Normal.HasArabic(text)) run.Append(new RunProperties(new RightToLeftText()));
            run.Append(new DocumentFormat.OpenXml.Wordprocessing.Text(text) { Space = SpaceProcessingModeValues.Preserve });
            paragraph.Append(run);
            text = "";
        }
    }

    private static void AddStyles(MainDocumentPart main)
    {
        var styles = new Styles(new DocDefaults(new RunPropertiesDefault(new RunPropertiesBaseStyle(
            new RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", ComplexScript = "Arial" }, new FontSize { Val = "21" }, new FontSizeComplexScript { Val = "21" })),
            new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(new SpacingBetweenLines { After = "60", Line = "264", LineRule = LineSpacingRuleValues.Auto }))));
        styles.Append(new Style(new StyleName { Val = "Normal" }) { Type = StyleValues.Paragraph, StyleId = "Normal", Default = true });
        Add("Title", "Title", "36", "0", null);
        Add("Heading1", "heading 1", "25", "220", 0);
        Add("Heading2", "heading 2", "22", "120", 1);
        styles.Append(new Style(new StyleName { Val = "List Bullet" }, new BasedOn { Val = "Normal" },
            new StyleParagraphProperties(new NumberingProperties(new NumberingId { Val = 1 })))
        { Type = StyleValues.Paragraph, StyleId = "ListBullet" });
        main.AddNewPart<StyleDefinitionsPart>().Styles = styles;

        void Add(string id, string name, string size, string before, int? level)
        {
            var paragraph = new StyleParagraphProperties(new KeepNext(), new SpacingBetweenLines { Before = before, After = "60" });
            if (level is { } l) paragraph.Append(new OutlineLevel { Val = l });
            styles.Append(new Style(new StyleName { Val = name }, new BasedOn { Val = "Normal" }, paragraph,
                new StyleRunProperties(new Bold(), new BoldComplexScript(), new Color { Val = "14274E" }, new FontSize { Val = size }, new FontSizeComplexScript { Val = size }))
            { Type = StyleValues.Paragraph, StyleId = id });
        }
    }

    private static void AddBullets(MainDocumentPart main) =>
        main.AddNewPart<NumberingDefinitionsPart>().Numbering = new Numbering(
            new AbstractNum(new Level(new NumberingFormat { Val = NumberFormatValues.Bullet }, new LevelText { Val = "•" },
                new LevelJustification { Val = LevelJustificationValues.Left },
                new PreviousParagraphProperties(new Indentation { Left = "360", Hanging = "260" }))
            { LevelIndex = 0 })
            { AbstractNumberId = 0 },
            new NumberingInstance(new AbstractNumId { Val = 0 }) { NumberID = 1 });
}
