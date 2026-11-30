using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Server.Hosting;

namespace ParentalControl.Server.Admin;

/// <summary>
/// The Setup Token (design D15): 160 random bits in Base32 (32 characters). The server keeps only its SHA-256. It is
/// valid one time and for <see cref="Lifetime"/>. The log shows it in 4 groups of 8 characters; the check ignores
/// spaces, hyphens and the letter case.
/// </summary>
public static class SetupToken
{
    public const int Bytes = 20;
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public static string Generate() => TotpSecret.Encode(RandomNumberGenerator.GetBytes(Bytes));

    /// <summary>The token as the log shows it, for example <c>ABCDEFGH IJKLMNOP QRSTUVWX YZ234567</c>.</summary>
    public static string Display(string token) => string.Join(' ', token.Chunk(8).Select(group => new string(group)));

    public static byte[] Hash(string? token) => SHA256.HashData(Encoding.ASCII.GetBytes(Normalize(token)));

    /// <summary>True if <paramref name="token"/> has the stored hash, was made less than 24 hours ago and is not used.</summary>
    public static bool Matches(string? token, byte[]? storedHash, DateTimeOffset? createdUtc, DateTimeOffset nowUtc)
    {
        if (storedHash is null || createdUtc is null || string.IsNullOrWhiteSpace(token))
            return false;
        if (nowUtc - createdUtc.Value >= Lifetime || nowUtc < createdUtc.Value - TimeSpan.FromMinutes(5))
            return false;
        return CryptographicOperations.FixedTimeEquals(Hash(token), storedHash);
    }

    private static string Normalize(string? token) =>
        TotpSecret.Normalize(token).Replace("-", "", StringComparison.Ordinal);
}

/// <summary>Where the server writes a new Setup Token. The server writes it to stdout, so <c>docker logs</c> shows it.</summary>
public interface ISetupTokenSink
{
    void Publish(string token, DateTimeOffset expiresUtc);
}

/// <summary>
/// Writes the Setup Token to stdout, outside the log levels, so it is always in the container log (or in the output of
/// <c>pcserver reset-admin</c>).
/// </summary>
public sealed class ConsoleSetupTokenSink(ServerOptions options) : ISetupTokenSink
{
    public void Publish(string token, DateTimeOffset expiresUtc)
    {
        Console.Out.Write(Text(token, expiresUtc, options.HttpsPort));
        Console.Out.Flush();
    }

    /// <summary>
    /// The block with the token. It names the address with the HTTPS port of the server and the address behind a TLS
    /// proxy, because the parent uses one of the two.
    /// </summary>
    public static string Text(string token, DateTimeOffset expiresUtc, int httpsPort) => new StringBuilder()
        .AppendLine()
        .AppendLine("==================== Parental Control Server: Setup Token ====================")
        .AppendLine(SetupToken.Display(token))
        .AppendLine(string.Create(CultureInfo.InvariantCulture, $"Open https://<server>:{httpsPort}/admin (or https://<proxy address>/admin behind a TLS proxy)"))
        .AppendLine("and enter this token to set up the sign-in.")
        .AppendLine(string.Create(CultureInfo.InvariantCulture, $"The token is valid one time, until {expiresUtc.UtcDateTime:yyyy-MM-dd HH:mm} UTC."))
        .AppendLine("A new token: restart the server, or run 'pcserver reset-admin' in the container.")
        .AppendLine("===============================================================================")
        .ToString();
}
