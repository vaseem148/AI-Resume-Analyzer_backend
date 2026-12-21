using System.Buffers.Binary;
using System.IO.Compression;

namespace Sira.Samples;

/// <summary>Two small pictures without an image library: a face for the photo, and a phone number that no parser can read.</summary>
public static class Png
{
    private static readonly Dictionary<char, string> Digits = new()
    {
        ['0'] = "01110100011001110101110011000101110",
        ['1'] = "00100011000010000100001000010001110",
        ['2'] = "01110100010000100010001000100011111",
        ['3'] = "11111000100010000010000011000101110",
        ['4'] = "00010001100101010010111110001000010",
        ['5'] = "11111100001111000001000011000101110",
        ['6'] = "00110010001000011110100011000101110",
        ['7'] = "11111000010001000100010000100001000",
        ['8'] = "01110100011000101110100011000101110",
        ['9'] = "01110100011000101111000010001001100",
        ['+'] = "00000001000010011111001000010000000",
    };

    public static byte[] Phone(string number, (byte R, byte G, byte B) ink, (byte R, byte G, byte B) paper)
    {
        const int scale = 6;
        var columns = number.Sum(c => c == ' ' ? 3 : 6);
        int width = columns * scale, height = 9 * scale;
        var pixels = Fill(width, height, paper);
        var x = 0;
        foreach (var c in number)
        {
            if (Digits.TryGetValue(c, out var bits))
            {
                for (var i = 0; i < 35; i++)
                {
                    if (bits[i] == '1') Block(pixels, width, (x + i % 5) * scale, (1 + i / 5) * scale, scale, ink);
                }
            }
            x += c == ' ' ? 3 : 6;
        }
        return Encode(pixels, width, height);
    }

    public static byte[] Face((byte R, byte G, byte B) back, (byte R, byte G, byte B) front)
    {
        const int size = 160;
        var pixels = Fill(size, size, back);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                double dx = x - 80, head = y - 62, body = (y - 168) / 1.15;
                if (dx * dx + head * head < 30 * 30 || dx * dx + body * body < 58 * 58) Block(pixels, size, x, y, 1, front);
            }
        }
        return Encode(pixels, size, size);
    }

    private static byte[] Fill(int width, int height, (byte R, byte G, byte B) colour)
    {
        var pixels = new byte[width * height * 3];
        for (var i = 0; i < pixels.Length; i += 3) (pixels[i], pixels[i + 1], pixels[i + 2]) = colour;
        return pixels;
    }

    private static void Block(byte[] pixels, int width, int x, int y, int size, (byte R, byte G, byte B) colour)
    {
        for (var dy = 0; dy < size; dy++)
        {
            for (var dx = 0; dx < size; dx++)
            {
                var i = ((y + dy) * width + x + dx) * 3;
                (pixels[i], pixels[i + 1], pixels[i + 2]) = colour;
            }
        }
    }

    private static byte[] Encode(byte[] pixels, int width, int height)
    {
        using var stream = new MemoryStream();
        stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 2;
        Chunk(stream, "IHDR"u8, header);
        using (var data = new MemoryStream())
        {
            using (var zlib = new ZLibStream(data, CompressionLevel.Optimal, true))
            {
                for (var y = 0; y < height; y++)
                {
                    zlib.WriteByte(0);
                    zlib.Write(pixels, y * width * 3, width * 3);
                }
            }
            Chunk(stream, "IDAT"u8, data.ToArray());
        }
        Chunk(stream, "IEND"u8, []);
        return stream.ToArray();
    }

    private static void Chunk(MemoryStream stream, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        stream.Write(number);
        byte[] body = [.. type, .. data];
        stream.Write(body);
        var crc = 0xFFFFFFFFu;
        foreach (var b in body)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ crc >> 1 : crc >> 1;
        }
        BinaryPrimitives.WriteUInt32BigEndian(number, crc ^ 0xFFFFFFFFu);
        stream.Write(number);
    }
}
