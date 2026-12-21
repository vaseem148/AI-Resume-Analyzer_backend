using Sira.Core.Text;

namespace Sira.Core.Parsing;

/// <summary>A set of words and phrases, written as people write them and compared in their folded form.</summary>
public sealed class Phrases<T>
{
    private readonly Dictionary<string, List<(string[] Tokens, T Value)>> _byFirst = [];

    public Phrases(params (T Value, string Spellings)[] entries)
    {
        foreach (var (value, spellings) in entries)
        {
            foreach (var spelling in spellings.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var tokens = Tokenizer.Tokenize(spelling).Select(t => t.Text).ToArray();
                if (!_byFirst.TryGetValue(tokens[0], out var list)) _byFirst[tokens[0]] = list = [];
                list.Add((tokens, value));
            }
        }
        foreach (var list in _byFirst.Values) list.Sort((a, b) => b.Tokens.Length.CompareTo(a.Tokens.Length));
    }

    public IEnumerable<T> Values => _byFirst.Values.SelectMany(l => l.Select(x => x.Value));

    /// <summary>The longest phrase that begins at a token.</summary>
    public (T Value, int Length)? At(IReadOnlyList<Token> tokens, int i)
    {
        if (i < 0 || i >= tokens.Count || !_byFirst.TryGetValue(tokens[i].Text, out var list)) return null;
        foreach (var (phrase, value) in list)
        {
            if (i + phrase.Length > tokens.Count) continue;
            var same = true;
            for (var k = 1; k < phrase.Length && same; k++) same = tokens[i + k].Text == phrase[k];
            if (same) return (value, phrase.Length);
        }
        return null;
    }

    public IEnumerable<(T Value, int From, int Length)> FindIn(IReadOnlyList<Token> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (At(tokens, i) is not { } found) continue;
            yield return (found.Value, i, found.Length);
            i += found.Length - 1;
        }
    }

    public bool AnyIn(IReadOnlyList<Token> tokens) => FindIn(tokens).Any();

    /// <summary>The value if the tokens are this phrase and nothing else.</summary>
    public T? Whole(IReadOnlyList<Token> tokens) => At(tokens, 0) is { } found && found.Length == tokens.Count ? found.Value : default;
}

public enum Section { Header, Summary, Experience, Education, Skills, Languages, Certificates, Projects, Personal, Other }

public enum LanguageLevel { Unknown, Basic, Good, Fluent, Native }

public enum DegreeLevel { None, School, Diploma, Bachelor, Master, Doctor }

public enum VisaKind { None, Visit, Residence, Golden }

/// <summary>The vocabulary of CVs and job advertisements in English and Arabic.</summary>
public static class Words
{
    public static readonly Phrases<Section?> Headings = new(
        (Section.Summary, "summary, professional summary, career summary, executive summary, profile, professional profile, personal profile, about, about me, objective, career objective, personal statement, الملخص, الملخص المهني, نبذة, نبذة عني, نبذة شخصية, نبذة مختصرة, الهدف الوظيفي, الهدف المهني, الملف الشخصي, عني"),
        (Section.Experience, "experience, work experience, professional experience, employment, employment history, work history, career history, relevant experience, professional background, الخبرة, الخبرات, الخبرة العملية, الخبرات العملية, الخبرة المهنية, الخبرات المهنية, الخبرات الوظيفية, السجل الوظيفي, التاريخ الوظيفي"),
        (Section.Education, "education, education and training, academic background, academic qualifications, qualifications, educational background, التعليم, المؤهلات, المؤهلات العلمية, المؤهلات الأكاديمية, المؤهل العلمي, الدراسة, التحصيل العلمي"),
        (Section.Skills, "skills, key skills, technical skills, core skills, professional skills, core competencies, competencies, expertise, areas of expertise, technologies, tech stack, tools, tools and technologies, skills and tools, soft skills, it skills, computer skills, المهارات, المهارات التقنية, المهارات الأساسية, المهارات المهنية, المهارات والأدوات, المهارات الشخصية, الكفاءات, الأدوات, مجالات الخبرة"),
        (Section.Languages, "languages, language skills, language, اللغات, المهارات اللغوية, اللغة"),
        (Section.Certificates, "certifications, certificates, certification, licences, licenses, licences and certificates, certifications and licences, courses, training, professional development, courses and certificates, licenses and certifications, الشهادات, الشهادات المهنية, الدورات, الدورات التدريبية, الشهادات والدورات, التراخيص, الرخص والشهادات"),
        (Section.Projects, "projects, key projects, personal projects, selected projects, side projects, المشاريع, أبرز المشاريع, مشاريع مختارة"),
        (Section.Personal, "personal details, personal information, personal data, personal particulars, additional information, other information, البيانات الشخصية, المعلومات الشخصية, معلومات شخصية, بيانات شخصية, معلومات إضافية"),
        (Section.Other, "other, أخرى, references, interests, hobbies, hobbies and interests, awards, volunteering, publications, contact, contact details, contact me, declaration, المراجع, المعرفون, الهوايات, الاهتمامات, الجوائز, العمل التطوعي, التواصل, معلومات التواصل, بيانات التواصل, معلومات الاتصال, للتواصل"));

    public static readonly Phrases<int> Months = new(
        (1, "january, jan, يناير, كانون الثاني, جانفي"), (2, "february, feb, فبراير, شباط, فيفري"), (3, "march, mar, مارس, آذار"),
        (4, "april, apr, أبريل, ابريل, إبريل, نيسان, أفريل"), (5, "may, مايو, أيار, ماي"), (6, "june, jun, يونيو, يونيه, حزيران, جوان"),
        (7, "july, jul, يوليو, يوليه, تموز, جويلية"), (8, "august, aug, أغسطس, آب, أوت"), (9, "september, sep, sept, سبتمبر, أيلول"),
        (10, "october, oct, أكتوبر, تشرين الأول"), (11, "november, nov, نوفمبر, تشرين الثاني"), (12, "december, dec, ديسمبر, كانون الأول"));

    public static readonly Phrases<bool> Present = new(
        (true, "present, now, current, currently, today, date, ongoing, till now, to date, الآن, حتى الآن, حتى تاريخه, الحاضر, الوقت الحاضر, الوقت الحالي, اليوم, حاليا, حاليًا, مستمر"));

    public static readonly Phrases<bool> To = new((true, "to, until, till, الى, إلى, حتى, لغاية"));

    public static readonly Phrases<bool> Since = new((true, "since, منذ"));

    public static readonly Phrases<bool> Titles = new(
        (true, "engineer, developer, manager, accountant, nurse, analyst, officer, assistant, specialist, coordinator, executive, designer, lead, head, director, supervisor, consultant, technician, administrator, intern, trainee, teacher, driver, receptionist, agent, representative, architect, surveyor, auditor, clerk, secretary, chef, cook, waiter, cashier, operator, foreman, planner, recruiter, writer, editor, buyer, controller, programmer, scientist, tester, bookkeeper, generalist, associate, advisor, adviser, guard, electrician, storekeeper, translator, pharmacist, photographer, marketer, strategist, partner, founder, professor, lecturer, captain, attendant, concierge, housekeeper, barista"),
        (true, "مهندس, مهندسة, مطور, مطورة, مدير, مديرة, محاسب, محاسبة, ممرض, ممرضة, محلل, محللة, مسؤول, مسؤولة, مسئول, مساعد, مساعدة, أخصائي, أخصائية, اخصائي, منسق, منسقة, مصمم, مصممة, رئيس, رئيسة, مشرف, مشرفة, مستشار, مستشارة, فني, فنية, موظف, موظفة, معلم, معلمة, سائق, مندوب, مندوبة, كاتب, كاتبة, متدرب, متدربة, مدقق, مدققة, مبرمج, مبرمجة, سكرتير, سكرتيرة, أمين, باحث, طبيب, صيدلي, مترجم, مترجمة, مدرس, مدرسة لغة, مراقب, مخطط, مسوق, مسوقة, حارس, شيف"));

    /// <summary>Titles that say how high somebody stood. Nobody is promoted by a new wording.</summary>
    public static readonly Phrases<string> Ranks = new(
        ("senior", "senior, sr, أول, كبير"), ("lead", "lead, leader, principal, team lead, قائد فريق, قائد"), ("manager", "manager, مدير, مديرة"),
        ("head", "head, chief, رئيس, رئيسة"), ("director", "director, vp, vice president, president, ceo, cto, cfo, مدير عام, مدير تنفيذي"),
        ("supervisor", "supervisor, مشرف, مشرفة"), ("founder", "founder, co-founder, مؤسس"), ("expert", "expert, خبير"));

    public static readonly Phrases<bool> Company = new(
        (true, "llc, l.l.c, ltd, limited, inc, fzco, fze, fz llc, group, company, co, corporation, trading, contracting, holding, holdings, hospital, clinic, school, academy, university, hotel, hotels, resort, bank, restaurant, studio, agency, services, solutions, systems, technologies, logistics, consultants, consulting, industries, stores, store, foods, media, labs, properties, clinics, schools"),
        (true, "شركة, مؤسسة, مجموعة, مستشفى, عيادة, مدرسة, أكاديمية, جامعة, فندق, منتجع, بنك, مصرف, مطعم, استوديو, وكالة, متجر, مكتب, مصنع, مركز, معهد"));

    public static readonly Phrases<string> Places = new(
        ("Dubai", "dubai, دبي"), ("Abu Dhabi", "abu dhabi, أبوظبي, أبو ظبي"), ("Sharjah", "sharjah, الشارقة"), ("Ajman", "ajman, عجمان"),
        ("Ras Al Khaimah", "ras al khaimah, رأس الخيمة"), ("Fujairah", "fujairah, الفجيرة"), ("Al Ain", "al ain, العين"),
        ("UAE", "uae, u.a.e, united arab emirates, الإمارات, الإمارات العربية المتحدة"), ("Riyadh", "riyadh, الرياض"), ("Jeddah", "jeddah, جدة"),
        ("Dammam", "dammam, الدمام"), ("KSA", "ksa, saudi arabia, السعودية, المملكة العربية السعودية"), ("Doha", "doha, الدوحة"), ("Qatar", "qatar, قطر"),
        ("Muscat", "muscat, مسقط"), ("Oman", "oman, عمان"), ("Manama", "manama, المنامة"), ("Bahrain", "bahrain, البحرين"),
        ("Kuwait", "kuwait, الكويت"), ("Cairo", "cairo, القاهرة"), ("Alexandria", "alexandria, الإسكندرية"), ("Egypt", "egypt, مصر"),
        ("Amman", "amman"), ("Jordan", "jordan, الأردن"), ("Beirut", "beirut, بيروت"), ("Lebanon", "lebanon, لبنان"), ("Chennai", "chennai"),
        ("Mumbai", "mumbai"), ("Kochi", "kochi"), ("Bengaluru", "bengaluru, bangalore"), ("Hyderabad", "hyderabad"), ("Delhi", "delhi, new delhi"),
        ("India", "india, الهند"), ("Manila", "manila"), ("Philippines", "philippines, الفلبين"), ("Karachi", "karachi"), ("Lahore", "lahore"),
        ("Pakistan", "pakistan, باكستان"), ("London", "london, لندن"), ("Remote", "remote, عن بعد"));

    public static readonly Phrases<string> Languages = new(
        ("ar", "arabic, العربية, عربي, عربية"), ("en", "english, الإنجليزية, الانجليزية, إنجليزي, انجليزي, الإنكليزية"), ("hi", "hindi, الهندية"),
        ("ur", "urdu, الأردية, الأوردو"), ("fr", "french, الفرنسية"), ("ml", "malayalam, المالايالامية"), ("ta", "tamil, التاميلية"),
        ("tl", "tagalog, filipino, الفلبينية, التاغالوغية"), ("ru", "russian, الروسية"), ("zh", "chinese, mandarin, الصينية"), ("es", "spanish, الإسبانية"),
        ("de", "german, الألمانية"), ("fa", "persian, farsi, الفارسية"), ("bn", "bengali, البنغالية"), ("tr", "turkish, التركية"), ("it", "italian, الإيطالية"));

    public static readonly IReadOnlySet<string> LanguageCodes = Languages.Values.ToHashSet();

    public static readonly Phrases<LanguageLevel> Levels = new(
        (LanguageLevel.Native, "native, mother tongue, first language, bilingual, native speaker, اللغة الأم, لغة أم, لغتي الأم"),
        (LanguageLevel.Fluent, "fluent, fluently, fluency, excellent, proficient, professional, full professional, advanced, very good, strong, c1, c2, بطلاقة, طلاقة, ممتاز, ممتازة, متقدم, متقدمة, جيد جدا, جيدة جدا, إجادة تامة, يجيد, إجادة, تتقن, يتقن, إتقان"),
        (LanguageLevel.Good, "good, intermediate, conversational, working knowledge, b1, b2, جيد, جيدة, متوسط, متوسطة, محادثة"),
        (LanguageLevel.Basic, "basic, basics, beginner, elementary, a1, a2, مبتدئ, أساسي, أساسيات, مبادئ, أساسية"));

    public static readonly Phrases<DegreeLevel> Degrees = new(
        (DegreeLevel.Doctor, "phd, ph.d, doctorate, doctoral, دكتوراه, الدكتوراه"),
        (DegreeLevel.Master, "master's degree, masters degree, master's, masters, master degree, master of, msc, m.sc, mba, meng, m.tech, mcom, m.com, postgraduate, ماجستير, الماجستير"),
        (DegreeLevel.Bachelor, "bachelor's degree, bachelors degree, bachelor degree, bachelor's, bachelor, bachelors, bsc, b.sc, beng, b.eng, b.tech, btech, bcom, b.com, bba, university degree, undergraduate degree, بكالوريوس, البكالوريوس, ليسانس, شهادة جامعية, درجة جامعية, مؤهل جامعي"),
        (DegreeLevel.Diploma, "diploma, associate degree, higher diploma, دبلوم, دبلوما, الدبلوم"),
        (DegreeLevel.School, "high school, secondary school, higher secondary, الثانوية العامة, الثانوية, ثانوية عامة"));

    public static readonly Phrases<string> Fields = new(
        ("computing", "computer science, software engineering, information technology, computer engineering, information systems, computing, computer applications, it, علوم الحاسوب, علوم الحاسب, هندسة البرمجيات, تقنية المعلومات, نظم المعلومات, هندسة الحاسوب"),
        ("accounting", "accounting, commerce, accountancy, المحاسبة, محاسبة, التجارة"), ("finance", "finance, economics, banking, المالية, التمويل, الاقتصاد"),
        ("business", "business administration, business, management, business management, إدارة الأعمال, الإدارة"),
        ("civil", "civil engineering, structural engineering, construction management, الهندسة المدنية, هندسة مدنية, الهندسة الإنشائية"),
        ("mechanical", "mechanical engineering, الهندسة الميكانيكية, هندسة ميكانيكية"), ("electrical", "electrical engineering, electronics, الهندسة الكهربائية, هندسة كهربائية"),
        ("nursing", "nursing, التمريض, تمريض, علوم التمريض"), ("marketing", "marketing, communications, media, journalism, التسويق, الإعلام, تسويق"),
        ("hr", "human resources, human resource management, psychology, الموارد البشرية, موارد بشرية"),
        ("hospitality", "hospitality, hospitality management, hotel management, tourism, إدارة الضيافة, الضيافة, السياحة, السياحة والفندقة, إدارة الفنادق"),
        ("data", "statistics, mathematics, data science, الإحصاء, الرياضيات, علم البيانات"), ("design", "graphic design, fine arts, design, التصميم, الفنون الجميلة"),
        ("supplychain", "supply chain, logistics, supply chain management, سلاسل الإمداد, اللوجستيات"), ("education", "education, التربية"), ("law", "law, القانون, الحقوق"));

    public static readonly Phrases<int> Numbers = new(
        (1, "one, سنة, عام"), (2, "two, سنتين, سنتان, عامين, عامان"), (3, "three, ثلاث, ثلاثة"), (4, "four, أربع, أربعة"), (5, "five, خمس, خمسة"),
        (6, "six, ست, ستة"), (7, "seven, سبع, سبعة"), (8, "eight, ثماني, ثمان, ثمانية"), (9, "nine, تسع, تسعة"), (10, "ten, عشر, عشرة"));

    public static readonly Phrases<bool> Years = new((true, "years, year, yrs, yr, سنوات, سنة, أعوام, عام, سنين"));

    // Personal details. They are found so that they can be left out.
    public static readonly Phrases<string> Nationalities = new(
        ("nationality", "emirati, egyptian, indian, pakistani, filipino, filipina, jordanian, syrian, lebanese, palestinian, sudanese, moroccan, tunisian, algerian, saudi, omani, qatari, kuwaiti, bahraini, yemeni, iraqi, bangladeshi, sri lankan, nepali, nigerian, kenyan, ghanaian, british, american, canadian, french, german, russian, ukrainian, georgian, turkish, iranian, south african, chinese, ethiopian, ugandan, irish, australian, italian, spanish, indonesian"),
        ("nationality", "إماراتي, إماراتية, مصري, مصرية, هندي, هندية, باكستاني, باكستانية, أردني, أردنية, سوري, سورية, لبناني, لبنانية, فلسطيني, فلسطينية, سوداني, سودانية, مغربي, مغربية, تونسي, تونسية, جزائري, جزائرية, سعودي, سعودية, عماني, عمانية, قطري, كويتي, بحريني, يمني, عراقي, عراقية, فلبيني, فلبينية"));

    public static readonly Phrases<string> PersonalLabels = new(
        ("nationality", "nationality, citizenship, country of origin, الجنسية"), ("birth", "date of birth, dob, d.o.b, birth date, birthdate, born, place of birth, تاريخ الميلاد, مكان الميلاد, تاريخ ومكان الميلاد"),
        ("age", "age, العمر, السن"), ("gender", "gender, sex, الجنس, النوع"), ("marital", "marital status, civil status, الحالة الاجتماعية, الحالة العائلية"),
        ("religion", "religion, الديانة, الدين"), ("family", "children, dependents, number of children, father's name, husband's name, عدد الأطفال, اسم الأب"),
        ("passport", "passport number, passport no, passport, جواز السفر, رقم الجواز"), ("body", "height, weight, blood group, الطول, الوزن, فصيلة الدم"));

    public static readonly Phrases<string> PersonalWords = new(
        ("gender", "male, female, ذكر, أنثى"), ("marital", "married, single, divorced, widowed, unmarried, متزوج, متزوجة, أعزب, عزباء, مطلق, مطلقة"),
        ("religion", "muslim, christian, hindu, مسلم, مسلمة, مسيحي, مسيحية"));

    /// <summary>Labels of the short facts in a CV; a value ends where the next label begins.</summary>
    public static readonly Phrases<string> FactLabels = new(
        ("visa", "visa status, visa type, visa, residency status, residence status, حالة التأشيرة, نوع التأشيرة, التأشيرة, الإقامة, نوع الإقامة, حالة الإقامة"),
        ("licence", "driving licence, driving license, driver's licence, driver's license, رخصة القيادة, رخصة قيادة"),
        ("notice", "notice period, availability, available from, فترة الإشعار, مدة الإشعار, تاريخ الالتحاق"),
        ("contact", "phone, mobile, email, e-mail, tel, telephone, address, location, linkedin, website, الهاتف, الجوال, البريد الإلكتروني, العنوان, هاتف, جوال, بريد"));

    public static readonly Phrases<VisaKind> Visas = new(
        (VisaKind.Golden, "golden visa, green visa, الإقامة الذهبية, إقامة ذهبية, تأشيرة ذهبية, الإقامة الخضراء"),
        (VisaKind.Residence, "residence visa, residency visa, resident visa, employment visa, work visa, family visa, spouse visa, husband visa, freelance visa, residence permit, transferable visa, own visa, transferable, إقامة سارية, إقامة قابلة للتحويل, تأشيرة إقامة, إقامة عمل, تأشيرة عمل, إقامة عائلية, قابلة للتحويل, إقامة"),
        (VisaKind.Visit, "visit visa, tourist visa, visitor visa, cancelled visa, تأشيرة زيارة, زيارة, تأشيرة سياحية"));

    public static readonly Phrases<bool> Licence = new(
        (true, "driving licence, driving license, driver's licence, driver's license, driving licenses, رخصة قيادة, رخصة القيادة, رخصة قيادة إماراتية, رخصة سياقة"));
}
