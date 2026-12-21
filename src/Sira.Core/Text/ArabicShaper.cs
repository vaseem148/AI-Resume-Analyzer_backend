using System.Text;

namespace Sira.Core.Text;

/// <summary>Joins Arabic letters: the PDF writer draws one character at a time and knows nothing about scripts.</summary>
public static class ArabicShaper
{
    // Letter: isolated, final, initial, medial. Zero where the letter does not join to the next one.
    private static readonly Dictionary<char, char[]> Forms = Build();

    public static string Shape(string word)
    {
        if (!Normal.HasArabic(word)) return word;
        var sb = new StringBuilder(word.Length);
        for (var i = 0; i < word.Length; i++)
        {
            var c = word[i];
            if (!Forms.TryGetValue(c, out var forms))
            {
                sb.Append(c);
                continue;
            }
            var joinsBefore = i > 0 && Forms.TryGetValue(word[i - 1], out var p) && p[2] != 0;
            if (c == 'ل' && i + 1 < word.Length && LamAlef(word[i + 1]) is { } ligature)
            {
                sb.Append((char)(ligature + (joinsBefore ? 1 : 0)));
                i++;
                continue;
            }
            var joinsAfter = forms[2] != 0 && i + 1 < word.Length && Forms.TryGetValue(word[i + 1], out var n) && n[1] != 0;
            sb.Append(forms[(joinsBefore && forms[1] != 0, joinsAfter) switch
            {
                (true, true) => 3,
                (false, true) => 2,
                (true, false) => 1,
                _ => 0,
            }]);
        }
        return sb.ToString();
    }

    private static char? LamAlef(char next) => next switch
    {
        'آ' => '\uFEF5',
        'أ' => '\uFEF7',
        'إ' => '\uFEF9',
        'ا' => '\uFEFB',
        _ => null,
    };

    private static Dictionary<char, char[]> Build()
    {
        var map = new Dictionary<char, char[]>();
        var code = 0xFE80;
        // Order and number of forms as in the Unicode block "Arabic Presentation Forms-B".
        foreach (var (letter, count) in new (char, int)[]
        {
            ('ء', 1), ('آ', 2), ('أ', 2), ('ؤ', 2), ('إ', 2), ('ئ', 4), ('ا', 2), ('ب', 4), ('ة', 2), ('ت', 4), ('ث', 4),
            ('ج', 4), ('ح', 4), ('خ', 4), ('د', 2), ('ذ', 2), ('ر', 2), ('ز', 2), ('س', 4), ('ش', 4), ('ص', 4), ('ض', 4),
            ('ط', 4), ('ظ', 4), ('ع', 4), ('غ', 4), ('ف', 4), ('ق', 4), ('ك', 4), ('ل', 4), ('م', 4), ('ن', 4), ('ه', 4),
            ('و', 2), ('ى', 2), ('ي', 4),
        })
        {
            var forms = new char[4];
            for (var i = 0; i < count; i++) forms[i] = (char)(code + i);
            map[letter] = forms;
            code += count;
        }
        return map;
    }
}
