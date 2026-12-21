using System.Text.RegularExpressions;
using Sira.Core.Reading;
using Sira.Core.Text;

namespace Sira.Core.Parsing;

/// <summary>Who somebody is and how to reach them. What this part finds, the scoring never sees.</summary>
public sealed partial class CvParser
{
    private static readonly char[] NameEnds = [',', '|', '•', '·', '–', '—', '(', '،'];

    private static Contact ReadContact(List<Row> rows)
    {
        var at = new List<Mark>();
        string? email = null, phone = null;
        var links = new List<string>();
        foreach (var line in rows.Select(r => r.Line))
        {
            for (var i = 0; i < line.Words.Count; i++)
            {
                var text = Normal.Fold(line.Words[i].Text).Trim('(', ')', ',', ';', '|', '<', '>');
                if (Email().Match(text) is { Success: true } mail)
                {
                    email ??= mail.Value;
                    at.Add(new Mark(line.Id, i, i));
                }
                else if (Link().IsMatch(text))
                {
                    links.Add(text);
                    at.Add(new Mark(line.Id, i, i));
                }
                else if (PhoneEnd(line.Words, i) is { } end)
                {
                    phone ??= string.Join(' ', line.Words.Skip(i).Take(end - i + 1).Select(w => Normal.Fold(w.Text).Trim(',', '|')));
                    at.Add(new Mark(line.Id, i, end));
                    i = end;
                }
            }
        }
        var name = "";
        Mark? nameAt = null;
        if (FindName(rows, at) is { } found)
        {
            nameAt = found.At;
            name = string.Join(' ', found.Row.Line.Words.Skip(found.At.From).Take(found.At.To - found.At.From + 1).Select(w => w.Text)).Trim(',', '|', '-', ' ');
            at.Add(found.At);
            at.AddRange(Repeated(rows, [.. found.Name.Select(t => t.Text)]).Where(m => m != found.At));
        }
        var location = rows.Where(r => r.Section is Section.Header or Section.Personal or Section.Other).Take(24)
            .SelectMany(r => Words.Places.FindIn(r.Tokens).Select(p => p.Value)).Distinct().Take(2).ToList();
        return new Contact
        {
            Name = name,
            NameAt = nameAt,
            Email = email,
            Phone = phone,
            Location = location.Count > 0 ? string.Join(", ", location) : null,
            Links = links,
            At = at,
        };
    }

    /// <summary>The name again, for example at the foot of the second page.</summary>
    private static IEnumerable<Mark> Repeated(List<Row> rows, List<string> name)
    {
        if (name.Count < 2) yield break;
        foreach (var row in rows)
        {
            for (var i = 0; i + name.Count <= row.Tokens.Count; i++)
            {
                if (row.Tokens.Skip(i).Take(name.Count).Select(t => t.Text).SequenceEqual(name))
                {
                    yield return new Mark(row.Line.Id, row.Tokens[i].Word, row.Tokens[i + name.Count - 1].Word);
                }
            }
        }
    }

    /// <summary>"Name: Huda Example", or else the largest line near the top that can be a name.</summary>
    private static (Row Row, List<Token> Name, Mark At)? FindName(List<Row> rows, List<Mark> contact)
    {
        (Row Row, List<Token> Name, Mark At)? best = null;
        var bestSize = 0.0;
        foreach (var row in rows.Where(r => r.Line.Page == 0 && !r.Heading && !r.Line.Bullet).Take(60))
        {
            if (row.Section is not (Section.Header or Section.Personal or Section.Other)) continue;
            var label = row.Tokens[0].Text is "name" or "اسم" or "الاسم" ? 1
                : row.Tokens.Count > 1 && row.Tokens[0].Text == "full" && row.Tokens[1].Text == "name" ? 2 : 0;
            var name = row.Tokens.Skip(label).TakeWhile((t, i) => i == 0 || t.Before.IndexOfAny(NameEnds) < 0).ToList();
            if (name.Count is < 1 or > 5 || name.Exists(t => t.Text.Any(char.IsDigit))) continue;
            if (contact.Exists(m => m.Line == row.Line.Id && m.From <= name[^1].Word && m.To >= name[0].Word)) continue;
            if (label == 0 && !CanBeName(row, name)) continue;
            var size = row.Line.Size + (label > 0 ? 100 : 0) - row.Line.Id * 0.01;
            if (size <= bestSize) continue;
            bestSize = size;
            best = (row, name, new Mark(row.Line.Id, name[0].Word, name[^1].Word));
        }
        return best;
    }

    private static bool CanBeName(Row row, List<Token> name) =>
        !Words.Titles.AnyIn(name)
        && Words.Places.At(name, 0) is null
        && !(Words.PersonalLabels.At(name, 0) is { } label && (label.Length >= name.Count || name[label.Length].Before.Contains(':')))
        && Words.FactLabels.At(name, 0) is null
        && (name.Count > 1 || row.Line.Bold || row.Line.Size >= 14)
        && !name.Exists(t => t.Text is "curriculum" or "resume" or "cv" or "سيره" or "ذاتيه");

    private static int? PhoneEnd(IReadOnlyList<Word> words, int i)
    {
        var first = Normal.Fold(words[i].Text).Trim(',', '|', '(', ')');
        if (first.Length == 0 || first[0] is not ('+' or '0') || !first.All(IsPhoneChar)) return null;
        var digits = 0;
        var end = i;
        for (var k = i; k < words.Count && k < i + 6; k++)
        {
            var text = Normal.Fold(words[k].Text).Trim(',', '|');
            if (text.Length == 0 || !text.All(IsPhoneChar) || k > i && text[0] == '+') break;
            digits += text.Count(char.IsDigit);
            end = k;
        }
        return digits is >= 8 and <= 15 ? end : null;

        static bool IsPhoneChar(char c) => char.IsDigit(c) || c is '+' or '-' or '(' or ')' or '.';
    }

    /// <summary>"Nationality: Egyptian | Age: 31", and the same words without a label in the head of the CV.</summary>
    private static List<PersonalDetail> ReadPersonal(List<Row> rows, Contact contact)
    {
        var found = new List<PersonalDetail>();
        for (var r = 0; r < rows.Count; r++)
        {
            Read(rows[r], rows[r].Tokens, [.. rows[r].Line.Words.Select((_, i) => (rows[r].Line.Id, i))], 0);
            // "Marital" can end a line and "status: married" begin the next.
            if (r + 1 >= rows.Count || rows[r + 1].Line.Block != rows[r].Line.Block || rows[r + 1].Line.Page != rows[r].Line.Page) continue;
            Row[] pair = [rows[r], rows[r + 1]];
            Read(rows[r], Tokenizer.Tokenize([.. pair.SelectMany(p => p.Line.Words).Select(w => w.Text)]), [.. pair.SelectMany(p => p.Line.Words.Select((_, i) => (p.Line.Id, i)))], rows[r].Tokens.Count);
        }
        return found;

        // With a line break only the details whose label stands at it or runs over it.
        void Read(Row row, List<Token> tokens, List<(int Line, int Word)> at, int lineBreak)
        {
            var head = row.Section is Section.Header or Section.Personal || row.Line.Source is LineSource.Header or LineSource.Footer;
            for (var i = 0; i < (lineBreak > 0 ? lineBreak : tokens.Count); i++)
            {
                var end = -1;
                var kind = "";
                if (contact.At.Any(m => Covers(m, at[tokens[i].Word].Line, at[tokens[i].Word].Word))) continue;
                if ((Words.Licence.At(tokens, i)?.Length ?? Words.Visas.At(tokens, i)?.Length) is { } fact)
                {
                    i += fact - 1; // An Emirati driving licence says nothing about the driver.
                    continue;
                }
                if (Words.PersonalLabels.At(tokens, i) is { } label && IsLabel(tokens, i, label.Length, head))
                {
                    if (i + label.Length < lineBreak) continue;
                    kind = label.Value;
                    end = ValueEnd(tokens, i + label.Length);
                }
                else if (!head || lineBreak > 0)
                {
                    continue;
                }
                else if ((Words.PersonalWords.At(tokens, i) ?? Nationality(tokens, i)) is { } word)
                {
                    kind = word.Value;
                    end = i + word.Length - 1;
                }
                else if (Age(tokens, i) is { } length)
                {
                    kind = "age";
                    end = i + length - 1;
                }
                if (end < 0) continue;
                foreach (var part in at[tokens[i].Word..(tokens[end].Word + 1)].GroupBy(w => w.Line))
                {
                    var mark = new Mark(part.Key, part.Min(w => w.Word), part.Max(w => w.Word));
                    if (!found.Exists(p => Covers(p.At, mark.Line, mark.From) && Covers(p.At, mark.Line, mark.To))) found.Add(new PersonalDetail(kind, mark));
                }
                i = end;
            }
        }
    }

    private static bool IsLabel(List<Token> tokens, int i, int length, bool head) =>
        i + length < tokens.Count && (tokens[i + length].Before.Contains(':') || head && (i == 0 || tokens[i].Before.Length > 0));

    /// <summary>"French" is a language where another language or a level stands beside it.</summary>
    private static (string Value, int Length)? Nationality(List<Token> tokens, int i)
    {
        if (Words.Nationalities.At(tokens, i) is not { } found) return null;
        var language = Words.Languages.At(tokens, i) is not null
            && (Words.Levels.AnyIn(tokens) || Words.Languages.FindIn(tokens).Count() > 1);
        return language ? null : found;
    }

    private static int? Age(List<Token> tokens, int i)
    {
        if (tokens[i].Text.Length != 2 || !int.TryParse(tokens[i].Text, out var age) || age is < 16 or > 80) return null;
        if (Words.Years.At(tokens, i + 1) is not { } years) return null;
        var next = i + 1 + years.Length;
        if (next < tokens.Count && tokens[next].Text == "old") return next - i + 1;
        // "31 years" is an age only where nobody speaks of experience.
        var work = tokens.Exists(t => t.Text.StartsWith("experience", StringComparison.Ordinal) || t.Text.StartsWith("خبر", StringComparison.Ordinal));
        return tokens.Count - i <= 3 && !work ? next - i : null;
    }

    [GeneratedRegex(@"[a-z0-9._%+-]+@[a-z0-9-]+(\.[a-z0-9-]+)+")]
    private static partial Regex Email();

    [GeneratedRegex(@"^(https?://|www\.)|^[a-z0-9-]+(\.[a-z0-9-]+)*\.[a-z]{2,}/\S*$|^[a-z0-9-]+(\.[a-z0-9-]+)*\.(com|org|dev|ae|me|example)$")]
    private static partial Regex Link();
}
