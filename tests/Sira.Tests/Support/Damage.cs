namespace Sira.Tests.Support;

internal static class Damage
{
    public static byte[] Mutate(byte[] original, Random random)
    {
        var file = original.ToArray();
        switch (random.Next(6))
        {
            case 0:
                return file[..random.Next(file.Length)];
            case 1:
                for (var i = random.Next(1, 60); i > 0; i--) file[random.Next(file.Length)] = (byte)random.Next(256);
                return file;
            case 2:
                var from = random.Next(file.Length);
                return [.. file[..from], .. file[(from + random.Next(file.Length - from))..]];
            case 3:
                var at = random.Next(file.Length);
                return [.. file[..at], .. file[random.Next(at + 1)..]];
            case 4:
                Array.Clear(file, random.Next(file.Length / 2), random.Next(file.Length / 2));
                return file;
            default:
                // Numbers in a PDF are lengths, positions and references: another number is another structure.
                for (var i = random.Next(5, 80); i > 0; i--)
                {
                    var p = random.Next(file.Length);
                    if (file[p] is >= (byte)'0' and <= (byte)'9') file[p] = (byte)random.Next('0', '9' + 1);
                }
                return file;
        }
    }
}
