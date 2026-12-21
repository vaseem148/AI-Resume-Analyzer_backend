namespace Sira.Core.Text;

/// <summary>
/// The order of words on a line that mixes Arabic with Latin words. A small part of the Unicode algorithm: whole words
/// only, one level of nesting, which is what CVs contain. The same function serves for reading a page and for drawing
/// one, because reversing twice gives the first order back.
/// </summary>
public static class Bidi
{
    /// <returns>Indexes of the words, from the first to the last in the other order.</returns>
    public static int[] Reorder(IReadOnlyList<string> words, bool rtl)
    {
        var order = Enumerable.Range(0, words.Count).ToArray();
        if (rtl) Array.Reverse(order);
        for (var i = 0; i < order.Length; i++)
        {
            var end = RunEnd(words, order, i, rtl);
            if (end < i) continue;
            Array.Reverse(order, i, end - i + 1);
            i = end;
        }
        return order;
    }

    /// <summary>
    /// End of the stretch in the other direction that begins at i, or -1. In Arabic text a number after a Latin word
    /// belongs to it ("Python 3"), so in the reversed order a stretch may begin with numbers.
    /// </summary>
    private static int RunEnd(IReadOnlyList<string> words, int[] order, int i, bool rtl)
    {
        var last = -1;
        for (var k = i; k < order.Length; k++)
        {
            var kind = KindOf(words[order[k]]);
            if (kind == (rtl ? 'L' : 'R')) last = k;
            else if (!rtl || kind != 'N') break;
        }
        return last;
    }

    /// <summary>L and R are words, N a number, and a dash or a bar separates: it is none of them.</summary>
    private static char KindOf(string word)
    {
        var kind = '-';
        foreach (var c in word)
        {
            if (Normal.IsArabic(c) && char.IsLetter(c)) return 'R';
            if (char.IsLetter(c)) return 'L';
            if (char.IsDigit(c)) kind = 'N';
        }
        return kind;
    }
}
