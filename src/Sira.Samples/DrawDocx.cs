using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Sira.Samples;

internal static class DrawDocx
{
    public static byte[] Write(CvPlan plan, DrawOptions options)
    {
        using var stream = new MemoryStream();
        using (var docx = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = docx.AddMainDocumentPart();
            var styles = main.AddNewPart<StyleDefinitionsPart>();
            styles.Styles = new Styles(
                Style("Title", "Title", 40, "1F4E79"), Style("Heading1", "heading 1", 26, "1F4E79"), Style("ListParagraph", "List Paragraph", 20, "222222", false));
            string T(string english, string arabic) => plan.Arabic ? arabic : english;
            var contact = $"{plan.City} | {plan.Phone} | {plan.Email}";
            var body = new Body();
            var side = new List<OpenXmlElement>();
            var center = new List<OpenXmlElement>();
            var table = options.Layout == Layout.WordTable;
            body.Append(Para(plan.Name, "Title"), Para(plan.Headline, null, true));
            SectionProperties? section = null;
            if (table)
            {
                // Many templates put the contact line into the page header, where many programs never look.
                var header = main.AddNewPart<HeaderPart>();
                header.Header = new Header(Para(contact, null));
                section = new SectionProperties(new HeaderReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(header) });
            }
            else
            {
                body.Append(Para(contact, null));
            }
            if (plan.Personal.Count > 0) (table ? side : center).Add(Para(string.Join(" | ", plan.Personal), null));
            if (plan.Visa is { } visa) (table ? side : center).Add(Para(T("Visa status: ", "حالة التأشيرة: ") + visa, null));
            if (plan.Licence) (table ? side : center).Add(Para(T("UAE driving licence", "رخصة قيادة إماراتية"), null));
            center.Add(Para(T("Summary", "نبذة"), "Heading1"));
            center.Add(Para(plan.Summary, null));
            center.Add(Para(T("Work experience", "الخبرة العملية"), "Heading1"));
            foreach (var job in plan.Jobs)
            {
                center.Add(Head(job.Title, job.Dates));
                center.Add(Para($"{job.Employer}{T(", ", "، ")}{job.City}", null));
                center.AddRange(job.Bullets.Select(b => Para(b, "ListParagraph")));
            }
            var last = table ? side : center;
            last.Add(Para(T("Skills", "المهارات"), "Heading1"));
            if (table) last.AddRange(plan.SkillNames.Select(s => Para(s, null)));
            else last.Add(Para(string.Join(T(", ", "، "), plan.SkillNames), null));
            last.Add(Para(T("Languages", "اللغات"), "Heading1"));
            last.AddRange(plan.Languages.Select(l => Para(l, null)));
            center.Add(Para(T("Education", "التعليم"), "Heading1"));
            center.AddRange(plan.Education.Select(e => Para(e, null)));
            if (plan.Certificates.Count > 0)
            {
                center.Add(Para(T("Certifications", "الشهادات"), "Heading1"));
                center.AddRange(plan.Certificates.Select(c => Para(c, null)));
            }
            if (options.Hidden is { } hidden)
            {
                center.Add(new Paragraph(new Run(new RunProperties(new Color { Val = "FFFFFF" }, new FontSize { Val = "8" }), new Text(hidden))));
            }
            if (table)
            {
                body.Append(new Table(new TableProperties(new TableWidth { Width = "9600", Type = TableWidthUnitValues.Dxa }),
                    new TableRow(Cell(side, "2900"), Cell(center, "6700"))));
                body.Append(new Paragraph());
            }
            else
            {
                body.Append(center);
            }
            if (section is not null) body.Append(section);
            main.Document = new Document(body);

            Paragraph Para(string text, string? style, bool bold = false)
            {
                var properties = new ParagraphProperties();
                if (style is not null) properties.Append(new ParagraphStyleId { Val = style });
                if (style == "ListParagraph") properties.Append(new NumberingProperties(new NumberingId { Val = 1 }));
                if (plan.Arabic) properties.Append(new BiDi());
                return new Paragraph(properties, new Run(new RunProperties(bold || style is "Title" or "Heading1" ? new Bold() : new Bold { Val = false }, new FontSize { Val = Size(style) }), new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
            }

            Paragraph Head(string title, string? dates)
            {
                var paragraph = new Paragraph(new ParagraphProperties(new Tabs(new TabStop { Val = TabStopValues.Right, Position = 9200 })));
                if (plan.Arabic) paragraph.ParagraphProperties!.Append(new BiDi());
                paragraph.Append(new Run(new RunProperties(new Bold(), new FontSize { Val = "21" }), new Text(title)));
                if (dates is not null) paragraph.Append(new Run(new TabChar(), new Text(dates)));
                return paragraph;
            }
        }
        return stream.ToArray();
    }

    private static string Size(string? style) => style switch { "Title" => "40", "Heading1" => "26", _ => "20" };

    private static TableCell Cell(List<OpenXmlElement> content, string width) =>
        new([new TableCellProperties(new TableCellWidth { Width = width, Type = TableWidthUnitValues.Dxa }), .. content]);

    private static Style Style(string id, string name, int size, string colour, bool bold = true) => new(new StyleName { Val = name },
        new StyleRunProperties(bold ? new Bold() : new Bold { Val = false }, new Color { Val = colour }, new FontSize { Val = size.ToString() }))
    { Type = StyleValues.Paragraph, StyleId = id };
}
