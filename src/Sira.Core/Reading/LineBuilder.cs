using Sira.Core.Text;

namespace Sira.Core.Reading;

/// <summary>One character on a page, with its box and the way it was drawn.</summary>
internal readonly record struct Glyph(string Text, double X, double Right, double Baseline, double Size, bool Bold, HiddenReason? Hidden);

/// <summary>Characters that stand next to each other without a wide gap.</summary>
internal sealed record Segment(IReadOnlyList<Glyph[]> Words, double X, double Right, double Baseline, double Size, bool Bold)
{
    public double Width => Right - X;

    public static List<Segment> FromGlyphs(IEnumerable<Glyph> glyphs)
    {
        var result = new List<Segment>();
        foreach (var row in Rows(glyphs, g => g.Baseline, g => g.Size))
        {
            var words = new List<Glyph[]>();
            var word = new List<Glyph>();
            double right = double.NaN;
            foreach (var g in row.OrderBy(g => g.X))
            {
                if (string.IsNullOrWhiteSpace(g.Text))
                {
                    EndWord();
                    continue;
                }
                if (!double.IsNaN(right))
                {
                    var gap = g.X - right;
                    if (gap > g.Size * 1.5) EndSegment();
                    else if (gap > g.Size * 0.14) EndWord();
                }
                word.Add(g);
                right = double.IsNaN(right) ? g.Right : Math.Max(right, g.Right);
            }
            EndSegment();

            void EndWord()
            {
                if (word.Count > 0) words.Add([.. word]);
                word.Clear();
            }

            void EndSegment()
            {
                EndWord();
                if (words.Count > 0)
                {
                    var all = words.SelectMany(w => w).ToList();
                    var size = all.Max(g => g.Size);
                    result.Add(new Segment([.. words], all.Min(g => g.X), all.Max(g => g.Right),
                        all.GroupBy(g => Math.Round(g.Baseline, 1)).MaxBy(g => g.Count())!.Key, size, all.Count(g => g.Bold) * 2 > all.Count));
                    words.Clear();
                }
                right = double.NaN;
            }
        }
        return result;
    }

    /// <summary>Groups things that stand on the same baseline, from the top of the page to the bottom.</summary>
    public static List<List<T>> Rows<T>(IEnumerable<T> items, Func<T, double> baseline, Func<T, double> size)
    {
        var rows = new List<List<T>>();
        double y = 0, s = 0;
        foreach (var item in items.OrderBy(baseline))
        {
            if (rows.Count > 0 && baseline(item) - y <= 0.35 * Math.Min(s, size(item)))
            {
                rows[^1].Add(item);
                continue;
            }
            rows.Add([item]);
            y = baseline(item);
            s = size(item);
        }
        return rows;
    }
}

/// <summary>
/// Finds the columns of a page. The page is cut where a strip of white runs down between two texts, and the cut goes on
/// inside the parts (recursive XY cut). What looks like a column but is only the dates at the right margin stays with
/// the lines that it belongs to.
/// </summary>
internal static class Columns
{
    private const int MinRows = 3;

    /// <returns>Blocks in reading order; each is a list of rows.</returns>
    public static List<List<List<Segment>>> Split(List<Segment> segments, bool rtl)
    {
        var blocks = new List<List<List<Segment>>>();
        Cut(segments, 0);
        return blocks;

        void Cut(List<Segment> part, int depth)
        {
            if (part.Count == 0) return;
            var rows = Segment.Rows(part, s => s.Baseline, s => s.Size);
            if (depth < 6 && rows.Count <= 220 && FindColumns(rows, rtl) is { } found)
            {
                Cut([.. rows.Take(found.From).SelectMany(r => r)], depth + 1);
                var inside = rows.Skip(found.From).Take(found.Count).SelectMany(r => r).ToList();
                var left = inside.Where(s => s.X < found.Gutter).ToList();
                var right = inside.Where(s => s.X >= found.Gutter).ToList();
                Cut(rtl ? right : left, depth + 1);
                Cut(rtl ? left : right, depth + 1);
                Cut([.. rows.Skip(found.From + found.Count).SelectMany(r => r)], depth + 1);
                return;
            }
            blocks.Add(rows);
        }
    }

    /// <summary>The longest run of rows with a white strip through all of them.</summary>
    private static (int From, int Count, double Gutter)? FindColumns(List<List<Segment>> rows, bool rtl)
    {
        if (rows.All(r => r.Count == 1) && rows.Select(r => Math.Round(r[0].X / 20)).Distinct().Count() < 2) return null;
        for (var count = rows.Count; count >= MinRows; count--)
        {
            for (var from = 0; from + count <= rows.Count; from++)
            {
                if (Gutter(rows, from, count, rtl) is { } x) return (from, count, x);
            }
        }
        return null;
    }

    private static bool HasYear(Segment s) => s.Words.Any(w =>
    {
        var digits = 0;
        foreach (var c in w.SelectMany(g => g.Text))
        {
            digits = char.IsDigit(c) ? digits + 1 : 0;
            if (digits == 4) return true;
        }
        return false;
    });

    private static double? Gutter(List<List<Segment>> rows, int from, int count, bool rtl)
    {
        var all = rows.GetRange(from, count).SelectMany(r => r).OrderBy(s => s.X).ToList();
        double min = all[0].X, max = all.Max(s => s.Right), reach = all[0].Right;
        var strips = new List<(double Width, double At)>();
        foreach (var s in all)
        {
            if (s.X - reach >= 9) strips.Add((s.X - reach, (s.X + reach) / 2));
            reach = Math.Max(reach, s.Right);
        }
        if (strips.Count == 0) return null;
        if (strips.Count > 1) KeepDatesWithTheirJobs();
        foreach (var (_, at) in strips.OrderByDescending(s => s.Width))
        {
            var left = Side(s => s.Right <= at);
            var right = Side(s => s.X >= at);
            if (left.Rows < MinRows || right.Rows < MinRows) continue;
            // Dates and places beside the text: short, fewer than the lines of the text, each on a line of it.
            if (IsMargin(left, right) || IsMargin(right, left) || IsDates(left) || IsDates(right)) continue;
            // Both sides have to begin near each other, otherwise it is an indented block below something else.
            if (left.Top < right.Bottom && right.Top < left.Bottom) return at;
        }
        return null;

        // Between two columns there can be a third strip, the dates of one of them. They belong to the side whose lines they share.
        void KeepDatesWithTheirJobs()
        {
            var edges = strips.ConvertAll(s => s.At);
            for (var i = 1; i < edges.Count; i++)
            {
                double a = edges[i - 1], b = edges[i], before = i > 1 ? edges[i - 2] : double.MinValue, after = i + 1 < edges.Count ? edges[i + 1] : double.MaxValue;
                if (!IsDates(Side(s => s.X >= a && s.Right <= b))) continue;
                int withLeft = 0, withRight = 0;
                foreach (var row in rows.GetRange(from, count).Where(r => r.Exists(s => s.X >= a && s.Right <= b)))
                {
                    if (row.Exists(s => s.Right <= a && s.X >= before)) withLeft++;
                    if (row.Exists(s => s.X >= b && s.Right <= after)) withRight++;
                }
                var toLeft = withLeft == withRight ? !rtl : withLeft > withRight;
                strips.RemoveAll(s => s.At == (toLeft ? a : b));
            }
        }

        (int Rows, double Width, double Shared, double Top, double Bottom, double Dates) Side(Func<Segment, bool> inside)
        {
            int n = 0, shared = 0, dates = 0;
            double width = 0, top = double.MaxValue, bottom = 0;
            for (var i = from; i < from + count; i++)
            {
                var own = rows[i].Where(inside).ToList();
                if (own.Count == 0) continue;
                n++;
                if (own.Count < rows[i].Count)
                {
                    shared++;
                    if (own.Exists(HasYear)) dates++;
                }
                width += own.Max(s => s.Right) - own.Min(s => s.X);
                top = Math.Min(top, own[0].Baseline);
                bottom = Math.Max(bottom, own[0].Baseline);
            }
            return (n, n == 0 ? 0 : width / n, n == 0 ? 0 : (double)shared / n, top, bottom, n == 0 ? 0 : (double)dates / n);
        }

        bool IsMargin((int Rows, double Width, double Shared, double Top, double Bottom, double Dates) a,
            (int Rows, double Width, double Shared, double Top, double Bottom, double Dates) b) =>
            a.Shared > 0.85 && a.Width < 0.3 * (max - min) && a.Rows <= 0.75 * b.Rows;

        // The dates of the jobs in a strip of their own, with a heading above or below them.
        bool IsDates((int Rows, double Width, double Shared, double Top, double Bottom, double Dates) a) =>
            a.Dates >= 0.5 && a.Width < 0.35 * (max - min);
    }
}

internal static class LineBuilder
{
    private const string BulletChars = "•·▪■◦●○‣⁃∙➢➤►▸✓✔–—-*";

    /// <summary>One line from the segments of a row, its words in the order in which a person reads them.</summary>
    public static Line? Build(List<Segment> row, int page, int block, bool pageRtl, HiddenReason? hidden, LineSource source = LineSource.Body)
    {
        var words = new List<Word>();
        foreach (var segment in row.OrderBy(s => s.X))
        {
            var first = true;
            foreach (var glyphs in segment.Words)
            {
                words.Add(new Word(ReadWord(glyphs), BoxOf(glyphs), first && words.Count > 0));
                first = false;
            }
        }
        return Finish(words, page, block, pageRtl, hidden, source, row.Max(s => s.Size), row.All(s => s.Bold), visual: true);
    }

    /// <param name="visual">The words come from left to right as on the page, not in reading order.</param>
    public static Line? Finish(List<Word> words, int page, int block, bool pageRtl, HiddenReason? hidden, LineSource source,
        double size, bool bold, bool visual, bool bullet = false)
    {
        words.RemoveAll(w => string.IsNullOrWhiteSpace(w.Text));
        if (words.Count == 0) return null;
        var text = string.Concat(words.Select(w => w.Text));
        var rtl = Normal.HasArabic(text) ? Normal.MostlyArabic(text) || pageRtl && !text.Any(char.IsAsciiLetter) : pageRtl && !text.Any(char.IsLetter);
        if (visual)
        {
            var order = Bidi.Reorder([.. words.Select(w => w.Text)], rtl);
            // A wide gap lies in front of a word on the page. In a line from the right it lies on the other side.
            var wide = words.Select((w, i) => w.Wide ? i : -1).Where(i => i > 0).Select(i => (words[i - 1], words[i])).ToList();
            var sorted = order.Select(i => words[i] with { Wide = false }).ToList();
            for (var i = 1; i < sorted.Count; i++)
            {
                if (wide.Any(p => Same(p, sorted[i - 1], sorted[i]))) sorted[i] = sorted[i] with { Wide = true };
            }
            words = sorted;
        }
        if (words.Count > 1 && IsBullet(words[0].Text))
        {
            words.RemoveAt(0);
            bullet = true;
        }
        else if (words[0].Text.Length > 1 && BulletChars[..15].Contains(words[0].Text[0], StringComparison.Ordinal))
        {
            words[0] = words[0] with { Text = words[0].Text[1..] };
            bullet = true;
        }
        words[0] = words[0] with { Wide = false };
        var box = words.Skip(1).Aggregate(words[0].Box, (b, w) => b.Union(w.Box));
        return new Line
        {
            Id = 0,
            Page = page,
            Block = block,
            Words = [.. words.Select(w => w with { Box = w.Box.Round() })],
            Box = box.Round(),
            Size = Math.Round(size, 1),
            Bold = bold,
            Rtl = rtl,
            Bullet = bullet,
            Hidden = hidden,
            Source = source,
        };

        static bool Same((Word A, Word B) pair, Word x, Word y) =>
            pair.A.Box == x.Box && pair.B.Box == y.Box || pair.A.Box == y.Box && pair.B.Box == x.Box;
    }

    public static bool IsBullet(string word) =>
        word.Length == 1 && (BulletChars.Contains(word[0], StringComparison.Ordinal) || word[0] is >= '\uE000' and <= '\uF8FF');

    /// <summary>Gives every line its number and joins the lines of a paragraph.</summary>
    public static List<Line> Number(IReadOnlyList<Line> lines)
    {
        var result = new List<Line>(lines.Count);
        var para = -1;
        var edges = lines.Where(l => l.Hidden is null).GroupBy(l => (l.Page, l.Block))
            .ToDictionary(g => g.Key, g => (Left: g.Min(l => l.Box.X), Right: g.Max(l => l.Box.Right)));
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (i == 0 || !Continues(lines[i - 1], line)) para++;
            result.Add(line with { Id = i, Para = para });
        }
        return result;

        bool Continues(Line above, Line line)
        {
            if (line.Bullet || line.Page != above.Page || line.Block != above.Block || line.Hidden != above.Hidden) return false;
            if (line.Bold != above.Bold || Math.Abs(line.Size - above.Size) > 0.6 || line.Rtl != above.Rtl) return false;
            if (line.Words.Any(w => w.Wide) || line.Box.Y - above.Box.Y > 1.9 * line.Size) return false;
            if (!edges.TryGetValue((line.Page, line.Block), out var edge)) return false;
            var width = edge.Right - edge.Left;
            // "Visa status: Employment visa" and "UAE driving licence" are two facts, also in a column that is just as wide.
            if (IsLabelled(line) || IsLabelled(above) && !IsOpen(above) && StartsLarge(line)) return false;
            // The line above is full, and this one begins where the text of the line above begins.
            var full = line.Rtl ? above.Box.X - edge.Left < 0.18 * width : edge.Right - above.Box.Right < 0.18 * width;
            var aligned = line.Rtl ? Math.Abs(line.Box.Right - above.Box.Right) < 4 : Math.Abs(line.Box.X - above.Box.X) < 4;
            return full && aligned;
        }

        static bool StartsLarge(Line line) => char.IsUpper(line.Words[0].Text[0]) || Normal.HasArabic(line.Words[0].Text);
        static bool IsLabelled(Line line) => StartsLarge(line) && line.Words.Take(3).Any(w => w.Text.EndsWith(':'));
        static bool IsOpen(Line line) => line.Words[^1].Text is "and" or "&" or "|" or "•" or "·" or "or" or "of" or "in" || line.Words[^1].Text[^1] is ',' or '،' or '/' or ':' or '-';
    }

    private static string ReadWord(Glyph[] glyphs)
    {
        var rtl = glyphs.Count(g => Normal.HasArabic(g.Text)) * 2 > glyphs.Length;
        var text = string.Concat((rtl ? glyphs.Reverse() : glyphs).Select(g => g.Text));
        if (rtl && text.Any(char.IsDigit)) text = FixDigits(text);
        return Normal.Clean(text).Trim();
    }

    /// <summary>Digits run from left to right, also inside an Arabic word.</summary>
    private static string FixDigits(string text)
    {
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (!char.IsDigit(chars[i])) continue;
            var end = i;
            while (end + 1 < chars.Length && char.IsDigit(chars[end + 1])) end++;
            Array.Reverse(chars, i, end - i + 1);
            i = end;
        }
        return new string(chars);
    }

    private static Box BoxOf(Glyph[] glyphs)
    {
        double x = glyphs.Min(g => g.X), right = glyphs.Max(g => g.Right), size = glyphs.Max(g => g.Size), y = glyphs[0].Baseline;
        return new Box(x, y - 0.8 * size, right - x, 1.05 * size);
    }
}
