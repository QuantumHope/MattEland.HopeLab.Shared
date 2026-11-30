using System.Security.Cryptography;
using System.Text;

namespace MattEland.HopeLab.SignIn;

/// <summary>
/// Proof Key for Code Exchange (RFC 7636), S256. Google: "Always use PKCE (Proof Key for Code Exchange) when
/// requesting authorization codes", with S256 the recommended method
/// (developers.google.com/identity/protocols/oauth2/native-app).
/// </summary>
public sealed record Pkce(string Verifier, string Challenge)
{
    public const string Method = "S256";

    public static Pkce Create()
    {
        // 32 random bytes give a 43-character verifier, the shortest RFC 7636 allows.
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        return new Pkce(verifier, ChallengeFor(verifier));
    }

    public static string ChallengeFor(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public static string Base64Url(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
