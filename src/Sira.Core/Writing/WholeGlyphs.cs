using System.Buffers.Binary;

namespace Sira.Core.Writing;

/// <summary>
/// Letters of a TrueType font can be put together from others, as most Arabic ones are from a shape and its dots. After
/// PdfPig has made such a font smaller, browsers draw many letters without their dots. So every letter gets an outline
/// of its own first.
/// </summary>
public static class WholeGlyphs
{
    private const int Words = 1, Offsets = 2, Scale = 8, More = 32, TwoScales = 64, Matrix = 128;

    private sealed record Outline(List<int> Ends, List<(int X, int Y, bool On)> Points);

    public static byte[] Of(byte[] font)
    {
        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        for (var i = 0; i < U16(font, 4); i++)
        {
            var entry = 12 + 16 * i;
            tables[System.Text.Encoding.ASCII.GetString(font, entry, 4)] = font.AsSpan(I32(font, entry + 8), I32(font, entry + 12)).ToArray();
        }
        var (glyf, loca, head, maxp) = (tables["glyf"], tables["loca"], tables["head"], tables["maxp"]);
        var isLong = U16(head, 50) == 1;
        int Start(int glyph) => isLong ? I32(loca, 4 * glyph) : 2 * U16(loca, 2 * glyph);

        var count = U16(maxp, 4);
        var places = new byte[4 * (count + 1)];
        using var shapes = new MemoryStream();
        int mostPoints = U16(maxp, 6), mostContours = U16(maxp, 8);
        for (var i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteInt32BigEndian(places.AsSpan(4 * i), (int)shapes.Length);
            var (from, to) = (Start(i), Start(i + 1));
            if (from == to) continue;
            if (I16(glyf, from) >= 0)
            {
                shapes.Write(glyf, from, to - from);
            }
            else
            {
                var outline = Read(glyf, Start, i, 0);
                (mostPoints, mostContours) = (Math.Max(mostPoints, outline.Points.Count), Math.Max(mostContours, outline.Ends.Count));
                Write(shapes, outline);
            }
            while (shapes.Length % 4 != 0) shapes.WriteByte(0);
        }
        BinaryPrimitives.WriteInt32BigEndian(places.AsSpan(4 * count), (int)shapes.Length);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(50), 1);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(6), (ushort)mostPoints);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(8), (ushort)mostContours);
        (tables["glyf"], tables["loca"]) = (shapes.ToArray(), places);
        return Join(font, tables);
    }

    private static Outline Read(byte[] glyf, Func<int, int> start, int glyph, int depth)
    {
        var all = new Outline([], []);
        var p = start(glyph);
        if (p == start(glyph + 1) || depth > 6) return all;
        var contours = I16(glyf, p);
        p += 10;
        if (contours >= 0) return ReadSimple(glyf, p, contours);
        int flags;
        do
        {
            flags = U16(glyf, p);
            var part = Read(glyf, start, U16(glyf, p + 2), depth + 1);
            p += 4;
            if ((flags & Offsets) == 0) throw new NotSupportedException("Parts that are placed by points");
            var (dx, dy) = (flags & Words) != 0 ? (I16(glyf, p), I16(glyf, p + 2)) : ((sbyte)glyf[p], (sbyte)glyf[p + 1]);
            p += (flags & Words) != 0 ? 4 : 2;
            double a = 1, b = 0, c = 0, d = 1;
            if ((flags & Scale) != 0) (a, d, p) = (Part(p), Part(p), p + 2);
            else if ((flags & TwoScales) != 0) (a, d, p) = (Part(p), Part(p + 2), p + 4);
            else if ((flags & Matrix) != 0) (a, b, c, d, p) = (Part(p), Part(p + 2), Part(p + 4), Part(p + 6), p + 8);
            var before = all.Points.Count;
            all.Ends.AddRange(part.Ends.Select(e => e + before));
            all.Points.AddRange(part.Points.Select(q => ((int)Math.Round(a * q.X + c * q.Y) + dx, (int)Math.Round(b * q.X + d * q.Y) + dy, q.On)));
        }
        while ((flags & More) != 0);
        return all;

        double Part(int at) => I16(glyf, at) / 16384.0;
    }

    private static Outline ReadSimple(byte[] glyf, int p, int contours)
    {
        var ends = Enumerable.Range(0, contours).Select(i => U16(glyf, p + 2 * i)).ToList();
        p += 2 * contours;
        p += 2 + U16(glyf, p);
        var count = contours == 0 ? 0 : ends[^1] + 1;
        var flags = new List<byte>(count);
        while (flags.Count < count)
        {
            var flag = glyf[p++];
            flags.Add(flag);
            if ((flag & 8) == 0) continue;
            for (var again = glyf[p++]; again > 0; again--) flags.Add(flag);
        }
        var x = Line(2, 16);
        var y = Line(4, 32);
        return new Outline(ends, [.. flags.Select((f, i) => (x[i], y[i], (f & 1) != 0))]);

        int[] Line(int shortBit, int sameBit)
        {
            var (values, value) = (new int[count], 0);
            for (var i = 0; i < count; i++)
            {
                if ((flags[i] & shortBit) != 0) value += (flags[i] & sameBit) != 0 ? glyf[p++] : -glyf[p++];
                else if ((flags[i] & sameBit) == 0) (value, p) = (value + I16(glyf, p), p + 2);
                values[i] = value;
            }
            return values;
        }
    }

    private static void Write(MemoryStream to, Outline outline)
    {
        var points = outline.Points;
        Put(outline.Ends.Count);
        foreach (var side in new[] { points.Min(q => q.X), points.Min(q => q.Y), points.Max(q => q.X), points.Max(q => q.Y) }) Put(side);
        foreach (var end in outline.Ends) Put(end);
        Put(0);
        foreach (var (_, _, on) in points) to.WriteByte(on ? (byte)1 : (byte)0);
        for (var i = 0; i < points.Count; i++) Put(points[i].X - (i > 0 ? points[i - 1].X : 0));
        for (var i = 0; i < points.Count; i++) Put(points[i].Y - (i > 0 ? points[i - 1].Y : 0));

        void Put(int value)
        {
            to.WriteByte((byte)(value >> 8));
            to.WriteByte((byte)value);
        }
    }

    private static byte[] Join(byte[] font, SortedDictionary<string, byte[]> tables)
    {
        var at = 12 + 16 * tables.Count;
        var all = new byte[at + tables.Values.Sum(t => (t.Length + 3) / 4 * 4)];
        font.AsSpan(0, 12).CopyTo(all);
        var i = 0;
        foreach (var (name, data) in tables)
        {
            var entry = all.AsSpan(12 + 16 * i++, 16);
            System.Text.Encoding.ASCII.GetBytes(name, entry);
            data.CopyTo(all, at);
            uint sum = 0;
            for (var k = at; k < at + data.Length; k += 4) sum += BinaryPrimitives.ReadUInt32BigEndian(all.AsSpan(k));
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], sum);
            BinaryPrimitives.WriteInt32BigEndian(entry[8..], at);
            BinaryPrimitives.WriteInt32BigEndian(entry[12..], data.Length);
            at += (data.Length + 3) / 4 * 4;
        }
        return all;
    }

    private static int U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));

    private static int I16(byte[] data, int at) => BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(at));

    private static int I32(byte[] data, int at) => BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at));
}
