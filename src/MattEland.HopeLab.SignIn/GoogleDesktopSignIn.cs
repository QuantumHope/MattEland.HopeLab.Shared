using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;

namespace MattEland.HopeLab.SignIn;

/// <summary>
/// Google sign-in for an installed app: the system browser, a loopback redirect to 127.0.0.1 on a free port, and
/// PKCE, as Google documents for desktop apps (developers.google.com/identity/protocols/oauth2/native-app).
///
/// Google refuses OAuth inside an embedded web view, which is why the browser is the computer's own. The client is
/// a Google "Desktop app" client, which the app learns from its server; Google calls desktop apps public clients that
/// "cannot keep secrets confidential", so its secret, when there is one, is sent as Google asks and nothing depends on
/// it staying private. The result is an ID token for the server and a refresh token for the app's secret store.
/// <paramref name="appName"/> is what the browser tab and the messages call the app.
/// </summary>
public sealed class GoogleDesktopSignIn(HttpClient http, Func<Uri, Task> openBrowser, string appName)
{
    public static readonly Uri AuthorizeEndpoint = new("https://accounts.google.com/o/oauth2/v2/auth");
    public static readonly Uri TokenEndpoint = new("https://oauth2.googleapis.com/token");
    public static readonly Uri RevokeEndpoint = new("https://oauth2.googleapis.com/revoke");

    /// <summary>How long the browser has to come back before the sign-in is given up.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMinutes(5);

    /// <summary>What the browser tab shows once it has handed the code back.</summary>
    private string DonePage => Page("Signed in", $"You can close this tab and go back to {appName}.");

    private string StoppedPage => Page("Sign-in stopped", $"Go back to {appName} to try again.");

    private string Page(string heading, string line)
    {
        var name = WebUtility.HtmlEncode(appName);
        return $"<!doctype html><meta charset=utf-8><title>{name}</title><body style=\"font-family:sans-serif;padding:3em\">" +
               $"<h1>{WebUtility.HtmlEncode(heading)}</h1><p>{WebUtility.HtmlEncode(line)}</p></body>";
    }

    /// <summary>The consent address for one attempt. Public so its parameters are tested.</summary>
    public static Uri AuthorizeUri(string clientId, Uri redirect, Pkce pkce, string state) =>
        new(AuthorizeEndpoint + "?" + Query(
            ("client_id", clientId),
            ("redirect_uri", redirect.ToString()),
            ("response_type", "code"),
            ("scope", "openid email profile"),
            ("code_challenge", pkce.Challenge),
            ("code_challenge_method", Pkce.Method),
            ("state", state),
            // A refresh token comes back only for offline access, and only on consent the first
            // time; select_account lets the owner pick the right Google account each time.
            ("access_type", "offline"),
            ("prompt", "consent select_account")));

    /// <summary>Opens the browser, waits for Google's answer on the loopback port, and trades the code.</summary>
    public async Task<GoogleTokens> SignInAsync(string clientId, string? clientSecret, CancellationToken cancellationToken)
    {
        var pkce = Pkce.Create();
        var state = Pkce.Base64Url(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

        var (listener, redirect) = Listen(FreePort());
        using var stopListening = listener;

        try
        {
            await openBrowser(AuthorizeUri(clientId, redirect, pkce, state)).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // No browser registered, or the shell refused to start one (Win32Exception on Windows).
            throw new GoogleSignInException($"{appName} couldn't open your browser for Google's sign-in.", e);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Wait);
        var code = await ReceiveCodeAsync(listener, state, timeout.Token, cancellationToken).ConfigureAwait(false);

        return await ExchangeAsync(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["code"] = code,
            ["code_verifier"] = pkce.Verifier,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = redirect.ToString(),
        }, clientSecret, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A new ID token from a kept refresh token, without the browser.</summary>
    public Task<GoogleTokens> RefreshAsync(string clientId, string? clientSecret, string refreshToken, CancellationToken cancellationToken) =>
        ExchangeAsync(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        }, clientSecret, cancellationToken);

    /// <summary>
    /// Tells Google a kept refresh token is no longer wanted. Best effort: a token Google never hears about is still
    /// gone from this computer, so nothing but the caller's own cancellation comes out of here.
    /// </summary>
    public async Task RevokeAsync(string token, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.PostAsync(RevokeEndpoint,
                new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = token }), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task<GoogleTokens> ExchangeAsync(Dictionary<string, string> form, string? clientSecret, CancellationToken cancellationToken)
    {
        if (clientSecret is { Length: > 0 })
        {
            form["client_secret"] = clientSecret;
        }

        HttpResponseMessage response;
        try
        {
            response = await http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(form), cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new GoogleSignInException("Google couldn't be reached to finish signing in.", e);
        }
        catch (TaskCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient's own timeout, not the caller giving up.
            throw new GoogleSignInException("Google took too long to answer. Try again in a moment.", e);
        }

        using (response)
        {
            TokenResponse? body = null;
            try
            {
                body = await response.Content.ReadFromJsonAsync(SignInJson.Default.TokenResponse, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException)
            {
            }

            if (!response.IsSuccessStatusCode || body is null)
            {
                // invalid_grant on a refresh means the owner revoked access or the token aged out; invalid_client
                // and unauthorized_client mean the desktop client the token belongs to was replaced or deleted. In
                // every case a kept refresh token will never work again, the browser is the way back in, and the
                // caller knows to open it.
                var invalidGrant = body?.Error == "invalid_grant";
                var freshSignIn = invalidGrant || body?.Error is "invalid_client" or "unauthorized_client";
                throw new GoogleSignInException(
                    invalidGrant ? "Google asked for a fresh sign-in." : "Google didn't accept the sign-in.",
                    freshSignInNeeded: freshSignIn);
            }

            return new GoogleTokens(body.IdToken, body.RefreshToken);
        }
    }

    /// <param name="listener">The loopback listener Google sends the browser back to.</param>
    /// <param name="state">The value the answer must carry, so a stray request can't pass as Google's.</param>
    /// <param name="cancellationToken">The wait: the caller's token, with <see cref="Wait"/> on it.</param>
    /// <param name="callerToken">The caller's own token, so their cancel comes back as one rather than as a failure.</param>
    private async Task<string> ReceiveCodeAsync(HttpListener listener, string state, CancellationToken cancellationToken, CancellationToken callerToken)
    {
        await using var _ = cancellationToken.Register(listener.Stop);
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                callerToken.ThrowIfCancellationRequested();
                throw new GoogleSignInException(cancellationToken.IsCancellationRequested
                    ? "The sign-in wasn't finished in the browser."
                    : $"{appName} stopped listening for Google's answer.", e);
            }

            var query = context.Request.QueryString;
            // A favicon request or anything else that isn't Google's answer gets a 404 and the wait
            // goes on. An answer with the wrong state is not this attempt's, and is refused.
            if (query["state"] is not { } answeredState)
            {
                await Respond(context, HttpStatusCode.NotFound, StoppedPage).ConfigureAwait(false);
                continue;
            }

            if (!string.Equals(answeredState, state, StringComparison.Ordinal))
            {
                await Respond(context, HttpStatusCode.BadRequest, StoppedPage).ConfigureAwait(false);
                throw new GoogleSignInException("The browser's answer wasn't for this sign-in.");
            }

            if (query["error"] is { } error)
            {
                await Respond(context, HttpStatusCode.OK, StoppedPage).ConfigureAwait(false);
                throw new GoogleSignInException(error == "access_denied"
                    ? "The sign-in was cancelled in the browser."
                    : "Google stopped the sign-in.");
            }

            if (query["code"] is not { Length: > 0 } code)
            {
                await Respond(context, HttpStatusCode.BadRequest, StoppedPage).ConfigureAwait(false);
                throw new GoogleSignInException("Google's answer had no sign-in code.");
            }

            await Respond(context, HttpStatusCode.OK, DonePage).ConfigureAwait(false);
            return code;
        }
    }

    /// <summary>
    /// Writes the tab's page. A tab closed before the page arrives is not a failed sign-in: Google's answer is already
    /// in hand, so a write that fails is let go.
    /// </summary>
    private static async Task Respond(HttpListenerContext context, HttpStatusCode status, string page)
    {
        var bytes = Encoding.UTF8.GetBytes(page);
        try
        {
            context.Response.StatusCode = (int)status;
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            context.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            context.Response.Abort();
        }
    }

    /// <summary>
    /// Starts listening for Google's answer on <paramref name="port"/>. 127.0.0.1 first, as Google
    /// recommends; on Windows, http.sys lets a non-elevated process register an IP-literal prefix only
    /// with a URL reservation, so <c>localhost</c> is tried next. Google accepts either loopback form
    /// for a desktop client, and the same address goes in the authorize request and the code exchange.
    /// </summary>
    internal (HttpListener Listener, Uri Redirect) Listen(int port, params string[] hosts)
    {
        HttpListenerException? last = null;
        foreach (var host in hosts.Length > 0 ? hosts : ["127.0.0.1", "localhost"])
        {
            var redirect = new Uri($"http://{host}:{port}/");
            var listener = new HttpListener();
            listener.Prefixes.Add(redirect.ToString());
            try
            {
                listener.Start();
                return (listener, redirect);
            }
            catch (HttpListenerException e)
            {
                last = e;
                listener.Close();
            }
        }

        throw new GoogleSignInException($"{appName} couldn't listen for Google's answer on this computer.", last);
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static string Query(params (string Key, string Value)[] pairs) =>
        string.Join('&', pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
}
