using System.ComponentModel.DataAnnotations;

namespace Sira.Api.Web;

/// <summary>PostgreSQL cannot store the character zero. Who sends it gets a 400 and no crash.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class PlainTextAttribute : ValidationAttribute
{
    public PlainTextAttribute() : base("text.characters") { }

    public override bool IsValid(object? value) => value is null || value is string s && Allows(s);

    public static bool Allows(string text) => !text.Contains('\0');
}
