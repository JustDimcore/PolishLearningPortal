using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace PolishApp.Api.Features.Account;

/// <summary>A new account with a login and a password.</summary>
/// <param name="Login">3–32 Latin letters, digits, dots, hyphens or underscores; case does not matter.</param>
/// <param name="Password">8–128 characters, not the login itself.</param>
/// <param name="Name">The display name, up to 50 characters; the login when empty.</param>
public sealed record RegisterRequest(string Login, string Password, string? Name);

/// <summary>Sign-in with a login and a password.</summary>
public sealed record PasswordSignInRequest(string Login, string Password);

/// <summary>A new password instead of a forgotten one.</summary>
/// <param name="Code">The recovery code; case, spaces and hyphens do not matter.</param>
public sealed record RecoverRequest(string Login, string Code, string NewPassword);

/// <summary>A new password for the signed-in user.</summary>
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>A new recovery code for the signed-in user instead of the previous one.</summary>
public sealed record NewRecoveryCodeRequest(string Password);

/// <summary>The recovery code, shown this once: only its hash is stored.</summary>
public sealed record RecoveryCodeResponse(string RecoveryCode);

/// <summary>What a login, a password and a display name may look like.</summary>
internal static partial class Credentials
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;
    public const int MaxNameLength = 50;

    /// <summary>ASCII only, so that two logins cannot look the same; "@" is out, so an email cannot end up in the database.</summary>
    [GeneratedRegex(@"\A[A-Za-z0-9._-]{3,32}\z")]
    private static partial Regex LoginPattern();

    public static bool IsLogin(string? login) => login is not null && LoginPattern().IsMatch(login);

    /// <summary>The form a login is stored and compared in.</summary>
    public static string Normalize(string login) => login.ToLowerInvariant();

    /// <summary>What is wrong with a new password, or null.</summary>
    public static string? PasswordProblem(string? login, string? password) =>
        password is not { Length: >= MinPasswordLength and <= MaxPasswordLength }
            ? $"Use {MinPasswordLength}–{MaxPasswordLength} characters."
            : string.Equals(password, login, StringComparison.OrdinalIgnoreCase)
                ? "The password must differ from the login."
                : null;

    /// <summary>The problems of a registration by field; empty when it is acceptable.</summary>
    public static Dictionary<string, string[]> Validate(RegisterRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (!IsLogin(request.Login))
        {
            errors["login"] = ["Use 3–32 Latin letters, digits, dots, hyphens or underscores."];
        }

        if (PasswordProblem(request.Login, request.Password) is { } problem)
        {
            errors["password"] = [problem];
        }

        if (request.Name is { } name && (name.Trim().Length > MaxNameLength || name.Any(char.IsControl)))
        {
            errors["name"] = [$"Use up to {MaxNameLength} characters without control characters."];
        }

        return errors;
    }
}

/// <summary>Hashes passwords: PBKDF2 with HMAC-SHA512 and a random salt per password.</summary>
internal sealed class PasswordHashing
{
    /// <summary>The OWASP recommendation for PBKDF2-HMAC-SHA512.</summary>
    private const int Iterations = 210_000;

    private readonly PasswordHasher<UserAccount> _hasher = new(Options.Create(new PasswordHasherOptions { IterationCount = Iterations }));
    private readonly Lazy<string> _unknownLoginHash;

    public PasswordHashing() => _unknownLoginHash = new Lazy<string>(() => Hash(Guid.NewGuid().ToString()));

    // The hasher never looks at the user.
    public string Hash(string password) => _hasher.HashPassword(null!, password);

    /// <summary>
    /// Whether the password fits the account. An unknown account costs as much time as a known one,
    /// so the response time does not tell which logins exist.
    /// </summary>
    public bool Verify(UserAccount? user, string password) =>
        _hasher.VerifyHashedPassword(null!, user?.PasswordHash ?? _unknownLoginHash.Value, password) != PasswordVerificationResult.Failed
        && user?.PasswordHash is not null;
}

/// <summary>
/// One-time recovery codes like <c>7K2M-9QXD-…</c>: 20 characters of Crockford's Base32, 100 random bits. They cannot be
/// guessed, so a fast hash is enough and attempts are limited per IP only.
/// </summary>
internal static class RecoveryCode
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 20;
    private const int Group = 4;

    public static string Create() =>
        string.Join('-', RandomNumberGenerator.GetString(Alphabet, Length).Chunk(Group).Select(group => new string(group)));

    public static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(code))));

    public static bool Verify(string? hash, string? code) =>
        hash is not null
        && code is { Length: <= 100 }
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(Hash(code)));

    /// <summary>Typed from paper: separators and case do not matter, look-alike letters are read as their digits.</summary>
    private static string Normalize(string code) => new([.. code.ToUpperInvariant()
        .Where(c => c is not ('-' or ' '))
        .Select(c => c switch { 'O' => '0', 'I' or 'L' => '1', _ => c })]);
}

/// <summary>
/// Limits password attempts per login, whatever addresses they come from. In memory: the site runs as one replica,
/// and the per-IP limit stays in force after a restart.
/// </summary>
internal sealed class PasswordAttempts : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public PasswordAttempts(IConfiguration configuration)
    {
        var limit = configuration.GetValue("RateLimits:PasswordAttemptsPer15Minutes", 10);
        _limiter = PartitionedRateLimiter.Create<string, string>(login => RateLimitPartition.GetFixedWindowLimiter(
            login,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(15), QueueLimit = 0 }));
    }

    /// <summary>Counts an attempt; false when the login has none left for now.</summary>
    public bool TryUse(string normalizedLogin)
    {
        using var lease = _limiter.AttemptAcquire(normalizedLogin);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
