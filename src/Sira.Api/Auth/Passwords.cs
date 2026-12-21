using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace Sira.Api.Auth;

/// <summary>Argon2id with 19 MiB, two passes and one lane (OWASP), stored as "$argon2id$v=19$m=...,t=...,p=...$salt$hash".</summary>
public static class Passwords
{
    /// <summary>In characters as people count them, the same for signing up and signing in.</summary>
    public const int MinLength = 8, MaxLength = 128;

    private const int MemoryKib = 19 * 1024, Passes = 2, Lanes = 1, HashBytes = 32;

    // Each hash holds 19 MiB. Four at once are enough for a small server, the rest waits.
    private static readonly SemaphoreSlim Room = new(4);

    private static readonly Lazy<Task<string>> Nobody = new(() => HashAsync("nobody has this password"));

    /// <summary>é can be one code point or two. Both are the same password.</summary>
    private static byte[] Bytes(string password) => Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));

    public static int Length(string password) => password.Normalize(NormalizationForm.FormC).EnumerateRunes().Count();

    public static async Task<string> HashAsync(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = await ComputeAsync(password, salt, MemoryKib, Passes, Lanes);
        return $"$argon2id$v=19$m={MemoryKib},t={Passes},p={Lanes}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>An unknown address takes as long as a wrong password, so the time does not tell who has an account.</summary>
    public static async Task<bool> VerifyAsync(string password, string? stored)
    {
        var parts = (stored ?? await Nobody.Value).Split('$');
        var numbers = parts[3].Split(',').Select(p => int.Parse(p[2..])).ToArray();
        var expected = Convert.FromBase64String(parts[5]);
        var actual = await ComputeAsync(password, Convert.FromBase64String(parts[4]), numbers[0], numbers[1], numbers[2]);
        return CryptographicOperations.FixedTimeEquals(actual, expected) && stored is not null;
    }

    private static async Task<byte[]> ComputeAsync(string password, byte[] salt, int memory, int passes, int lanes)
    {
        await Room.WaitAsync();
        try
        {
            using var argon = new Argon2id(Bytes(password)) { Salt = salt, MemorySize = memory, Iterations = passes, DegreeOfParallelism = lanes };
            return await argon.GetBytesAsync(HashBytes);
        }
        finally
        {
            Room.Release();
        }
    }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class PasswordLengthAttribute : ValidationAttribute
{
    public PasswordLengthAttribute() : base("password.length") { }

    public override bool IsValid(object? value) =>
        value is string s && s.Length <= 4 * Passwords.MaxLength && Passwords.Length(s) is >= Passwords.MinLength and <= Passwords.MaxLength;
}
