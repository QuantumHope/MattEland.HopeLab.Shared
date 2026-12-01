using System.Net;
using System.Text.Json;

namespace MattEland.HopeLab.SignIn;

/// <summary>
/// One signed-in connection to one server whose session is a cookie: the cookie jar every call shares, and an
/// <see cref="HttpClient"/> that sends what such a server asks of a client (<see cref="CookieSessionHandler"/>).
///
/// The cookie is the session: the server sets it from a Google ID token, and from then on the app is
/// indistinguishable from a browser to every policy on the server. It is kept in the app's <see cref="ISecretStore"/>
/// between runs, keyed by origin, and can be copied into a web view (<see cref="SessionCookies"/>).
/// </summary>
public sealed class CookieConnection : IDisposable, ISessionKeeper
{
    /// <summary>The name ASP.NET Core's cookie scheme writes by default (chunked cookies add a suffix).</summary>
    public const string AspNetCoreSessionCookie = ".AspNetCore.Cookies";

    private readonly ISecretStore _secrets;
    private readonly CookieSessionHandler _handler;

    // Saves, sign-outs and session cookies arriving on responses take turns: parallel renewals would otherwise write
    // the kept copy at once, and a response that lands after sign-out would put the session back.
    private readonly Lock _gate = new();
    private long _generation;

    /// <param name="origin">The server, scheme and authority; <see cref="Http"/> is based here.</param>
    /// <param name="secrets">Where the cookies are kept between runs.</param>
    /// <param name="transport">The handler underneath, for tests; a pooled socket handler by default.</param>
    /// <param name="sessionCookiePrefix">The name the session cookie starts with.</param>
    public CookieConnection(Uri origin, ISecretStore secrets, HttpMessageHandler? transport = null,
        string sessionCookiePrefix = AspNetCoreSessionCookie)
    {
        Origin = origin;
        SessionCookiePrefix = sessionCookiePrefix;
        _secrets = secrets;
        Cookies = new CookieContainer();
        Restore();

        var inner = transport ?? new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            UseCookies = false,
            AllowAutoRedirect = false,
        };
        _handler = new CookieSessionHandler(Cookies, sessionCookiePrefix, inner, () => _ = Save(), this);
        Http = CreateClient(origin);
    }

    public Uri Origin { get; }

    public string SessionCookiePrefix { get; }

    public CookieContainer Cookies { get; }

    /// <summary>The client at the server's origin.</summary>
    public HttpClient Http { get; }

    /// <summary>
    /// Another client on the same session, based at <paramref name="baseAddress"/>: a module's routes under the
    /// server's own origin, say. It shares the cookie jar; disposing it leaves the connection open.
    /// </summary>
    public HttpClient CreateClient(Uri baseAddress) => new(_handler, disposeHandler: false)
    {
        BaseAddress = baseAddress,
        Timeout = TimeSpan.FromSeconds(30),
    };

    /// <summary>The cookies a web view needs to be this session.</summary>
    public IReadOnlyList<Cookie> SessionCookies() => Cookies.GetCookies(Origin).Cast<Cookie>().ToList();

    /// <summary>Whether a session cookie is held; says nothing about whether the server still honours it.</summary>
    public bool HasSession => SessionCookies().Any(c => c.Name.StartsWith(SessionCookiePrefix, StringComparison.Ordinal));

    /// <summary>Keeps the cookies for next time. Returns why it couldn't, or null.</summary>
    public string? Save()
    {
        lock (_gate)
        {
            return SaveLocked();
        }
    }

    private string? SaveLocked()
    {
        try
        {
            var stored = SessionCookies()
                .Where(c => !c.Expired)
                .Select(c => new StoredCookie(c.Name, c.Value, c.Path, c.Domain, c.Secure, c.HttpOnly,
                    c.Expires == DateTime.MinValue ? null : c.Expires.ToUniversalTime()))
                .ToList();
            _secrets.Write(SecretName, JsonSerializer.Serialize(stored, SignInJson.Default.ListStoredCookie));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            return $"Signed in for now, but the sign-in couldn't be kept for next time: {e.Message}";
        }
    }

    /// <summary>Drops the session here: the cookies in memory and the kept copy.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _generation++;
            foreach (var cookie in SessionCookies())
            {
                cookie.Expired = true;
            }

            _secrets.Delete(SecretName);
        }
    }

    long ISessionKeeper.Generation
    {
        get
        {
            lock (_gate)
            {
                return _generation;
            }
        }
    }

    bool ISessionKeeper.TakeSessionCookie(long generation, Action take)
    {
        lock (_gate)
        {
            if (generation != _generation)
            {
                return false;
            }

            take();
            return true;
        }
    }

    public void Dispose()
    {
        Http.Dispose();
        _handler.Dispose();
    }

    /// <summary>The key a value for this server is kept under: <paramref name="kind"/>, a colon, and the origin.</summary>
    public string KeyFor(string kind) => kind + ":" + Origin.GetLeftPart(UriPartial.Authority).ToLowerInvariant();

    private string SecretName => KeyFor("cookies");

    private void Restore()
    {
        if (_secrets.Read(SecretName) is not { Length: > 0 } text)
        {
            return;
        }

        try
        {
            foreach (var c in JsonSerializer.Deserialize(text, SignInJson.Default.ListStoredCookie) ?? [])
            {
                if (c.ExpiresUtc is { } expires && expires <= DateTime.UtcNow)
                {
                    continue;
                }

                Cookies.Add(Origin, new Cookie(c.Name, c.Value, c.Path, c.Domain)
                {
                    Secure = c.Secure,
                    HttpOnly = c.HttpOnly,
                    Expires = c.ExpiresUtc ?? DateTime.MinValue,
                });
            }
        }
        catch (Exception e) when (e is JsonException or CookieException)
        {
            // A kept copy from an older build, or a damaged one: sign in again rather than fail.
            _secrets.Delete(SecretName);
        }
    }
}
