namespace Sira.Samples;

/// <param name="Lines">For each skill one or two sentences; braces mark every skill that a sentence mentions.</param>
/// <param name="Plain">Sentences without any skill, some of them written as weakly as people write them.</param>
internal sealed record Profession(string Id, string[] Titles, string[] SeniorTitles, string Field, string Degree, string[] Employers,
    Dictionary<string, string[]> Lines, string[] Plain, string[] Certificates);

/// <summary>Everything made up that the samples consist of. Names and companies say themselves that they are examples.</summary>
internal static class Data
{
    public static readonly string[] FirstNames =
        ["Huda", "Omar", "Priya", "Daniel", "Mariam", "Karthik", "Ana", "Yusuf", "Leila", "Chidi", "Fatima", "Marco", "Aisha", "Rahul", "Sofia", "Bilal", "Grace", "Hassan", "Nina", "Tariq", "Joy", "Sami", "Elena", "Imran", "Meera", "Adam", "Rania", "Victor", "Zara", "Dev"];

    public static readonly HashSet<string> Women =
        ["Huda", "Priya", "Mariam", "Ana", "Leila", "Fatima", "Aisha", "Sofia", "Grace", "Nina", "Joy", "Elena", "Meera", "Rania", "Zara", "هدى", "مريم", "ليلى", "فاطمة", "رانيا", "سلمى", "أمل"];

    public static readonly string[] LastNames =
        ["Exampleton", "Samplewood", "Testwell", "Demoson", "Mockridge", "Al Mithali", "Al Tajribi", "Namouthaj", "Fictiva", "Specimen", "Draftson", "Placeholder", "Imaginov", "Madeupson", "Nobodi", "Pretendra"];

    public static readonly string[] ArabicFirst = ["هدى", "عمر", "مريم", "يوسف", "ليلى", "فاطمة", "حسن", "رانيا", "طارق", "سلمى", "كريم", "أمل"];

    public static readonly string[] ArabicLast = ["المثالي", "التجريبي", "النموذجي", "العيّناتي", "الافتراضي", "المفترض"];

    public static readonly string[] Cities = ["Dubai", "Abu Dhabi", "Sharjah", "Riyadh", "Doha", "Cairo", "Chennai", "Manila", "Amman"];

    public static readonly string[] ArabicCities = ["دبي", "أبوظبي", "الشارقة", "الرياض", "الدوحة", "القاهرة"];

    public static readonly string[] Nationalities = ["Egyptian", "Indian", "Filipino", "Jordanian", "British", "Pakistani", "Lebanese", "Kenyan", "Emirati", "Georgian"];

    public static readonly Dictionary<string, string[]> Spellings = new()
    {
        ["aspnet"] = ["ASP.NET Core", "ASP.NET Core", "ASP.NET", "ASP.NET Web API"],
        ["efcore"] = ["Entity Framework", "EF Core", "Entity Framework Core"],
        ["dotnet"] = [".NET", ".NET Core", ".NET 8", "dotnet"],
        ["postgresql"] = ["PostgreSQL", "PostgreSQL", "Postgres"],
        ["sqlserver"] = ["SQL Server", "MS SQL", "T-SQL"],
        ["kubernetes"] = ["Kubernetes", "K8s", "AKS"],
        ["docker"] = ["Docker", "Docker Compose"],
        ["cicd"] = ["CI/CD", "continuous integration"],
        ["rest"] = ["REST APIs", "RESTful APIs", "Web APIs"],
        ["unittesting"] = ["unit tests", "xUnit", "unit testing"],
        ["javascript"] = ["JavaScript", "JS"],
        ["react"] = ["React", "React.js", "ReactJS"],
        ["nodejs"] = ["Node.js", "NodeJS"],
        ["azure"] = ["Azure", "Microsoft Azure"],
        ["aws"] = ["AWS", "Amazon Web Services"],
        ["vat"] = ["VAT", "VAT returns", "UAE VAT"],
        ["excel"] = ["Microsoft Excel", "Excel", "MS Excel"],
        ["accountspayable"] = ["accounts payable", "supplier invoices"],
        ["powerbi"] = ["Power BI", "PowerBI"],
        ["autocad"] = ["AutoCAD", "Auto CAD"],
        ["primavera"] = ["Primavera P6", "Primavera"],
        ["quantitysurveying"] = ["quantity surveying", "bills of quantities"],
        ["icu"] = ["ICU", "intensive care"],
        ["ehr"] = ["electronic medical records", "EMR"],
        ["sem"] = ["Google Ads", "PPC"],
        ["seo"] = ["SEO", "search engine optimisation"],
        ["googleanalytics"] = ["Google Analytics", "GA4"],
        ["opera"] = ["Opera PMS", "Oracle Opera"],
        ["git"] = ["Git", "GitHub"],
        ["rabbitmq"] = ["RabbitMQ"],
        ["machinelearning"] = ["machine learning", "scikit-learn"],
        ["hr"] = ["human resources", "HR"],
    };

    public static readonly Dictionary<string, string[]> ArabicSpellings = new()
    {
        ["vat"] = ["ضريبة القيمة المضافة"],
        ["excel"] = ["إكسل", "Excel"],
        ["accountspayable"] = ["الحسابات الدائنة", "فواتير الموردين"],
        ["sap"] = ["SAP", "ساب"],
        ["bankreconciliation"] = ["التسويات البنكية"],
        ["financialreporting"] = ["التقارير المالية", "القوائم المالية"],
        ["payroll"] = ["الرواتب", "مسير الرواتب"],
        ["recruitment"] = ["التوظيف", "الاستقطاب"],
        ["autocad"] = ["أوتوكاد", "AutoCAD"],
        ["primavera"] = ["بريمافيرا", "Primavera P6"],
        ["odoo"] = ["Odoo", "أودو"],
    };

    public static readonly Profession[] English =
    [
        new("backend", ["Backend Developer", "Software Engineer", ".NET Developer"], ["Senior Backend Engineer", "Senior Software Engineer"], "computing", "BSc in Computer Science",
            ["Blue Falcon Example LLC", "Palm Sample Systems", "Oryx Specimen Logistics", "Lantern Demo Technologies", "Saffron Test Group", "Dune Mock Solutions"],
            new()
            {
                ["csharp"] = ["Wrote {csharp} services that handle {n},000 orders a day", "Refactored an old {csharp} code base and removed {n} dead modules"],
                ["dotnet"] = ["Moved {n} services from an old platform to {dotnet}", "Kept a {dotnet} product running for {n} business customers"],
                ["aspnet"] = ["Built {rest} with {aspnet} for booking and billing", "Added rate limits and caching to {n} {aspnet} endpoints"],
                ["efcore"] = ["Moved the data layer to {efcore} and deleted {n} stored procedures"],
                ["postgresql"] = ["Tuned slow {postgresql} queries and cut the report time by {p}%", "Split a large {postgresql} table into partitions without downtime"],
                ["sqlserver"] = ["Maintained {n} {sqlserver} databases and their nightly backups"],
                ["mysql"] = ["Designed the {mysql} schema of a warehouse application"],
                ["docker"] = ["Packed {n} services into {docker} images"],
                ["kubernetes"] = ["Ran {n} services on {kubernetes} with health checks and limits"],
                ["azure"] = ["Moved the platform to {azure} and lowered its monthly cost by {p}%"],
                ["aws"] = ["Hosted the customer portal on {aws}"],
                ["kafka"] = ["Connected order and stock services through {kafka}"],
                ["rabbitmq"] = ["Moved e-mails and exports to {rabbitmq} workers"],
                ["redis"] = ["Added a {redis} cache that answers {p}% of all reads"],
                ["unittesting"] = ["Raised the coverage of {unittesting} from {p}% to 85%"],
                ["cicd"] = ["Set up {cicd} so that a release takes {n} minutes"],
                ["react"] = ["Built the admin pages in {react}"],
                ["angular"] = ["Kept an {angular} back office up to date"],
                ["java"] = ["Wrote payment connectors in {java}"],
                ["python"] = ["Wrote {python} scripts that check invoices"],
                ["microservices"] = ["Split one large application into {n} {microservices}"],
                ["git"] = ["Reviewed changes of {n} colleagues on {git}"],
                ["graphql"] = ["Opened the product data to partners through {graphql}"],
            },
            ["Responsible for preparing the technical documents of the ordering system", "Was involved in the planning of the yearly budget for servers", "Helped new colleagues to find their way in the code", "Answered questions of the operations staff on a daily basis"],
            ["{azure} Developer Associate", "{scrum} Master certificate"]),
        new("accountant", ["Accountant", "General Accountant", "Junior Accountant"], ["Senior Accountant", "Chief Accountant"], "accounting", "Bachelor of Commerce in Accounting",
            ["Palm Sample Trading LLC", "Pearl Mock Foods", "Dune Demo Contracting", "Saffron Test Group", "Blue Falcon Example LLC"],
            new()
            {
                ["vat"] = ["Prepared and filed quarterly {vat} for {n} group companies"],
                ["ifrs"] = ["Prepared yearly statements under {ifrs} for the external auditors"],
                ["financialreporting"] = ["Closed the books within {n} working days and delivered {financialreporting}"],
                ["accountspayable"] = ["Handled {accountspayable} for {n}0 suppliers"],
                ["accountsreceivable"] = ["Followed up {accountsreceivable} and brought overdue amounts down by {p}%"],
                ["bankreconciliation"] = ["Did the {bankreconciliation} of {n} accounts every month"],
                ["payroll"] = ["Ran {payroll} for {n}0 employees through the wage protection system"],
                ["excel"] = ["Built {excel} models that replaced {n} manual lists"],
                ["sap"] = ["Posted journals and closed periods in {sap}"],
                ["odoo"] = ["Brought the books from paper to {odoo}"],
                ["quickbooks"] = ["Kept the books of {n} small companies in {quickbooks}"],
                ["tally"] = ["Entered daily vouchers in {tally}"],
                ["budgeting"] = ["Took part in {budgeting} for {n} departments"],
                ["corporatetax"] = ["Prepared the first {corporatetax} return of the company"],
                ["auditing"] = ["Answered all questions of the {auditing} team on time"],
            },
            ["Responsible for preparing monthly reports for the management", "Kept contracts and receipts in order", "Trained {n} new members of the finance office", "Worked on the move of the archive to a new building"],
            ["{cma}, part one", "{acca}, seven papers passed"]),
        new("civil", ["Civil Engineer", "Site Engineer"], ["Senior Civil Engineer", "Project Engineer"], "civil", "BSc in Civil Engineering",
            ["Dune Demo Contracting", "Oryx Specimen Builders LLC", "Lantern Sample Consultants", "Saffron Test Group"],
            new()
            {
                ["autocad"] = ["Drew shop drawings in {autocad} for {n} villas"], ["revit"] = ["Modelled a {n}-storey building in {revit}"],
                ["primavera"] = ["Kept the programme of the works in {primavera}"], ["quantitysurveying"] = ["Prepared {quantitysurveying} for tenders worth AED {n} million"],
                ["sitesupervision"] = ["Did daily {sitesupervision} of {n}0 workers"], ["hse"] = ["Held weekly {hse} talks, no lost day in {n} months"],
                ["structuraldesign"] = ["Checked the {structuraldesign} of foundations and slabs"], ["etabs"] = ["Analysed a tower of {n} floors in {etabs}"],
                ["dubaimunicipality"] = ["Obtained {dubaimunicipality} for {n} projects"], ["qaqc"] = ["Signed {qaqc} reports for concrete and steel"],
                ["fidic"] = ["Wrote variation claims under {fidic}"], ["msproject"] = ["Planned the works of {n} subcontractors in {msproject}"],
            },
            ["Responsible for writing the daily report to the client", "Walked the site with the consultant every morning", "Ordered materials for {n} crews"],
            ["{pmp}", "NEBOSH"]),
        new("nurse", ["Registered Nurse", "Staff Nurse"], ["Senior Staff Nurse", "Charge Nurse"], "nursing", "Bachelor of Science in Nursing",
            ["Pearl Mock Hospital", "Lantern Sample Clinic", "Oryx Specimen Hospital", "Palm Test Clinic"],
            new()
            {
                ["patientcare"] = ["Gave {patientcare} on a ward with {n}0 beds"], ["icu"] = ["Looked after two {icu} patients in each shift"],
                ["emergencycare"] = ["Did {emergencycare} for {n}0 patients a day"], ["medicationadministration"] = ["Took care of {medicationadministration} without a reported error in {n} years"],
                ["infectioncontrol"] = ["Checked {infectioncontrol} on {n} wards"], ["ehr"] = ["Kept {ehr} complete and up to date"],
            },
            ["Responsible for training {n} new nurses", "Explained the treatment to families in simple words", "Handed over every shift in writing"],
            ["{bls}", "{acls}", "{dha}"]),
        new("marketer", ["Digital Marketing Specialist", "Marketing Executive"], ["Digital Marketing Manager"], "marketing", "Bachelor in Marketing",
            ["Saffron Draft Studio", "Palm Sample Stores", "Blue Falcon Example LLC", "Marina Test Resort"],
            new()
            {
                ["seo"] = ["Raised organic visits by {p}% through {seo}"], ["sem"] = ["Ran {sem} campaigns with a budget of AED {n}0,000 a month"],
                ["metaads"] = ["Tested {n}0 {metaads} and kept the four best"], ["googleanalytics"] = ["Set up {googleanalytics} for {n} shops"],
                ["contentwriting"] = ["Did the {contentwriting} for a blog with {n},000 readers"], ["emailmarketing"] = ["Sent {emailmarketing} to {n}0,000 customers"],
                ["socialmedia"] = ["Planned {socialmedia} in two languages"], ["canva"] = ["Made visuals in {canva} within a day"],
                ["hubspot"] = ["Connected forms and sales in {hubspot}"], ["eventmanagement"] = ["Organised {eventmanagement} for {n}00 guests"],
                ["ecommerce"] = ["Opened an {ecommerce} shop with {n}00 products"],
            },
            ["Responsible for writing the weekly summary for the owners", "Was involved in the choice of a new agency", "Kept the photo archive in order"], ["{sem} certificate"]),
        new("hotel", ["Receptionist", "Guest Service Agent"], ["Front Office Supervisor"], "hospitality", "Diploma in Hotel Management",
            ["Marina Test Hotel", "Dune Demo Resort", "Lantern Sample Hotel", "Pearl Mock Suites"],
            new()
            {
                ["frontoffice"] = ["Worked at the {frontoffice} of a house with {n}00 rooms"], ["opera"] = ["Checked in {n}0 guests a day with {opera}"],
                ["reservations"] = ["Handled {reservations} by phone and e-mail"], ["complaints"] = ["Took over {complaints} and won back {p}% of the unhappy guests"],
                ["customerservice"] = ["Received the best marks for {customerservice} in {n} months"], ["pos"] = ["Balanced the {pos} at the end of each shift"],
                ["housekeeping"] = ["Agreed the order of the rooms with {housekeeping}"], ["foodandbeverage"] = ["Helped out in {foodandbeverage} on busy evenings"],
            },
            ["Responsible for answering letters of guests", "Booked tours and cars for guests", "Trained {n} trainees"], ["{firstaid}"]),
        new("analyst", ["Data Analyst", "Reporting Analyst"], ["Senior Data Analyst"], "data", "BSc in Statistics",
            ["Blue Falcon Example LLC", "Palm Sample Stores", "Oryx Specimen Logistics", "Pearl Mock Foods"],
            new()
            {
                ["sql"] = ["Wrote {sql} for {n}0 recurring questions"], ["powerbi"] = ["Built {n} {powerbi} reports for the board"],
                ["python"] = ["Cleaned {n} million rows with {python}"], ["excel"] = ["Replaced {n} {excel} files by one source"],
                ["tableau"] = ["Showed delivery times on a {tableau} map"], ["statistics"] = ["Used {statistics} to find why {p}% of the parcels came late"],
                ["dataengineering"] = ["Built {dataengineering} jobs that run every night"], ["machinelearning"] = ["Predicted demand with {machinelearning}, {p}% closer than before"],
                ["googleanalytics"] = ["Read {googleanalytics} for the online shop"], ["snowflake"] = ["Loaded sales data into {snowflake}"],
            },
            ["Responsible for preparing slides for the monthly meeting", "Explained numbers to people who do not like numbers", "Was involved in the choice of new software"], ["{powerbi} Data Analyst Associate"]),
    ];

    public static readonly Profession[] Arabic =
    [
        new("accountant", ["محاسب", "محاسب عام"], ["محاسب أول"], "accounting", "بكالوريوس في المحاسبة",
            ["شركة النموذج للتجارة", "مجموعة المثال للمقاولات", "شركة العيّنة الغذائية", "مؤسسة التجربة العامة"],
            new()
            {
                ["vat"] = ["إعداد إقرارات {vat} لعدد {n} شركات"], ["accountspayable"] = ["متابعة {accountspayable} لأكثر من {n}0 موردا"],
                ["bankreconciliation"] = ["إجراء {bankreconciliation} لعدد {n} حسابات كل شهر"], ["financialreporting"] = ["إعداد {financialreporting} خلال {n} أيام عمل"],
                ["excel"] = ["تصميم نماذج {excel} حلت محل {n} جداول يدوية"], ["payroll"] = ["تجهيز {payroll} لعدد {n}0 موظفا"], ["odoo"] = ["نقل الدفاتر من الورق إلى نظام {odoo}"],
                ["sap"] = ["ترحيل القيود وإقفال الفترات على نظام {sap}"],
            },
            ["مسؤول عن حفظ العقود والفواتير", "تدريب {n} موظفين جدد في القسم"], ["{cma}"]),
        new("civil", ["مهندس مدني", "مهندس موقع"], ["مهندس مدني أول"], "civil", "بكالوريوس في الهندسة المدنية",
            ["مجموعة المثال للمقاولات", "شركة النموذج للإنشاءات", "مكتب العيّنة الاستشاري"],
            new()
            {
                ["autocad"] = ["رسم المخططات التنفيذية ببرنامج {autocad} لعدد {n} فلل"], ["sitesupervision"] = ["{sitesupervision} اليومي على {n}0 عاملا"],
                ["quantitysurveying"] = ["{quantitysurveying} لمناقصات بقيمة {n} ملايين درهم"], ["primavera"] = ["متابعة البرنامج الزمني على {primavera}"],
                ["hse"] = ["عقد اجتماعات أسبوعية حول {hse}"], ["dubaimunicipality"] = ["استخراج {dubaimunicipality} لعدد {n} مشاريع"], ["revit"] = ["نمذجة مبنى من {n} طوابق على {revit}"],
                ["qaqc"] = ["توقيع تقارير {qaqc} للخرسانة والحديد"],
            },
            ["مسؤول عن كتابة التقرير اليومي للعميل", "طلب المواد لعدد {n} فرق"], ["{pmp}"]),
        new("hr", ["أخصائي موارد بشرية", "منسق موارد بشرية"], ["أخصائي موارد بشرية أول"], "hr", "بكالوريوس في إدارة الأعمال",
            ["شركة النموذج للتجارة", "فندق التجربة", "مستشفى العيّنة", "مجموعة المثال للمقاولات"],
            new()
            {
                ["recruitment"] = ["{recruitment} لعدد {n}0 وظيفة في السنة"], ["payroll"] = ["تجهيز {payroll} لعدد {n}00 موظف"], ["uaelabourlaw"] = ["تطبيق {uaelabourlaw} في العقود والإجازات"],
                ["onboarding"] = ["{onboarding} خلال الأسبوع الأول"], ["visaprocessing"] = ["إنجاز {visaprocessing} لعدد {n}0 موظفا"], ["performancemanagement"] = ["تنظيم {performancemanagement} مرتين في السنة"],
                ["hris"] = ["إدخال بيانات الموظفين في {hris}"], ["excel"] = ["متابعة الحضور في ملفات {excel}"],
            },
            ["مسؤول عن حفظ ملفات الموظفين", "الرد على أسئلة الموظفين"], []),
    ];
}
