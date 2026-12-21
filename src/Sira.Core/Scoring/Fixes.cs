using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Skills;

namespace Sira.Core.Scoring;

/// <summary>One change to the CV and the points that it brings.</summary>
/// <param name="Code">"skill.add", "skill.show", "language.level" and so on.</param>
/// <param name="Gain">
/// In tenths of a point. Not an estimate: the change is made on a copy, the copy is read and scored, and this is the
/// difference.
/// </param>
/// <param name="Edit">A first wording. The person completes it, and has to confirm what is new in it.</param>
public sealed record Fix(string Code, string Requirement, int Gain, Edit? Edit);

public static class Fixes
{
    public static List<Fix> Find(ReadDocument document, IReadOnlyList<Edit> edits, IReadOnlyList<Requirement> requirements, Analysis now, DateOnly today)
    {
        var fixes = new List<Fix>();
        foreach (var line in now.Score.Lines)
        {
            if (line.Earned >= line.Available || Code(line) is not { } code) continue;
            // An edit points to a line of the file, also when that line has been edited already.
            Edit? edit = line.Behind is { } behind && Template(now.Cv, line) is { } text
                ? new Edit(now.Edited.Origin[behind], EditKind.Insert, text, line.Requirement.Kind == RequirementKind.Skill && now.Cv.Jobs.Count > 0) : null;
            var gain = edit is null ? 0 : Analysis.Run(document, [.. edits, edit], requirements, today).Score.Total - now.Score.Total;
            if (edit is not null && gain <= 0)
            {
                edit = null;
                gain = 0;
                if (line.Factors.All(f => f.Code != "years.short")) continue;
                code = "years.short";
            }
            fixes.Add(new Fix(code, line.Requirement.Id, gain, edit));
        }
        return [.. fixes.OrderByDescending(f => f.Gain).ThenBy(f => f.Requirement.Length).ThenBy(f => f.Requirement, StringComparer.Ordinal)];
    }

    private static string? Code(ScoreLine line) => line.Requirement.Kind switch
    {
        RequirementKind.Experience => line.Evidence is null ? "dates.add" : "years.short",
        RequirementKind.Language => line.Evidence is null ? "language.add" : line.Factors[0].Code == "level.unknown" ? "language.level" : "language.lower",
        RequirementKind.Degree => line.Evidence is null ? "degree.add" : null,
        RequirementKind.Visa => "visa.add",
        RequirementKind.Licence => "licence.add",
        _ when line.Evidence is null => "skill.add",
        _ when line.Evidence.Match == MatchKind.Related => "skill.related",
        _ when line.Evidence.Place is not Place.Job => "skill.show",
        _ when line.Factors.Any(f => f.Code == "recency.unknown") => "dates.job",
        _ when line.Factors.Any(f => f.Code.StartsWith("recency.", StringComparison.Ordinal) && f.Value < 1) => "skill.recent",
        _ => "years.short",
    };

    private static string? Template(Cv cv, ScoreLine line)
    {
        var r = line.Requirement;
        switch (r.Kind)
        {
            case RequirementKind.Skill when line.Factors.Any(f => f.Code == "recency.unknown"):
                return null; // The dates of that job are missing, and only its owner knows them.
            case RequirementKind.Skill:
                var skill = r.Skills.Count > 0 ? SkillGraph.Default[r.Skills[0]] : null;
                var name = skill is null ? r.Terms[0] : cv.Arabic ? skill.Arabic : skill.Name;
                if (skill?.IsCertificate == true) return name;
                return cv.Arabic ? $"العمل باستخدام {name}" : $"Worked with {name}";
            case RequirementKind.Language when line.Evidence is null || line.Factors[0].Code == "level.unknown":
                var level = r.Level == LanguageLevel.Unknown ? LanguageLevel.Good : r.Level;
                return $"{Name(r.Language!, cv.Arabic)} ({Name(level, cv.Arabic)})";
            case RequirementKind.Degree when line.Evidence is null && r.Degree >= DegreeLevel.Diploma:
                return Name(r.Degree, cv.Arabic) + (r.Fields.Count > 0 ? (cv.Arabic ? " في " : " in ") + Name(r.Fields[0], cv.Arabic) : "");
            case RequirementKind.Visa:
                return cv.Arabic ? "حالة التأشيرة: إقامة سارية" : "Visa status: residence visa";
            case RequirementKind.Licence:
                return cv.Arabic ? "رخصة قيادة إماراتية سارية" : "UAE driving licence";
            default:
                return null;
        }
    }

    public static string Name(string code, bool arabic) => (arabic ? Arabic : English).GetValueOrDefault(code, code);

    private static string Name(LanguageLevel level, bool arabic) => Name(level.ToString(), arabic);

    private static string Name(DegreeLevel level, bool arabic) => Name(level.ToString(), arabic);

    private static readonly Dictionary<string, string> English = new()
    {
        ["ar"] = "Arabic",
        ["en"] = "English",
        ["hi"] = "Hindi",
        ["ur"] = "Urdu",
        ["fr"] = "French",
        ["ml"] = "Malayalam",
        ["ta"] = "Tamil",
        ["tl"] = "Tagalog",
        ["ru"] = "Russian",
        ["zh"] = "Mandarin",
        ["es"] = "Spanish",
        ["de"] = "German",
        ["fa"] = "Persian",
        ["bn"] = "Bengali",
        ["tr"] = "Turkish",
        ["it"] = "Italian",
        ["Native"] = "native",
        ["Fluent"] = "fluent",
        ["Good"] = "good",
        ["Basic"] = "basic",
        ["Doctor"] = "PhD",
        ["Master"] = "Master's degree",
        ["Bachelor"] = "Bachelor's degree",
        ["Diploma"] = "Diploma",
        ["computing"] = "computer science",
        ["civil"] = "civil engineering",
        ["mechanical"] = "mechanical engineering",
        ["electrical"] = "electrical engineering",
        ["business"] = "business administration",
        ["hr"] = "human resources",
        ["data"] = "statistics",
        ["design"] = "graphic design",
        ["supplychain"] = "supply chain",
    };

    private static readonly Dictionary<string, string> Arabic = new()
    {
        ["ar"] = "العربية",
        ["en"] = "الإنجليزية",
        ["hi"] = "الهندية",
        ["ur"] = "الأردية",
        ["fr"] = "الفرنسية",
        ["ml"] = "المالايالامية",
        ["ta"] = "التاميلية",
        ["tl"] = "الفلبينية",
        ["ru"] = "الروسية",
        ["zh"] = "الصينية",
        ["es"] = "الإسبانية",
        ["de"] = "الألمانية",
        ["fa"] = "الفارسية",
        ["bn"] = "البنغالية",
        ["tr"] = "التركية",
        ["it"] = "الإيطالية",
        ["Native"] = "اللغة الأم",
        ["Fluent"] = "بطلاقة",
        ["Good"] = "جيد",
        ["Basic"] = "أساسي",
        ["Doctor"] = "دكتوراه",
        ["Master"] = "ماجستير",
        ["Bachelor"] = "بكالوريوس",
        ["Diploma"] = "دبلوم",
        ["computing"] = "علوم الحاسوب",
        ["accounting"] = "المحاسبة",
        ["finance"] = "المالية",
        ["business"] = "إدارة الأعمال",
        ["civil"] = "الهندسة المدنية",
        ["mechanical"] = "الهندسة الميكانيكية",
        ["electrical"] = "الهندسة الكهربائية",
        ["nursing"] = "التمريض",
        ["marketing"] = "التسويق",
        ["hr"] = "الموارد البشرية",
        ["hospitality"] = "إدارة الضيافة",
        ["data"] = "الإحصاء",
        ["design"] = "التصميم",
        ["supplychain"] = "سلاسل الإمداد",
        ["education"] = "التربية",
        ["law"] = "القانون",
    };
}
