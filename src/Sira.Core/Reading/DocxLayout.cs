using Sira.Core.Text;
using Sira.Core.Writing;

namespace Sira.Core.Reading;

/// <summary>Sets paragraphs and tables on pages, and notes where each word lands.</summary>
internal sealed class DocxLayout : IDisposable
{
    internal sealed record Cell(List<DocxReader.Para> Paras, double Width, Rgb? Shade);

    private sealed record Item(string Text, bool Bold, double Size, Rgb Colour, HiddenReason? Hidden, bool Tab);

    private const double Margin = 54, Top = 54;
    private const int MaxPages = 40;

    // Measures only; the pages are drawn at the end, because a table goes back to a page that is already full.
    private readonly PdfCanvas _measure = new(Typeface.Sans);
    private readonly List<(int Page, bool First, Action<PdfCanvas> Draw)> _drawing = [];
    private readonly List<Line> _lines = [];
    private readonly List<PlainLine> _plain = [];
    private int _page, _block, _words;
    private double _y = Top;

    public void Paragraph(DocxReader.Para para, LineSource source)
    {
        var text = string.Concat(para.Pieces.Select(p => p.Text)).Trim();
        if (text.Length > 0 && source == LineSource.Body) _plain.Add(new PlainLine(Normal.Clean(text), false));
        if (source != LineSource.Body) _block++;
        Set(para, source, Margin, PdfCanvas.Width - 2 * Margin);
        if (source != LineSource.Body) _block++;
    }

    public void Table(List<List<Cell>> rows)
    {
        foreach (var row in rows)
        {
            if (row.Count == 0) continue;
            var filled = row.Where(c => c.Paras.Any(p => p.Pieces.Any(x => x.Text.Trim().Length > 0))).ToList();
            if (filled.Count > 0)
            {
                _plain.Add(new PlainLine(Normal.Clean(string.Join(' ', row.SelectMany(c => c.Paras).Select(p => string.Concat(p.Pieces.Select(x => x.Text)).Trim()))),
                    filled.Count > 1 && filled.Sum(c => c.Paras.Count) > filled.Count));
            }
            var total = row.Sum(c => c.Width);
            var even = total <= 0 || row.Any(c => c.Width <= 0);
            const double all = PdfCanvas.Width - 2 * Margin;
            var rtl = row.Any(c => c.Paras.Any(p => p.Rtl));
            var (startPage, startY) = (_page, _y);
            var (endPage, endY) = (_page, _y);
            double offset = 0;
            foreach (var cell in row)
            {
                var width = even ? all / row.Count : all * cell.Width / total;
                var left = rtl ? Margin + all - offset - width : Margin + offset;
                offset += width;
                (_page, _y) = (startPage, startY);
                _block++;
                foreach (var para in cell.Paras) Set(para, LineSource.Table, left + 5, width - 10);
                if (cell.Shade is { } shade && shade != Rgb.White)
                {
                    for (var p = startPage; p <= _page; p++)
                    {
                        var from = p == startPage ? startY : Top;
                        var to = p == _page ? _y + 4 : PdfCanvas.Height - Top;
                        _drawing.Add((p, true, c => c.Rect(left, from - 2, width, to - from, shade)));
                    }
                }
                if (_page > endPage || _page == endPage && _y > endY) (endPage, endY) = (_page, _y);
            }
            (_page, _y) = (endPage, endY);
            _block++;
        }
    }

    public (ReadDocument Document, byte[] View) Finish(int pictures)
    {
        var pages = Math.Max(_lines.Select(l => l.Page).DefaultIfEmpty(0).Max(), _drawing.Select(d => d.Page).DefaultIfEmpty(0).Max()) + 1;
        if (pages > PdfReader.MaxPages) throw new UnreadableFileException("file.pages");
        using var canvas = new PdfCanvas(Typeface.Sans);
        for (var p = 0; p < pages; p++)
        {
            if (p > 0) canvas.NewPage();
            foreach (var d in _drawing.Where(d => d.Page == p).OrderByDescending(d => d.First)) d.Draw(canvas);
        }
        var document = new ReadDocument
        {
            Kind = FileKind.Docx,
            Pages = [.. Enumerable.Repeat(new PageSize(PdfCanvas.Width, PdfCanvas.Height), pages)],
            Lines = LineBuilder.Number(_lines),
            Plain = _plain,
            Pictures = [.. Enumerable.Repeat(new Picture(0, new Box(0, 0, 0, 0)), Math.Min(pictures, 50))],
        };
        return (document, canvas.Build());
    }

    public void Dispose() => _measure.Dispose();

    private void Set(DocxReader.Para para, LineSource source, double left, double width)
    {
        var items = Items(para);
        if (items.Count == 0)
        {
            _y += 5;
            return;
        }
        if (para.Heading) _y += 7;
        var indent = para.Bullet ? 12 : 0;
        var line = new List<Item>();
        double used = 0;
        var first = true;
        foreach (var item in items)
        {
            if (item.Text == "\n")
            {
                Flush();
                continue;
            }
            var w = _measure.Measure(item.Text, item.Size, item.Bold);
            var space = line.Count == 0 ? 0 : 0.26 * item.Size;
            if (line.Count > 0 && (used + space + w > width - indent || line[^1].Hidden != item.Hidden)) Flush();
            used += (line.Count == 0 ? 0 : space) + w;
            line.Add(item);
        }
        Flush();
        _y += 3;

        void Flush()
        {
            if (line.Count == 0) return;
            Place(line, para, source, left, width, indent, first);
            first = false;
            line.Clear();
            used = 0;
        }
    }

    private void Place(List<Item> items, DocxReader.Para para, LineSource source, double left, double width, double indent, bool first)
    {
        var size = items.Max(i => i.Size);
        var height = 1.38 * Math.Max(size, 7);
        if (_y + height > PdfCanvas.Height - Top)
        {
            _page++;
            _y = Top;
            if (_page > MaxPages) throw new UnreadableFileException("file.pages");
        }
        _words += items.Count;
        if (_words > 40_000) throw new UnreadableFileException("file.text");
        var baseline = _y + 0.8 * height;
        _y += height;
        // What follows the last tab stands at the other margin, as the date of a job does.
        var cut = items.FindLastIndex(i => i.Tab);
        var groups = cut > 0 ? new[] { items[..cut], items[cut..] } : [items];
        var words = new Word[items.Count];
        var done = 0;
        for (var g = 0; g < groups.Length; g++)
        {
            var group = groups[g];
            var total = group.Sum(i => _measure.Measure(i.Text, i.Size, i.Bold)) + group.Skip(1).Sum(i => 0.26 * i.Size);
            var atEnd = para.Rtl == (g == 0);
            var x = atEnd ? left + width - total - (para.Rtl ? indent : 0) : left + (para.Rtl ? 0 : indent);
            foreach (var i in Bidi.Reorder([.. group.Select(i => i.Text)], para.Rtl))
            {
                var item = group[i];
                var w = _measure.Measure(item.Text, item.Size, item.Bold);
                var at = x;
                words[done + i] = new Word(item.Text, new Box(at, baseline - 0.8 * item.Size, w, 1.05 * item.Size), g > 0 && i == 0);
                if (item.Hidden is null) _drawing.Add((_page, false, c => c.Text(item.Text, at, baseline, item.Size, item.Bold, item.Colour)));
                x += w + 0.26 * item.Size;
            }
            done += group.Count;
        }
        if (para.Bullet && first && items[0].Hidden is null)
        {
            var at = para.Rtl ? left + width - 5 : left + 2;
            var ink = items[0].Colour; // The list is emptied before the page is drawn.
            _drawing.Add((_page, false, c => c.Text("•", at, baseline, size, false, ink)));
        }
        if (LineBuilder.Finish([.. words], _page, _block, para.Rtl, items[0].Hidden, source, size, items.All(i => i.Bold),
            visual: false, para.Bullet && first) is { } built) _lines.Add(built);
    }

    private static List<Item> Items(DocxReader.Para para)
    {
        var items = new List<Item>();
        var glue = false; // A word can be cut into several runs.
        var tab = false;
        foreach (var piece in para.Pieces)
        {
            if (piece.Text == "\n")
            {
                items.Add(new Item("\n", false, piece.Size, piece.Colour, piece.Hidden, false));
                glue = false;
                continue;
            }
            tab |= piece.Tab;
            var text = Normal.Clean(piece.Text);
            var parts = text.Split(' ');
            for (var i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0)
                {
                    glue = false;
                    continue;
                }
                var part = parts[i].Length > 120 ? parts[i][..120] : parts[i];
                if (i == 0 && glue && items.Count > 0 && items[^1].Hidden == piece.Hidden) items[^1] = items[^1] with { Text = items[^1].Text + part };
                else items.Add(new Item(part, piece.Bold, piece.Size, piece.Colour, piece.Hidden, tab));
                tab = false;
                glue = true;
            }
            if (text.EndsWith(' ')) glue = false;
        }
        return items;
    }
}
