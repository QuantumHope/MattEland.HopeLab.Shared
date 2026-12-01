using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MattEland.HopeLab.SignIn;

/// <summary>Where a check of the server and the session left things.</summary>
public enum SessionState
{
    /// <summary>Signed in and approved; the screens can open.</summary>
    SignedIn,

    /// <summary>The server answered, and there is no session it honours.</summary>
    SignInNeeded,

    /// <summary>Signed in as someone this server has not approved.</summary>
    NotApproved,

    /// <summary>This server has no Google desktop client set (its desktop-client route answers 404).</summary>
    DesktopSignInNotSetUp,

    /// <summary>Nothing answered, or only a proxy in front of the server did.</summary>
    Unreachable,
}

/// <summary>
/// What a check found, with the sentence to show when it isn't <see cref="SessionState.SignedIn"/>.
/// <see cref="Notice"/> is something to tell the person while signed in, such as a session that couldn't be kept for
/// next time.
/// </summary>
public sealed record SessionCheck(SessionState State, string? Problem = null, string? Notice = null);

/// <summary>
/// The server a <see cref="DesktopSession"/> signs in to: what to call it in a sentence, and its identity routes
/// (relative to its origin). The defaults are the routes the HopeLab servers share.
/// </summary>
public sealed record DesktopSessionOptions(string ServerName)
{
    /// <summary>GET: who is signed in. 200 with a JSON body, 401 for nobody, 403 for someone not approved.</summary>
    public string IdentityPath { get; init; } = "identity/me";

    /// <summary>GET, anonymous: the Google "Desktop app" client, <c>{ clientId, clientSecret }</c>; 404 when unset.</summary>
    public string DesktopClientPath { get; init; } = "identity/desktop-sign-in";

    /// <summary>POST <c>{ idToken }</c>: trades a Google ID token for the session cookie.</summary>
    public string SessionPath { get; init; } = "identity/session";

    /// <summary>POST: ends the session on the server.</summary>
    public string SignOutPath { get; init; } = "identity/logout";

    /// <summary>Follows "This server isn't set up for desktop sign-in yet.": how its owner sets it up.</summary>
    public string? NotSetUpHint { get; init; }

    /// <summary>Follows "You're signed in, but this … hasn't approved your Google account.": who approves it.</summary>
    public string? NotApprovedHint { get; init; }

    /// <summary>Follows "… didn't answer at host.": what to check.</summary>
    public string? UnreachableHint { get; init; }

    /// <summary>A server that signs a request in by itself (a development server), where no renewal is tried.</summary>
    public Func<Uri, bool>? SignsInByItself { get; init; }
}

/// <summary>Who the identity route says is signed in, as far as every HopeLab server agrees on it.</summary>
public sealed record SessionPerson(string? Subject, string? Email, string? Name);

/// <summary>
/// The signed-in person on one server, and the steps that get from "no session" to "signed in".
///
/// The app holds the same cookie a browser holds, and nothing on the server knows a desktop exists. When the cookie
/// lapses, a kept Google refresh token is tried first, so a normal morning needs no browser; when that fails, the person
/// signs in again through <see cref="SignInAsync"/>. Every failure ends on a <see cref="SessionCheck"/> with a sentence,
/// never an exception, except the caller's own cancellation.
/// </summary>
public sealed class DesktopSession(
    CookieConnection connection, ISecretStore secrets, GoogleDesktopSignIn google, DesktopSessionOptions options)
{
    public CookieConnection Connection => connection;

    public DesktopSessionOptions Options => options;

    /// <summary>The identity route's answer, as the server sent it, while signed in.</summary>
    public JsonElement? Identity { get; private set; }

    /// <summary>The parts of <see cref="Identity"/> every server shares, while signed in.</summary>
    public SessionPerson? Person { get; private set; }

    /// <summary>What the last check or sign-in found, or null before the first.</summary>
    public SessionState? LastState { get; private set; }

    /// <summary>Who the identity route says is signed in, trying a kept refresh token once when it says nobody.</summary>
    public async Task<SessionCheck> CheckAsync(CancellationToken cancellationToken = default) =>
        Remember(await CheckCoreAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>Signs in through the system browser and trades Google's ID token for the server's cookie.</summary>
    public async Task<SessionCheck> SignInAsync(CancellationToken cancellationToken = default) =>
        Remember(await SignInCoreAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Signs out on the server, and forgets the cookie and the refresh token here. Returns null when both are gone
    /// from this computer, or a sentence saying what couldn't be removed: the session is signed out either way, but
    /// a kept copy left behind is still on disk.
    /// </summary>
    public async Task<string?> SignOutAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var _ = await SendAsync(HttpMethod.Post, options.SignOutPath, null, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (IsUnreachable(e, cancellationToken))
        {
            // Signed out here regardless; a server that missed it holds a cookie nobody has.
        }

        string? leftBehind = null;
        var revokeCancelled = false;
        try
        {
            try
            {
                connection.Forget();
            }
            catch (Exception e) when (IsStoreFailure(e))
            {
                leftBehind = e.Message;
            }

            if (ReadRefreshToken() is { } refresh)
            {
                // Signed out here means signed out at Google too, so a copied secrets file can't sign back in.
                try
                {
                    await google.RevokeAsync(refresh, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    revokeCancelled = true;
                    throw;
                }
            }
        }
        finally
        {
            // Whatever failed above, who is signed in is still dropped, and so is the refresh token, unless the
            // revoke was cancelled before Google had it: kept, a later sign-out can still revoke it.
            if (!revokeCancelled)
            {
                try
                {
                    secrets.Delete(RefreshSecret);
                }
                catch (Exception e) when (IsStoreFailure(e))
                {
                    leftBehind ??= e.Message;
                }
            }

            Identity = null;
            Person = null;
            LastState = SessionState.SignInNeeded;
        }

        return leftBehind is null
            ? null
            : $"Signed out, but the sign-in couldn't be removed from this computer: {leftBehind}";
    }

    private SessionCheck Remember(SessionCheck check)
    {
        LastState = check.State;
        return check;
    }

    private string RefreshSecret => connection.KeyFor("google-refresh");

    private async Task<SessionCheck> CheckCoreAsync(CancellationToken cancellationToken)
    {
        var check = await ReadIdentityAsync(cancellationToken).ConfigureAwait(false);
        if (check.State != SessionState.SignInNeeded || options.SignsInByItself?.Invoke(connection.Origin) == true)
        {
            return check;
        }

        if (secrets.Read(RefreshSecret) is not { Length: > 0 } refresh)
        {
            return check;
        }

        // Anything that goes wrong from here leaves the person where they were: on the sign-in screen, with the
        // browser as the way in. Nothing in a renewal is worth a stuck start-up.
        string? notice;
        try
        {
            if (await DesktopClientAsync(cancellationToken).ConfigureAwait(false) is not { } client)
            {
                return check;
            }

            var tokens = await google.RefreshAsync(client.ClientId, client.ClientSecret, refresh, cancellationToken).ConfigureAwait(false);
            if (tokens.IdToken is not { Length: > 0 } idToken)
            {
                return check;
            }

            notice = await ExchangeAsync(idToken, tokens.RefreshToken, cancellationToken).ConfigureAwait(false);
        }
        catch (GoogleSignInException e)
        {
            // Revoked or aged out: drop the token. Slow or unreachable: keep it for next time.
            if (e.FreshSignInNeeded)
            {
                ForgetRefreshToken();
            }

            return check;
        }
        catch (ServerAnswerException e)
        {
            // 401: the server no longer takes tokens from this desktop client, so this refresh token will never sign
            // in here again. Anything else is the server's, and passes.
            if (e.Status == 401)
            {
                ForgetRefreshToken();
            }

            return check;
        }
        catch (Exception e) when (IsUnreachable(e, cancellationToken))
        {
            return check;
        }

        var after = await ReadIdentityAsync(cancellationToken).ConfigureAwait(false);
        return notice is null ? after : after with { Notice = notice };
    }

    private async Task<SessionCheck> SignInCoreAsync(CancellationToken cancellationToken)
    {
        DesktopClient? client;
        try
        {
            client = await DesktopClientAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ServerAnswerException e)
        {
            return OddAnswer(e.Status);
        }
        catch (Exception e) when (IsUnreachable(e, cancellationToken))
        {
            return Unreachable();
        }

        if (client is null)
        {
            return new SessionCheck(SessionState.DesktopSignInNotSetUp,
                Sentence("This server isn't set up for desktop sign-in yet.", options.NotSetUpHint));
        }

        GoogleTokens tokens;
        try
        {
            tokens = await google.SignInAsync(client.ClientId, client.ClientSecret, cancellationToken).ConfigureAwait(false);
        }
        catch (GoogleSignInException e)
        {
            return new SessionCheck(SessionState.SignInNeeded, e.Message);
        }
        catch (Exception e) when (IsUnreachable(e, cancellationToken))
        {
            return new SessionCheck(SessionState.SignInNeeded, "Google couldn't be reached to finish signing in.");
        }

        if (tokens.IdToken is not { Length: > 0 } idToken)
        {
            return new SessionCheck(SessionState.SignInNeeded, "Google didn't say who signed in.");
        }

        string? notice;
        try
        {
            notice = await ExchangeAsync(idToken, tokens.RefreshToken, cancellationToken).ConfigureAwait(false);
        }
        catch (ServerAnswerException e) when (e.Status == 401)
        {
            return new SessionCheck(SessionState.SignInNeeded,
                $"{options.ServerName} didn't accept that sign-in. The server's desktop client may not match the one Google signed in with.");
        }
        catch (ServerAnswerException e)
        {
            return new SessionCheck(SessionState.SignInNeeded,
                $"{options.ServerName} couldn't finish the sign-in ({e.Status}). Try again in a moment.");
        }
        catch (Exception e) when (IsUnreachable(e, cancellationToken))
        {
            return Unreachable();
        }

        var after = await ReadIdentityAsync(cancellationToken).ConfigureAwait(false);
        if (after.State == SessionState.SignInNeeded)
        {
            // The server took the token but its cookie didn't come back: say so rather than return to a silent
            // sign-in screen.
            after = after with { Problem = $"{options.ServerName} accepted the sign-in but didn't keep the session. Try again, and if it happens again, check the server's cookie settings." };
        }

        return notice is null ? after : after with { Notice = notice };
    }

    private async Task<DesktopClient?> DesktopClientAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, options.DesktopClientPath, null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        Ensure(response);
        return await response.Content.ReadFromJsonAsync(SignInJson.Default.DesktopClient, cancellationToken).ConfigureAwait(false) is { ClientId.Length: > 0 } client
            ? client
            : throw new JsonException("The desktop client had no client id.");
    }

    /// <summary>Trades the ID token for the cookie and keeps both. Returns why something couldn't be kept, or null.</summary>
    private async Task<string?> ExchangeAsync(string idToken, string? refreshToken, CancellationToken cancellationToken)
    {
        using (var response = await SendAsync(HttpMethod.Post, options.SessionPath,
                   JsonContent.Create(new IdTokenBody(idToken), SignInJson.Default.IdTokenBody), cancellationToken).ConfigureAwait(false))
        {
            Ensure(response);
        }

        var problem = connection.Save();
        if (refreshToken is { Length: > 0 })
        {
            try
            {
                secrets.Write(RefreshSecret, refreshToken);
            }
            catch (Exception e) when (IsStoreFailure(e))
            {
                problem ??= $"Signed in for now, but the sign-in couldn't be kept for next time: {e.Message}";
            }
        }

        return problem;
    }

    private string? ReadRefreshToken()
    {
        try
        {
            return secrets.Read(RefreshSecret) is { Length: > 0 } token ? token : null;
        }
        catch (Exception e) when (IsStoreFailure(e))
        {
            return null;
        }
    }

    private void ForgetRefreshToken()
    {
        try
        {
            secrets.Delete(RefreshSecret);
        }
        catch (Exception e) when (IsStoreFailure(e))
        {
            // Left behind, it is tried once more next time and dropped then.
        }
    }

    private async Task<SessionCheck> ReadIdentityAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Get, options.IdentityPath, null, cancellationToken).ConfigureAwait(false);
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized:
                    Forget();
                    return new SessionCheck(SessionState.SignInNeeded);
                case HttpStatusCode.Forbidden:
                    Forget();
                    return new SessionCheck(SessionState.NotApproved, Sentence(
                        $"You're signed in, but this {options.ServerName} hasn't approved your Google account.", options.NotApprovedHint));
                case HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout:
                    return Unreachable();
                case var status when !response.IsSuccessStatusCode:
                    return OddAnswer((int)status);
            }

            var identity = await response.Content.ReadFromJsonAsync(SignInJson.Default.JsonElement, cancellationToken).ConfigureAwait(false);
            if (identity.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("The identity wasn't an object.");
            }

            Identity = identity;
            Person = new SessionPerson(Text(identity, "subject"), Text(identity, "email"), Text(identity, "name"));
            return new SessionCheck(SessionState.SignedIn);
        }
        catch (Exception e) when (IsUnreachable(e, cancellationToken))
        {
            return Unreachable();
        }
    }

    private void Forget()
    {
        Identity = null;
        Person = null;
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken) =>
        connection.Http.SendAsync(new HttpRequestMessage(method, path) { Content = content }, cancellationToken);

    private static void Ensure(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new ServerAnswerException((int)response.StatusCode);
        }
    }

    private static string? Text(JsonElement identity, string name) =>
        identity.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Sentence(string first, string? hint) => hint is { Length: > 0 } ? first + " " + hint : first;

    private SessionCheck Unreachable() => new(SessionState.Unreachable,
        Sentence($"{options.ServerName} didn't answer at {connection.Origin.Authority}.", options.UnreachableHint));

    private SessionCheck OddAnswer(int status) => new(SessionState.Unreachable,
        $"Something answered at {connection.Origin.Authority}, but not as {options.ServerName} does ({status}).");

    private static bool IsStoreFailure(Exception e) =>
        e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException;

    private static bool IsUnreachable(Exception e, CancellationToken cancellationToken) =>
        e is HttpRequestException or JsonException or NotSupportedException
        || (e is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    /// <summary>The server answered a step with a status that isn't success.</summary>
    private sealed class ServerAnswerException(int status) : Exception($"The server answered {status}.")
    {
        public int Status { get; } = status;
    }
}
