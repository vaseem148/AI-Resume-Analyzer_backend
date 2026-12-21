using Microsoft.AspNetCore.Http.HttpResults;

namespace Sira.Api.Web;

/// <summary>Errors as RFC 9457 problem details. The code is what the web app translates; the title is for people who read logs.</summary>
public static class Problems
{
    private static readonly Dictionary<string, string> Titles = new()
    {
        ["auth.wrong"] = "This address and password do not belong together.",
        ["auth.ended"] = "Please sign in again.",
        ["auth.disabled"] = "This account is switched off.",
        ["auth.role"] = "This part is for recruiters.",
        ["auth.tooMany"] = "Too many attempts. Please wait.",
        ["request.tooMany"] = "Too many requests. Please wait.",
        ["request.invalid"] = "The request cannot be read.",
        ["request.tooLarge"] = "The request is too large.",
        ["notFound"] = "There is nothing here.",
        ["guest.upload"] = "Own files need an account.",
        ["shared.readOnly"] = "The example cannot be changed.",
        ["quota.cvs"] = "There is no room for more CVs.",
        ["quota.ads"] = "There is no room for more jobs.",
        ["cv.notReady"] = "The CV has not been read yet.",
        ["edit.newFacts"] = "The new wording says something that is not in the CV.",
        ["edits.full"] = "There is no room for more changes.",
        ["ad.nothing"] = "No requirements were found in this text.",
        ["server.error"] = "Something went wrong here.",
    };

    public static ProblemHttpResult Of(int status, string code, IDictionary<string, object?>? more = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        foreach (var (key, value) in more ?? new Dictionary<string, object?>()) extensions[key] = value;
        return TypedResults.Problem(statusCode: status, title: Titles.GetValueOrDefault(code, code), extensions: extensions);
    }

    public static ValidationProblem Field(string field, string code) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [code] }, extensions: new Dictionary<string, object?> { ["code"] = "request.invalid" });

    /// <summary>What does not exist and what belongs to somebody else look the same.</summary>
    public static ProblemHttpResult NotFound() => Of(StatusCodes.Status404NotFound, "notFound");

    public static void Fill(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        if (!problem.Extensions.ContainsKey("code"))
        {
            problem.Extensions["code"] = problem.Status switch
            {
                400 or 422 or 415 => "request.invalid",
                401 => "auth.ended",
                403 => "auth.role",
                404 or 405 => "notFound",
                413 => "request.tooLarge",
                429 => "request.tooMany",
                _ => "server.error",
            };
        }
        problem.Detail = null;
    }
}
