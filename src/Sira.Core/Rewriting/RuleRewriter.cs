using System.Text.RegularExpressions;
using Sira.Core.Text;

namespace Sira.Core.Rewriting;

/// <summary>What could make a line stronger and only its owner can add.</summary>
public enum Tip { Number, Verb, Result, Length }

/// <summary>
/// Makes a line shorter and more direct with rules: "Responsible for preparing reports" becomes "Prepared reports".
/// Used without an API key, and whenever Claude gives no usable answer.
/// </summary>
public static partial class RuleRewriter
{
    private static readonly Dictionary<string, string> Past = new()
    {
        ["managing"] = "Managed",
        ["preparing"] = "Prepared",
        ["developing"] = "Developed",
        ["building"] = "Built",
        ["writing"] = "Wrote",
        ["leading"] = "Led",
        ["handling"] = "Handled",
        ["creating"] = "Created",
        ["designing"] = "Designed",
        ["maintaining"] = "Maintained",
        ["supervising"] = "Supervised",
        ["coordinating"] = "Coordinated",
        ["supporting"] = "Supported",
        ["monitoring"] = "Monitored",
        ["reviewing"] = "Reviewed",
        ["processing"] = "Processed",
        ["training"] = "Trained",
        ["testing"] = "Tested",
        ["planning"] = "Planned",
        ["organising"] = "Organised",
        ["organizing"] = "Organized",
        ["running"] = "Ran",
        ["analysing"] = "Analysed",
        ["analyzing"] = "Analyzed",
        ["updating"] = "Updated",
        ["checking"] = "Checked",
        ["implementing"] = "Implemented",
        ["negotiating"] = "Negotiated",
        ["recording"] = "Recorded",
        ["reconciling"] = "Reconciled",
        ["reporting"] = "Reported",
        ["selling"] = "Sold",
        ["assisting"] = "Assisted",
        ["answering"] = "Answered",
        ["scheduling"] = "Scheduled",
        ["inspecting"] = "Inspected",
        ["operating"] = "Operated",
        ["delivering"] = "Delivered",
        ["providing"] = "Provided",
        ["administering"] = "Administered",
        ["posting"] = "Posted",
        ["tracking"] = "Tracked",
        ["migrating"] = "Migrated",
        ["automating"] = "Automated",
        ["integrating"] = "Integrated",
        ["deploying"] = "Deployed",
        ["recruiting"] = "Recruited",
        ["overseeing"] = "Oversaw",
        ["keeping"] = "Kept",
        ["making"] = "Made",
        ["resolving"] = "Resolved",
        ["welcoming"] = "Welcomed",
        ["editing"] = "Edited",
    };

    // The Arabic verbal noun already reads as an entry of a CV; what goes is the padding in front of it.
    private static readonly string[] ArabicOpeners = ["كنت مسؤولا عن", "كنت مسؤولاً عن", "مسؤول عن", "مسؤولة عن", "المسؤولية عن", "قمت ب", "القيام ب", "تم "];

    public static List<string> Suggest(string line)
    {
        var text = Normal.Clean(line).Trim().TrimEnd('.');
        var result = Normal.MostlyArabic(text) ? Arabic(text) : English(text);
        return result.Length > 0 && !result.Equals(text, StringComparison.Ordinal) ? [result] : [];
    }

    public static List<Tip> Tips(string line)
    {
        var tokens = Tokenizer.Tokenize(line);
        var tips = new List<Tip>();
        if (!tokens.Any(t => t.Text.Any(char.IsDigit))) tips.Add(Tip.Number);
        if (WeakOpener().IsMatch(line) || VagueOpener().IsMatch(line) || ArabicOpeners.Any(o => line.StartsWith(o, StringComparison.Ordinal))) tips.Add(Tip.Verb);
        if (!Outcome().IsMatch(line)) tips.Add(Tip.Result);
        if (tokens.Count > 32) tips.Add(Tip.Length);
        return tips;
    }

    private static string English(string text)
    {
        var result = Padding().Replace(text, " ");
        result = InOrderTo().Replace(result, "to");
        result = Utilise().Replace(result, m => m.Value[^1] == 'g' ? "using" : m.Value.EndsWith("ed", StringComparison.OrdinalIgnoreCase) ? "used" : "use");
        result = DailyBasis().Replace(result, m => m.Groups[1].Value);
        result = Spaces().Replace(result, " ").Trim(' ', ',');
        result = Pronoun().Replace(result, "");
        if (WeakOpener().Match(result) is { Success: true } opener)
        {
            var rest = result[opener.Length..].TrimStart();
            var first = rest.Split(' ', 2);
            // Without a verb behind it ("responsible for payroll") the sentence stays: "managed" could already be too much.
            if (Past.TryGetValue(first[0].ToLowerInvariant(), out var past)) result = past + (first.Length > 1 ? " " + AlsoPast(first[1]) : "");
        }
        return result.Length == 0 ? "" : char.ToUpperInvariant(result[0]) + result[1..];
    }

    /// <summary>"... preparing invoices and posting payments": the second verb goes with the first.</summary>
    private static string AlsoPast(string rest) => SecondVerb().Replace(rest, m =>
        Past.TryGetValue(m.Groups[2].Value.ToLowerInvariant(), out var past) ? m.Groups[1].Value + past.ToLowerInvariant() : m.Value);

    private static string Arabic(string text)
    {
        foreach (var opener in ArabicOpeners)
        {
            if (!text.StartsWith(opener, StringComparison.Ordinal)) continue;
            var rest = text[opener.Length..].Trim();
            if (rest.Split(' ').Length > 1) return rest;
        }
        return text;
    }

    [GeneratedRegex(@"^(i was |i am |was |am )?(mainly |also |fully )?(responsible for|in charge of|tasked with|duties included|duties include|responsibilities included)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex WeakOpener();

    // "Involved in building" is not "built": the line gets a hint and keeps its words.
    [GeneratedRegex(@"^(i was |was )?(involved in|worked on|helped (with|to)|participated in)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex VagueOpener();

    [GeneratedRegex(@"^(I|We)\s+(?=[a-z]+(ed|t|e)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Pronoun();

    [GeneratedRegex(@"\s+(successfully|various|effectively|efficiently|basically|very|actively)(?=\s)|,?\s+etc\.?(?=\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Padding();

    [GeneratedRegex(@"\bin order to\b", RegexOptions.IgnoreCase)]
    private static partial Regex InOrderTo();

    [GeneratedRegex(@"\butili[sz](e|ed|ing)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Utilise();

    [GeneratedRegex(@"\bon a (daily|weekly|monthly) basis\b", RegexOptions.IgnoreCase)]
    private static partial Regex DailyBasis();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"(\band |, )([a-z]+ing)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SecondVerb();

    [GeneratedRegex(@"\b(which|so that|resulting|reduc\w+|increas\w+|improv\w+|sav(ed|ing)|cut|from .+ to)\b|%|مما|أدى|زيادة|خفض|تقليل|تحسين", RegexOptions.IgnoreCase)]
    private static partial Regex Outcome();
}
