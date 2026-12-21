using System.Globalization;
using System.Text;

namespace Sira.Core.Text;

/// <summary>One spelling for everything that is compared: letters, digits, dashes and quotes of both scripts.</summary>
public static class Normal
{
    /// <summary>Readable text: Arabic presentation forms become letters again, odd spaces and dashes become plain ones.</summary>
    public static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormKC))
        {
            if (c is '\u00AD' or '\u200B' or '\u200C' or '\u200D' or '\u200E' or '\u200F' or '\uFEFF' or 'ـ') continue;
            if (c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069') continue;
            if (char.IsControl(c) || char.IsWhiteSpace(c)) sb.Append(' ');
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>For comparing: lower case, plain digits, and one form of the Arabic letters that people mix up.</summary>
    public static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in Clean(text))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' or 'ی' => 'ي',
                'ة' => 'ه',
                'ک' => 'ك',
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                '٪' => '%',
                '،' => ',',
                '؛' => ';',
                '٫' => '.',
                '٬' => ',',
                '–' or '—' or '−' or '‒' or '―' or '‐' or '‑' => '-',
                '’' or '‘' or '`' => '\'',
                '“' or '”' or '«' or '»' => '"',
                _ => char.ToLowerInvariant(c),
            });
        }
        return sb.ToString();
    }

    public static bool IsArabic(char c) =>
        c is >= '\u0600' and <= '\u06FF' or >= '\u0750' and <= '\u077F' or >= '\uFB50' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC';

    public static bool HasArabic(string text) => text.Any(IsArabic);

    /// <summary>More Arabic than Latin letters.</summary>
    public static bool MostlyArabic(string text)
    {
        int arabic = 0, latin = 0;
        foreach (var c in text)
        {
            if (IsArabic(c) && char.IsLetter(c)) arabic++;
            else if (char.IsLetter(c)) latin++;
        }
        return arabic > latin;
    }

    /// <summary>
    /// An Arabic word without "and", "with", "for" and "the", which are written as part of it. Used on both sides of
    /// every comparison, so a word that merely begins with one of these letters still equals itself.
    /// </summary>
    public static string ArabicStem(string word)
    {
        if (word.Length < 4 || !IsArabic(word[0])) return word;
        foreach (var prefix in Prefixes)
        {
            if (word.StartsWith(prefix, StringComparison.Ordinal) && word.Length - prefix.Length >= 3) return word[prefix.Length..];
        }
        return word[0] == 'ب' && word.Length >= 5 ? word[1..] : word;
    }

    private static readonly string[] Prefixes = ["وبال", "وال", "بال", "كال", "فال", "ولل", "لل", "ال", "و"];
}
