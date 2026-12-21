using System.Text;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Sira.Api.Data;
using Sira.Samples;

namespace Sira.Api;

/// <summary>What the program can do besides serving.</summary>
public static class Commands
{
    /// <summary>Writes the description that the web app makes its types from.</summary>
    public static async Task OpenApiAsync(WebApplication app, string file) =>
        await File.WriteAllTextAsync(file, await OpenApiTextAsync(app.Services), new UTF8Encoding(false));

    public static async Task<string> OpenApiTextAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var document = await scope.ServiceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1").GetOpenApiDocumentAsync();
        return (await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1)).ReplaceLineEndings("\n") + "\n";
    }

    /// <summary>Switches an account off. Its open sessions end with it, because every request looks at the account.</summary>
    public static async Task<int> DisableAsync(Db db, string? email)
    {
        DateTime? now = DateTime.UtcNow;
        var address = email?.Trim().ToLowerInvariant();
        var count = address is null ? 0 : await db.Users.Where(u => u.Email == address).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisabledAt, now));
        Console.WriteLine(count == 1 ? "The account is switched off." : "There is no such account.");
        return count == 1 ? 0 : 1;
    }

    public static void PrintMeasurements(int seed)
    {
        var m = Measure.Run(seed);
        Console.WriteLine($"Seeds from {seed}: {m.Cvs} CVs, {m.Ads} advertisements, {m.Ranking.Jobs} jobs with 20 applicants each. All of it is made up.");
        Console.WriteLine();
        Print("Skills in CVs", m.Skills);
        Print("Dates of jobs", m.Dates);
        Print("Requirements in ads", m.Requirements);
        Console.WriteLine($"{"Must or nice",-22} {m.NeedRight,9:P1}");
        Console.WriteLine($"{"Years",-22} {m.YearsRight,9:P1}");
        Console.WriteLine();
        Console.WriteLine($"{"Ranking",-34} {"Sira",9} {"keywords",9}");
        Console.WriteLine($"{"Pairs in the right order",-34} {m.Ranking.Sira,9:P1} {m.Ranking.Keywords,9:P1}   ({m.Ranking.Pairs} pairs)");
        Console.WriteLine($"{"Best five found in the first five",-34} {m.Ranking.SiraTop,9:P1} {m.Ranking.KeywordsTop,9:P1}");

        static void Print(string name, Quality q) => Console.WriteLine(
            $"{name,-22} {q.Precision,9:P1} precision {q.Recall,9:P1} recall   {q.Right} right, {q.Wrong} wrong, {q.Missed} missed");
    }

    /// <summary>The folder of the solution, or the current one when Sira runs without its source.</summary>
    public static string ProjectFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Sira.slnx"))) return folder.FullName;
        }
        return Environment.CurrentDirectory;
    }
}
