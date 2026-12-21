using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Skills;
using Sira.Core.Text;

namespace Sira.Core.Rewriting;

public enum FactKind { Number, Skill, Name, Title, Claim, Word }

/// <param name="Elsewhere">The CV says so about another job, not about this one.</param>
public sealed record NewFact(FactKind Kind, string Text, bool Elsewhere);

/// <summary>
/// Compares a new wording with the CV and names every fact that the CV does not contain. It decides by looking things
/// up and never by asking a model, so a persuasive sentence has no better chance than a clumsy one.
/// </summary>
/// <remarks>When in doubt it reports a fact as new: a good sentence that is refused costs less than a false one that passes.</remarks>
public sealed class FactChecker
{
    private readonly SkillGraph _graph;
    private readonly HashSet<string> _entry = [], _all = [], _entryNumbers = [], _allNumbers = [];
    private readonly HashSet<string> _entrySkills = [], _allSkills = [], _entryRanks = [], _allRanks = [], _entryClaims = [], _allClaims = [];

    /// <summary>Words that turn a contribution into a success or a member into a boss. Each needs a word of its own group in the CV.</summary>
    private static readonly Phrases<string> Claims = new(
        ("leading", "led, leading, headed, managed, managing, directed, directing, supervised, supervising, oversaw, overseeing, spearheaded, owned, chaired, in charge, قاد, قدت, قيادة, أدار, أدرت, إدارة, ترأس, ترأست, أشرف, أشرفت, إشراف, الإشراف"),
        ("growth", "doubled, doubling, tripled, tripling, quadrupled, halved, halving, record, record-breaking, ضاعف, ضاعفت, مضاعفة"),
        ("award", "award, awards, awarded, award-winning, prize, honoured, honored, recognised, recognized, جائزة, جوائز, تكريم, كرم"),
        ("certified", "certified, licensed, accredited, chartered, معتمد, معتمدة, مرخص"),
        ("first", "first, best, sole, only, top, leading provider, number one, fastest, largest, biggest, الأول, الأولى, أفضل, أكبر, أسرع, الوحيد"),
        ("reach", "global, globally, international, internationally, worldwide, nationwide, regional, regionally, enterprise-wide, عالمي, عالمية, دولي, دولية, إقليمي, إقليمية"),
        ("team", "team, teams, cross-functional, colleagues, فريق, فرق, الفريق, زملاء"),
        ("frequency", "daily, يوميا, يومي, يومية"), ("weekly", "weekly, أسبوعي, أسبوعيا, أسبوعية"), ("monthly", "monthly, شهري, شهريا, شهرية"),
        ("yearly", "annual, annually, yearly, سنوي, سنويا, سنوية"),
        ("growing", "increased, increasing, grew, growing, boosted, raised, improved, improving, زاد, زيادة, رفع, تحسين, تحسن, حسنت"),
        ("saving", "reduced, reducing, cut, cutting, lowered, decreased, saved, saving, خفض, خفضت, تخفيض, قلل, تقليل, وفر, توفير"));

    private static readonly Phrases<string> Quantities = new(
        ("2", "two, twice, couple"), ("3", "three"), ("4", "four"), ("5", "five"), ("6", "six"), ("7", "seven"), ("8", "eight"), ("9", "nine"),
        ("10", "ten"), ("12", "twelve, dozen, dozens"), ("20", "twenty"), ("50", "fifty, half"), ("100", "hundred, hundreds, مئة, مئات, مائة"),
        ("1000", "thousand, thousands, ألف, آلاف"), ("1000000", "million, millions, مليون, ملايين"));

    // Verbs and small words that can begin an English sentence or stand in an Arabic one without stating anything.
    private static readonly HashSet<string> Safe = [.. Tokenizer.Tokenize(
        "built developed designed created wrote prepared maintained handled supported delivered implemented introduced organised organized planned ran tested " +
        "tracked trained updated used worked analysed analyzed answered arranged assisted checked cleaned closed coached collected completed conducted contributed " +
        "coordinated documented drafted edited ensured executed filed gathered guided helped identified inspected installed investigated kept launched logged made " +
        "monitored moved negotiated operated optimised optimized performed posted presented processed produced promoted provided published received reconciled " +
        "recorded recruited repaired replaced reported researched resolved responded reviewed scheduled served set shipped simplified sold solved sourced " +
        "standardised standardized streamlined submitted taught translated wrote migrated automated administered advised audited budgeted calculated configured " +
        "deployed drove engineered established evaluated formulated generated hosted integrated modelled modeled partnered refactored restored scaled secured " +
        "strengthened structured upgraded validated verified worked as for with in on at by the a an to from while using through across after before during " +
        "إعداد أعد أعددت تطوير طور طورت بناء بنى بنيت تصميم صمم صممت متابعة تابع تابعت تنفيذ نفذ نفذت تنظيم نظم نظمت مراجعة راجع راجعت كتابة كتب كتبت " +
        "تحليل حلل حللت استخدام باستخدام استخدم استخدمت العمل عمل عملت على في من إلى مع عن عبر خلال بين كل جميع هذا هذه ذلك التي الذي ما أو ثم حتى لدى كما بعد قبل " +
        "تنسيق نسق نسقت معالجة عالج عالجت تقديم قدم قدمت دعم دعمت المساهمة ساهم ساهمت المشاركة شارك شاركت صيانة تحديث حدث حدثت تسجيل سجل سجلت اختبار اختبر اختبرت " +
        "إنجاز أنجز أنجزت ضمان استقبال استقبل استقبلت الرد رد رددت حل حللت شرح شرحت تدريب درب دربت مراقبة راقب راقبت إجراء أجرى أجريت توثيق وثق وثقت بشكل بما يتعلق " +
        "تشغيل إطلاق أطلق أطلقت نشر نشرت بيع باع بعت شراء تسليم سلم سلمت حفظ جمع جمعت فحص فحصت تركيب ركب ركبت مهام أعمال عدد جديد جديدة").Select(t => t.Text)];

    private FactChecker(SkillGraph graph) => _graph = graph;

    /// <param name="line">The line that is rewritten, or behind which a new one is put.</param>
    public static FactChecker For(ReadDocument document, Cv cv, int line)
    {
        var checker = new FactChecker(SkillGraph.Default);
        var job = cv.Jobs.FirstOrDefault(j => line >= j.FirstLine && line <= j.LastLine);
        cv.Sections.TryGetValue(line, out var section);
        foreach (var l in document.Lines)
        {
            // Hidden text is no source: otherwise a white line would launder any claim.
            if (l.Hidden is not null || !cv.Sections.TryGetValue(l.Id, out var own)) continue;
            var inside = job is not null ? l.Id >= job.FirstLine && l.Id <= job.LastLine : own == section;
            checker.Learn(l, inside, own == Section.Skills);
        }
        return checker;
    }

    private void Learn(Line line, bool inside, bool list)
    {
        var tokens = Tokenizer.Tokenize([.. line.Words.Select(w => w.Text)]);
        void Put(HashSet<string> entry, HashSet<string> all, string value)
        {
            all.Add(value);
            if (inside) entry.Add(value);
        }

        foreach (var token in tokens) Put(_entry, _all, token.Text);
        foreach (var number in Numbers(tokens)) Put(_entryNumbers, _allNumbers, number.Value);
        foreach (var hit in _graph.FindIn(tokens, list))
        {
            foreach (var skill in _graph.Proves(hit.Skill)) Put(_entrySkills, _allSkills, skill);
        }
        foreach (var rank in Words.Ranks.FindIn(tokens)) Put(_entryRanks, _allRanks, rank.Value);
        foreach (var claim in Claims.FindIn(tokens)) Put(_entryClaims, _allClaims, claim.Value);
    }

    /// <summary>Facts of the new wording that this part of the CV does not contain. An empty list means: nothing new is claimed.</summary>
    public List<NewFact> Check(string text)
    {
        var tokens = Tokenizer.Tokenize(text);
        var facts = new List<NewFact>();
        var done = new bool[tokens.Count];
        foreach (var number in Numbers(tokens))
        {
            Test(FactKind.Number, number.From, number.Length, number.Value, _entryNumbers, _allNumbers);
        }
        foreach (var hit in _graph.FindIn(tokens))
        {
            // The words of the entry itself are never new, even where the graph reads more into them in another order.
            if (tokens.Skip(hit.From).Take(hit.To - hit.From + 1).All(t => _entry.Contains(t.Text))) continue;
            Test(FactKind.Skill, hit.From, hit.To - hit.From + 1, hit.Skill, _entrySkills, _allSkills);
        }
        foreach (var rank in Words.Ranks.FindIn(tokens)) Test(FactKind.Title, rank.From, rank.Length, rank.Value, _entryRanks, _allRanks);
        foreach (var claim in Claims.FindIn(tokens)) Test(FactKind.Claim, claim.From, claim.Length, claim.Value, _entryClaims, _allClaims);
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (done[i] || _all.Contains(token.Text) || Safe.Contains(token.Text) || !token.Raw.Any(char.IsLetter)) continue;
            var arabic = Normal.HasArabic(token.Raw);
            // Names have capitals in English. Arabic has none, so there every word has to be in the CV or be harmless.
            var name = token.Raw.Any(char.IsUpper) || token.Raw.Any(char.IsDigit);
            if (arabic) Add(FactKind.Word, i, 1, false);
            else if (name) Add(FactKind.Name, i, 1, false);
        }
        return facts;

        void Test(FactKind kind, int from, int length, string value, HashSet<string> entry, HashSet<string> all)
        {
            var known = entry.Contains(value);
            for (var i = from; i < from + length; i++) done[i] = true;
            if (!known) Add(kind, from, length, all.Contains(value));
        }

        void Add(FactKind kind, int from, int length, bool elsewhere)
        {
            var fact = new NewFact(kind, string.Join(' ', tokens.Skip(from).Take(length).Select(t => t.Raw)), elsewhere);
            for (var i = from; i < from + length; i++) done[i] = true;
            if (!facts.Contains(fact)) facts.Add(fact);
        }
    }

    /// <summary>"40%", "40 percent" and "٤٠٪" are one number; "40" is another one.</summary>
    private static IEnumerable<(string Value, int From, int Length)> Numbers(List<Token> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            var text = tokens[i].Text;
            if (text.Any(char.IsDigit))
            {
                if (text.Any(char.IsLetter) && !IsScaled(text)) continue; // "s3", "b2b" and "ga4" are names.
                var percent = text.EndsWith('%') || i + 1 < tokens.Count && tokens[i + 1].Text is "percent" or "per" or "بالمئه" or "بالمائه";
                var value = text.Trim('%', '+').Replace(",", "");
                if (value.EndsWith(".0", StringComparison.Ordinal)) value = value[..^2];
                yield return (value + (percent ? "%" : ""), i, 1);
            }
            else if (Quantities.At(tokens, i) is { } word)
            {
                yield return (word.Value, i, word.Length);
            }
            else if (Words.Numbers.At(tokens, i) is { Value: > 2 } arabic && Normal.HasArabic(tokens[i].Raw))
            {
                yield return (arabic.Value.ToString(), i, arabic.Length);
            }
        }

        // "2m", "10k", "3x"
        static bool IsScaled(string text) => char.IsDigit(text[0]) && text.Count(char.IsLetter) == 1 && char.IsLetter(text.TrimEnd('+')[^1]);
    }
}
