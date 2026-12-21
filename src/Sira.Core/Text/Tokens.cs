namespace Sira.Core.Text;

/// <param name="Text">Folded, Arabic prefixes removed: what comparisons use.</param>
/// <param name="Raw">As written, for names whose capitals matter ("Go", "Excel").</param>
/// <param name="Word">Index of the word that the token is part of.</param>
/// <param name="Before">Punctuation between this token and the one before it, for example "," or "/".</param>
public readonly record struct Token(string Text, string Raw, int Word, string Before);

public static class Tokenizer
{
    public static List<Token> Tokenize(string text) =>
        Tokenize(text.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    public static List<Token> Tokenize(IReadOnlyList<string> words)
    {
        var tokens = new List<Token>();
        var before = "";
        for (var w = 0; w < words.Count; w++)
        {
            var word = Normal.Clean(words[w]);
            var start = -1;
            for (var i = 0; i <= word.Length; i++)
            {
                var inside = i < word.Length && IsPart(word, i);
                if (inside)
                {
                    if (start < 0) start = i;
                    continue;
                }
                if (start >= 0)
                {
                    Add(word[start..i], w);
                    start = -1;
                }
                if (i < word.Length) before += word[i];
            }
        }
        return tokens;

        void Add(string raw, int w)
        {
            var trimmed = raw.TrimEnd('.', '\'');
            if (trimmed.Length > 0) tokens.Add(new Token(Normal.ArabicStem(Normal.Fold(trimmed)), trimmed, w, before));
            before = raw.EndsWith('.') ? "." : "";
        }
    }

    private static bool IsPart(string s, int i)
    {
        var c = s[i];
        if (char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) return true;
        var next = i + 1 < s.Length ? s[i + 1] : ' ';
        var prev = i > 0 ? s[i - 1] : ' ';
        return c switch
        {
            // "node.js", "asp.net", ".net", "3.5"; a full stop at the end is trimmed later.
            '.' => char.IsLetterOrDigit(next) || char.IsLetterOrDigit(prev),
            '#' => char.IsLetter(prev),
            '+' => char.IsLetterOrDigit(prev) || prev == '+' || char.IsDigit(next),
            '\'' or '’' => char.IsLetter(prev) && char.IsLetter(next),
            ',' or '٬' or '٫' => char.IsDigit(prev) && char.IsDigit(next),
            '%' or '٪' => char.IsDigit(prev),
            _ => false,
        };
    }
}
