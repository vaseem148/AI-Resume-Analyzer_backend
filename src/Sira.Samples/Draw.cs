using Sira.Core.Reading;
using Sira.Core.Writing;

namespace Sira.Samples;

/// <summary>Writes a person into a PDF or Word file, in layouts that people download as templates.</summary>
public static class Draw
{
    private static readonly Rgb Ink = new(0.13, 0.15, 0.2), Grey = new(0.38, 0.42, 0.5), White = Rgb.White;
    private static readonly Rgb[] Accents = [new(0.1, 0.32, 0.55), new(0.55, 0.16, 0.24), new(0.12, 0.42, 0.36), new(0.3, 0.25, 0.5), new(0.2, 0.2, 0.22)];

    public static byte[] File(CvPlan plan, DrawOptions options, int accent = 0) => options.Layout is Layout.Word or Layout.WordTable
        ? DrawDocx.Write(plan, options)
        : WritePdf(plan, options, Accents[Math.Abs(accent) % Accents.Length]);

    private static byte[] WritePdf(CvPlan plan, DrawOptions options, Rgb accent)
    {
        using var canvas = new PdfCanvas(plan.Arabic ? Typeface.Arabic : options.Serif ? Typeface.Serif : Typeface.Sans);
        return new Pdf(canvas, plan, options, accent).Write();
    }

    private sealed class Pdf(PdfCanvas canvas, CvPlan plan, DrawOptions options, Rgb accent)
    {
        private readonly PdfCanvas _canvas = canvas;
        private readonly bool _rtl = plan.Arabic;
        private const double Edge = 46;

        /// <summary>A column that text runs down in.</summary>
        private sealed class Column(double x, double width, double y, Rgb ink, Rgb head, double size)
        {
            public double X => x;
            public double Width => width;
            public double Y { get; set; } = y;
            public Rgb Ink => ink;
            public Rgb Head => head;
            public double Size => size;
        }

        private string T(string english, string arabic) => plan.Arabic ? arabic : english;

        public byte[] Write()
        {
            switch (options.Layout)
            {
                case Layout.Sidebar: Side(false); break;
                case Layout.DarkSidebar: Side(true); break;
                case Layout.Columns: TwoColumns(); break;
                case Layout.Margin: Single(true); break;
                default: Single(false); break;
            }
            if (options.Hidden is { } hidden) _canvas.Text(hidden, _rtl ? PdfCanvas.Width - Edge : 200, PdfCanvas.Height - 20, 5, false, White, _rtl);
            return _canvas.Build();
        }

        private void Single(bool datesInMargin)
        {
            var c = new Column(Edge, PdfCanvas.Width - 2 * Edge, 62, Ink, accent, 9.8);
            Line(c, plan.Name, 23, true, accent, 28);
            Line(c, plan.Headline, 12, false, Grey, 18);
            Contact(c, " | ");
            if (options.Photo) _canvas.Picture(Png.Face((214, 224, 236), (120, 138, 164)), _rtl ? Edge : PdfCanvas.Width - Edge - 62, 40, 62, 62);
            c.Y += 6;
            Heading(c, T("Summary", "نبذة"));
            Paragraph(c, plan.Summary);
            Heading(c, T("Work experience", "الخبرة العملية"));
            foreach (var job in plan.Jobs)
            {
                if (datesInMargin) MarginJob(c, job);
                else Job(c, job);
            }
            Heading(c, T("Skills", "المهارات"));
            Paragraph(c, string.Join(T(", ", "، "), plan.SkillNames));
            Rest(c);
        }

        private void Side(bool dark)
        {
            const double side = 172;
            var left = _rtl ? PdfCanvas.Width - side : 0;
            void Background()
            {
                if (dark) _canvas.Rect(left, 0, side, PdfCanvas.Height, accent);
            }

            Background();
            var s = new Column(left + 24, side - 40, 60, dark ? White : Ink, dark ? White : accent, 9);
            var m = new Column(_rtl ? Edge : side + 22, PdfCanvas.Width - side - 22 - Edge, 62, Ink, accent, 9.6);
            if (options.Photo)
            {
                _canvas.Picture(Png.Face(dark ? ((byte)230, (byte)236, (byte)244) : ((byte)214, (byte)224, (byte)236), (120, 138, 164)), left + side / 2 - 38, 34, 76, 76);
                s.Y = 140;
            }
            Line(m, plan.Name, 22, true, dark ? Ink : accent, 27);
            Line(m, plan.Headline, 12, false, Grey, 24);
            Heading(s, T("Contact", "التواصل"));
            Paragraph(s, plan.City);
            if (options.PhoneAsPicture) PhonePicture(s, dark);
            else Paragraph(s, plan.Phone);
            Paragraph(s, plan.Email);
            foreach (var p in plan.Personal) Paragraph(s, p);
            Facts(s);
            Heading(s, T("Skills", "المهارات"));
            foreach (var skill in plan.SkillNames) Paragraph(s, skill);
            Heading(s, T("Languages", "اللغات"));
            foreach (var l in plan.Languages) Paragraph(s, l);
            Heading(m, T("Profile", "نبذة عني"));
            Paragraph(m, plan.Summary);
            Heading(m, T("Experience", "الخبرات العملية"));
            foreach (var job in plan.Jobs)
            {
                if (m.Y > PdfCanvas.Height - 130)
                {
                    _canvas.NewPage();
                    Background();
                    m.Y = 56;
                }
                Job(m, job);
            }
            Heading(m, T("Education", "التعليم"));
            foreach (var e in plan.Education) Paragraph(m, e);
            Certificates(m);
        }

        private void TwoColumns()
        {
            var top = new Column(Edge, PdfCanvas.Width - 2 * Edge, 58, Ink, accent, 9.6);
            Line(top, plan.Name, 24, true, accent, 26);
            Line(top, plan.Headline, 12, false, Grey, 18);
            Contact(top, "  •  ");
            const double gap = 26, right = 186;
            var wide = PdfCanvas.Width - 2 * Edge - gap - right;
            var m = new Column(_rtl ? Edge + right + gap : Edge, wide, top.Y + 8, Ink, accent, 9.4);
            var s = new Column(_rtl ? Edge : Edge + wide + gap, right, top.Y + 8, Ink, accent, 9.4);
            Heading(m, T("Experience", "الخبرة العملية"));
            foreach (var job in plan.Jobs.TakeWhile(_ => m.Y < PdfCanvas.Height - 120)) Job(m, job);
            Heading(s, T("About me", "نبذة عني"));
            Paragraph(s, plan.Summary);
            Heading(s, T("Technical skills", "المهارات"));
            Paragraph(s, string.Join(" • ", plan.SkillNames));
            Heading(s, T("Languages", "اللغات"));
            foreach (var l in plan.Languages) Paragraph(s, l);
            Heading(s, T("Education", "التعليم"));
            foreach (var e in plan.Education) Paragraph(s, e);
            Certificates(s);
        }

        private void Rest(Column c)
        {
            Heading(c, T("Education", "التعليم"));
            foreach (var e in plan.Education) Paragraph(c, e);
            Certificates(c);
            Heading(c, T("Languages", "اللغات"));
            Paragraph(c, string.Join(T(", ", "، "), plan.Languages));
        }

        private void Certificates(Column c)
        {
            if (plan.Certificates.Count == 0) return;
            Heading(c, T("Certifications", "الشهادات"));
            foreach (var x in plan.Certificates) Paragraph(c, x);
        }

        private void Contact(Column c, string between)
        {
            string[] parts = options.PhoneAsPicture ? [plan.City, plan.Email] : [plan.City, plan.Phone, plan.Email];
            Paragraph(c, string.Join(between, parts));
            if (options.PhoneAsPicture) PhonePicture(c, false);
            if (plan.Personal.Count > 0) Paragraph(c, string.Join(between, plan.Personal));
            Facts(c);
        }

        private void PhonePicture(Column c, bool dark)
        {
            var ink = dark ? ((byte)255, (byte)255, (byte)255) : ((byte)40, (byte)46, (byte)60);
            var paper = dark ? ((byte)(accent.R * 255), (byte)(accent.G * 255), (byte)(accent.B * 255)) : ((byte)255, (byte)255, (byte)255);
            _canvas.Picture(Png.Phone(plan.Phone, ink, paper), _rtl ? c.X + c.Width - 96 : c.X, c.Y - 1, 96, 11);
            c.Y += 15;
        }

        private void Facts(Column c)
        {
            if (plan.Visa is { } visa) Paragraph(c, T("Visa status: ", "حالة التأشيرة: ") + visa);
            if (plan.Licence) Paragraph(c, T("UAE driving licence", "رخصة قيادة إماراتية"));
            if (plan.Notice is { } notice) Paragraph(c, T("Notice period: ", "فترة الإشعار: ") + notice);
        }

        private void Heading(Column c, string text)
        {
            c.Y += 9;
            Room(c, 40);
            Put(c, text, c.Y + 11, 12, true, c.Head);
            _canvas.Rect(c.X, c.Y + 16, c.Width, 0.7, c.Head);
            c.Y += 23;
        }

        private void Job(Column c, JobPlan job)
        {
            Room(c, 44);
            Put(c, job.Title, c.Y + 9, c.Size + 0.8, true, c.Ink);
            if (job.Dates is { } dates)
            {
                var width = _canvas.Measure(dates, c.Size - 0.4);
                var x = _rtl ? c.X + width : c.X + c.Width - width;
                _canvas.Text(dates, x, c.Y + 9, c.Size - 0.4, false, Grey, _rtl);
            }
            c.Y += 14;
            Put(c, $"{job.Employer}{(plan.Arabic ? "، " : ", ")}{job.City}", c.Y + 9, c.Size, false, Grey);
            c.Y += 15;
            foreach (var b in job.Bullets) Bullet(c, b);
            c.Y += 6;
        }

        private void MarginJob(Column c, JobPlan job)
        {
            var margin = Math.Max(112, 12 + plan.Jobs.Max(j => j.Dates is null ? 0 : _canvas.Measure(j.Dates, c.Size - 0.6)));
            Room(c, 44);
            if (job.Dates is { } dates) _canvas.Text(dates, _rtl ? c.X + c.Width : c.X, c.Y + 9, c.Size - 0.6, false, Grey, _rtl);
            var inner = new Column(_rtl ? c.X : c.X + margin, c.Width - margin, c.Y, c.Ink, c.Head, c.Size);
            Put(inner, job.Title, inner.Y + 9, c.Size + 0.8, true, c.Ink);
            inner.Y += 14;
            Put(inner, $"{job.Employer}{(plan.Arabic ? "، " : ", ")}{job.City}", inner.Y + 9, c.Size, false, Grey);
            inner.Y += 15;
            foreach (var b in job.Bullets) Bullet(inner, b);
            c.Y = inner.Y + 6;
        }

        private void Bullet(Column c, string text)
        {
            var first = true;
            foreach (var line in _canvas.Wrap(text, c.Width - 12, c.Size))
            {
                Room(c, 14);
                if (first) _canvas.Text("•", _rtl ? c.X + c.Width : c.X, c.Y + 9, c.Size, false, c.Ink, _rtl);
                first = false;
                _canvas.Text(line, _rtl ? c.X + c.Width - 12 : c.X + 12, c.Y + 9, c.Size, false, c.Ink, _rtl);
                c.Y += 1.38 * c.Size;
            }
            c.Y += 1.5;
        }

        private void Paragraph(Column c, string text)
        {
            foreach (var line in _canvas.Wrap(text, c.Width, c.Size))
            {
                Room(c, 14);
                Put(c, line, c.Y + 9, c.Size, false, c.Ink);
                c.Y += 1.42 * c.Size;
            }
            c.Y += 1;
        }

        private void Line(Column c, string text, double size, bool bold, Rgb colour, double step)
        {
            Put(c, text, c.Y, size, bold, colour);
            c.Y += step - 10;
        }

        private void Put(Column c, string text, double baseline, double size, bool bold, Rgb colour) =>
            _canvas.Text(text, _rtl ? c.X + c.Width : c.X, baseline, size, bold, colour, _rtl);

        private void Room(Column c, double height)
        {
            if (c.Y + height < PdfCanvas.Height - 40) return;
            _canvas.NewPage();
            c.Y = 50;
        }
    }
}
