using System.Globalization;
using System.Runtime.CompilerServices;
using CsCheck;
using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Scoring;
using Sira.Samples;

namespace Sira.Tests.Support;

/// <summary>Made up people as files, and the advertisements that they are compared with.</summary>
internal static class People
{
    public static readonly DateOnly Today = new(2026, 12, 1);

    private static readonly string[] English = ["backend", "accountant", "civil", "nurse", "marketer", "hotel", "analyst"];

    /// <summary>Seeds that neither the tuning nor the published measurement uses.</summary>
    public static readonly Gen<int> Seeds = Gen.Int[300_000, 390_000];

    [ModuleInitializer]
    public static void SameNumbersEverywhere() => CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    public static string Profession(int seed) => English[seed % English.Length];

    public static CvPlan Plan(int seed) => new Planner(seed, Today, noise: true).Person(Profession(seed), personal: seed % 3 != 0, gap: seed % 4 == 0, missingDates: seed % 5 == 0);

    public static byte[] File(int seed, DrawOptions? options = null) => Draw.File(Plan(seed), options ?? new DrawOptions((Layout)(seed % 7), Photo: seed % 2 == 0), seed);

    public static ReadDocument Document(int seed, DrawOptions? options = null) => CvReader.Read(File(seed, options)).Document;

    public static IReadOnlyList<Requirement> Requirements(int seed) => JobAdReader.Default.Read(new AdWriter(seed).Write(Profession(seed)).Text).Requirements;

    public static Analysis Analyse(ReadDocument document, IReadOnlyList<Requirement> requirements, params Edit[] edits) => Analysis.Run(document, edits, requirements, Today);

    /// <summary>A document of plain lines, without a file.</summary>
    public static ReadDocument Lines(params string[] lines) => new()
    {
        Kind = FileKind.Docx,
        Pages = [new PageSize(595, 842)],
        Lines = [.. lines.Select((text, i) =>
        {
            var bullet = text.StartsWith("- ", StringComparison.Ordinal);
            var box = new Box(50, 40 + 16 * i, 400, 12);
            return new Line
            {
                Id = i, Page = 0, Para = i, Box = box, Size = i == 0 ? 20 : 10, Bold = i == 0, Bullet = bullet, Rtl = Sira.Core.Text.Normal.MostlyArabic(text),
                Words = [.. (bullet ? text[2..] : text).Split(' ').Select(w => new Word(w, box))],
            };
        })],
    };
}
