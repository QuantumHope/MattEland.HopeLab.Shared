namespace MattEland.HopeLab.SignIn;

/// <summary>
/// What Google's token endpoint answered. <see cref="IdToken"/> is what the server trades for its cookie;
/// <see cref="RefreshToken"/> lets the app get a fresh one later without opening the browser. A refresh may answer
/// without an ID token (Google documents the ID token only for the code exchange), and the app then signs in through
/// the browser again.
/// </summary>
public sealed record GoogleTokens(string? IdToken, string? RefreshToken);

/// <summary>
/// Why a desktop sign-in stopped, in words for the person. <see cref="FreshSignInNeeded"/> is true only when Google
/// said the grant itself is no good (<c>invalid_grant</c>), so a kept refresh token is dropped then and not when Google
/// was merely slow or out of reach.
/// </summary>
public sealed class GoogleSignInException(string message, Exception? inner = null, bool freshSignInNeeded = false)
    : Exception(message, inner)
{
    public bool FreshSignInNeeded { get; } = freshSignInNeeded;
}
