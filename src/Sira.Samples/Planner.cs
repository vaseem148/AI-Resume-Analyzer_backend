using System.Text.RegularExpressions;
using Sira.Core.Parsing;
using Sira.Core.Skills;

namespace Sira.Samples;

/// <summary>How well somebody knows a skill in truth. The CV only shows traces of it.</summary>
public enum Knows { Not, Listed, Old, Now }

public enum DateStyle { ShortMonth, LongMonth, Slash, Iso, Years }

/// <summary>Invents people. The same seed gives the same people.</summary>
public sealed partial class Planner(int seed, DateOnly today, bool noise = false)
{
    private readonly Random _random = new(seed);

    /// <summary>Sentences with words that are skills elsewhere. Whoever counts keywords falls for them.</summary>
    private static readonly string[] Traps =
    [
        "Wrote the go to market plan with the owners", "Known for a swift response to customers", "Dealt with express parcels and returns", "Opened a second branch in the spring of that year",
        "Reported to the C level twice a year", "Had to react within an hour", "Took the rust off an old process", "Raised the unity between two departments",
    ];

    internal static Profession Find(string id, bool arabic) => (arabic ? Data.Arabic : Data.English).First(p => p.Id == id);

    public static IReadOnlyList<string> SkillsOf(string profession, bool arabic) => [.. Find(profession, arabic).Lines.Keys];

    public CvPlan Person(string profession, bool arabic = false, IReadOnlyDictionary<string, Knows>? knows = null, int? years = null, DateStyle? style = null,
        string? name = null, bool personal = false, bool gap = false, bool missingDates = false, IReadOnlyDictionary<string, string>? languages = null)
    {
        var p = Find(profession, arabic);
        knows ??= p.Lines.Keys.ToDictionary(k => k, _ => _random.NextDouble() switch { < 0.35 => Knows.Now, < 0.5 => Knows.Old, < 0.65 => Knows.Listed, _ => Knows.Not });
        var total = years ?? _random.Next(2, 13);
        var used = new HashSet<string>();
        var dates = style ?? (DateStyle)_random.Next(0, noise ? 5 : 4);
        var jobs = Jobs(p, knows, total, dates, arabic, gap, missingDates, used);
        var listed = knows.Where(k => k.Value == Knows.Listed || k.Value != Knows.Not && _random.NextDouble() < 0.7).Select(k => k.Key).OrderBy(_ => _random.Next()).ToList();
        foreach (var skill in listed) used.Add(skill);
        var first = Pick(arabic ? Data.ArabicFirst : Data.FirstNames);
        var last = Pick(arabic ? Data.ArabicLast : Data.LastNames);
        var full = name ?? $"{first} {last}";
        var certificate = p.Certificates.Length > 0 && _random.NextDouble() < 0.5 ? Pick(p.Certificates) : null;
        var spoken = languages ?? new Dictionary<string, string> { ["ar"] = Pick(["native", "fluent", "basic"]), ["en"] = Pick(["fluent", "good", "native"]) };
        var senior = total >= 7 && _random.NextDouble() < 0.7;
        return new CvPlan
        {
            Name = full,
            Headline = Pick(senior ? p.SeniorTitles : p.Titles),
            Arabic = arabic,
            Email = $"{(arabic ? "applicant" : full.Split(' ')[0].ToLowerInvariant())}{_random.Next(10, 99)}@example.com",
            Phone = $"+971 50 000 {_random.Next(1000, 9999)}",
            City = Pick(arabic ? Data.ArabicCities[..3] : Data.Cities[..3]),
            Summary = arabic
                ? $"خبرة {total} سنوات في العمل الميداني والمكتبي، مع عناية بالتفاصيل والمواعيد."
                : $"{total} years of practice, careful with details and deadlines, used to working with people from many countries.",
            Personal = personal ? Personal(arabic, full, 22 + total + _random.Next(0, 6)) : [],
            Visa = _random.NextDouble() < 0.6 ? arabic ? "إقامة سارية" : Pick(["Residence visa, transferable", "Employment visa", "Visit visa"]) : null,
            Licence = _random.NextDouble() < 0.4,
            Notice = _random.NextDouble() < 0.5 ? arabic ? "30 يوما" : Pick(["30 days", "Immediately", "2 months"]) : null,
            Jobs = jobs,
            SkillNames = [.. listed.Select(s => Typo(Spell(s, arabic)))],
            Education = [p.Degree + (arabic ? "، جامعة المثال، " : ", Example University, ") + (today.Year - total - _random.Next(0, 3))],
            Certificates = certificate is null ? [] : [Fill(certificate, arabic, used)],
            Languages = [.. spoken.Select(l => Language(l.Key, l.Value, arabic))],
            Skills = used,
        };
    }

    private List<JobPlan> Jobs(Profession p, IReadOnlyDictionary<string, Knows> knows, int years, DateStyle style, bool arabic, bool gap, bool missingDates, HashSet<string> used)
    {
        var count = years <= 2 ? 1 : years <= 6 ? 2 : years <= 9 ? 3 : 4;
        var now = Period.Month(today);
        var end = _random.NextDouble() < 0.75 ? now : now - _random.Next(2, 9);
        var present = end == now;
        var months = years * 12;
        var jobs = new List<JobPlan>();
        var employers = p.Employers.OrderBy(_ => _random.Next()).ToArray();
        for (var i = 0; i < count; i++)
        {
            var length = i == count - 1 ? months : Math.Max(8, months / (count - i) + _random.Next(-6, 7));
            months -= length;
            if (length < 3) break;
            var period = new Period(end - length + 1, end, i == 0 && present, style == DateStyle.Years);
            if (style == DateStyle.Years)
            {
                // Written in years, only the years are true.
                period = new Period(Period.Month(period.Start / 12, 7), period.Present ? now : Period.Month(Math.Max(period.End / 12, period.Start / 12 + 1), 6), period.Present, true);
            }
            var recent = i == 0 || i == 1 && (_random.NextDouble() < 0.5 || knows.Any(k => k.Value == Knows.Now && !used.Contains(k.Key)));
            var skills = knows.Where(k => k.Value == Knows.Now && recent || k.Value == Knows.Old && i == count - 1 && count > 1 || k.Value == Knows.Old && count == 1)
                .Select(k => k.Key).OrderBy(k => used.Contains(k)).ThenBy(_ => _random.Next()).Take(7);
            var bullets = skills.Select(s => Fill(Pick(p.Lines[s]), arabic, used)).ToList();
            bullets.Insert(_random.Next(0, bullets.Count + 1), Fill(Pick(p.Plain), arabic, used));
            if (noise && !arabic && _random.NextDouble() < 0.4) bullets.Add(Pick(Traps));
            var titles = i == 0 && years >= 7 ? p.SeniorTitles : p.Titles;
            jobs.Add(new JobPlan(Pick(titles), employers[i % employers.Length], Pick(arabic ? Data.ArabicCities : Data.Cities), period,
                missingDates && i == 1 ? null : Write(period, style, arabic), bullets));
            end = period.Start - 1 - (gap && i == 0 ? 9 : _random.NextDouble() < 0.2 ? _random.Next(3, 8) : 0);
            if (style == DateStyle.Years) end = period.Start - 1;
        }
        return jobs;
    }

    public static string Write(Period p, DateStyle style, bool arabic)
    {
        var (dash, now) = arabic ? (" - ", "حتى الآن") : style == DateStyle.LongMonth ? (" to ", "present") : (" – ", "Present");
        return Point(p.Start) + dash + (p.Present ? now : Point(p.End));

        string Point(int month)
        {
            var (year, m) = (month / 12, month % 12);
            if (arabic) return style is DateStyle.Slash or DateStyle.Iso ? $"{m + 1:00}/{year}" : style == DateStyle.Years ? $"{year}" : $"{ArabicMonths[m]} {year}";
            return style switch
            {
                DateStyle.ShortMonth => $"{Months[m][..3]} {year}",
                DateStyle.LongMonth => $"{Months[m]} {year}",
                DateStyle.Slash => $"{m + 1:00}/{year}",
                DateStyle.Iso => $"{year}-{m + 1:00}",
                _ => $"{year}",
            };
        }
    }

    private static readonly string[] Months =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    private static readonly string[] ArabicMonths =
        ["يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"];

    private List<string> Personal(bool arabic, string name, int age) => arabic
        ? ["الجنسية: مصرية", $"العمر: {age}", "الحالة الاجتماعية: " + (Data.Women.Contains(name.Split(' ')[0]) ? "متزوجة" : "متزوج")]
        : [$"Nationality: {Pick(Data.Nationalities)}", $"Age: {age}", $"Gender: {(Data.Women.Contains(name.Split(' ')[0]) ? "Female" : "Male")}", $"Marital status: {Pick(["Married", "Single"])}"];

    private static string Language(string code, string level, bool arabic) => arabic
        ? $"{(code == "ar" ? "العربية" : code == "en" ? "الإنجليزية" : "الفرنسية")}: {level switch { "native" => "اللغة الأم", "fluent" => "بطلاقة", "good" => "جيد", _ => "أساسي" }}"
        : $"{(code == "ar" ? "Arabic" : code == "en" ? "English" : code == "hi" ? "Hindi" : "French")} ({level})";

    private string Pick(string[] items) => items[_random.Next(items.Length)];

    private string Spell(string skill, bool arabic)
    {
        if (arabic && Data.ArabicSpellings.TryGetValue(skill, out var own)) return Pick(own);
        if (!arabic && Data.Spellings.TryGetValue(skill, out var spellings)) return Pick(spellings);
        return arabic ? SkillGraph.Default[skill].Arabic : SkillGraph.Default[skill].Name;
    }

    private string Fill(string text, bool arabic, HashSet<string> used)
    {
        text = Braces().Replace(text, m =>
        {
            var key = m.Groups[1].Value;
            if (key == "n") return _random.Next(3, 10).ToString();
            if (key == "p") return (_random.Next(2, 13) * 5).ToString();
            used.Add(key);
            var word = Typo(Spell(key, arabic));
            // Inside a sentence "complaint handling" has no capital, "SAP" keeps its own.
            return m.Index > 0 && !arabic && word.Length > 1 && char.IsUpper(word[0]) && word[1..].All(c => char.IsLower(c) || c is ' ' or '-') && IsCommon(key) ? char.ToLowerInvariant(word[0]) + word[1..] : word;
        });
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static bool IsCommon(string skill) => SkillGraph.Default[skill].Category is not ("language" or "framework" or "database" or "tool" or "cloud" or "devops" or "messaging" or "erp" or "certificate");

    /// <summary>One name in twenty-five is misspelt, as in life. Nobody finds all of those.</summary>
    private string Typo(string word)
    {
        if (!noise || word.Length < 6 || _random.NextDouble() > 0.04) return word;
        var i = _random.Next(2, word.Length - 1);
        return word[..(i - 1)] + word[i] + word[i - 1] + word[(i + 1)..];
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Braces();
}
