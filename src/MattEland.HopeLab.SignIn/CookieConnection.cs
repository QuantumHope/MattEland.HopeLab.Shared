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

    /// <summary>
    /// The cookies a web view needs to be this session: every cookie this server's host is sent, whatever its path,
    /// not only those for the root.
    /// </summary>
    /// <remarks>
    /// <see cref="CookieContainer.GetAllCookies"/> keeps expired and forgotten cookies until a request prunes them,
    /// so they are left out here.
    /// </remarks>
    public IReadOnlyList<Cookie> SessionCookies() =>
        Cookies.GetAllCookies().Where(c => !c.Expired && AppliesToOrigin(c)).ToList();

    /// <summary>Whether a session cookie is held; says nothing about whether the server still honours it.</summary>
    public bool HasSession => SessionCookies().Any(c => c.Name.StartsWith(SessionCookiePrefix, StringComparison.Ordinal));

    // Whether the container would send this cookie to this server at the cookie's own path. Asking the container,
    // rather than comparing domains, leaves out a host-only cookie for a parent domain that shares the jar.
    private bool AppliesToOrigin(Cookie cookie)
    {
        try
        {
            return Cookies.GetCookies(AtPath(cookie.Path)).Cast<Cookie>()
                .Any(c => c.Name == cookie.Name && c.Path == cookie.Path && c.Domain == cookie.Domain);
        }
        catch (UriFormatException)
        {
            return false;
        }
    }

    // This server with only its path changed: a cookie path such as "//api" read as a relative URI would change the host.
    private Uri AtPath(string path) => new UriBuilder(Origin) { Path = path, Query = "", Fragment = "" }.Uri;

    // CookieContainer doesn't say whether a cookie was set without a Domain attribute, so ask it whether a
    // subdomain of this host would be sent the cookie: only one with a Domain attribute is.
    private bool IsHostOnly(Cookie cookie)
    {
        try
        {
            var probe = new UriBuilder(Origin) { Host = "host-only-probe." + Origin.Host, Path = cookie.Path }.Uri;
            return !Cookies.GetCookies(probe).Cast<Cookie>()
                .Any(c => c.Name == cookie.Name && c.Path == cookie.Path && c.Domain == cookie.Domain);
        }
        catch (UriFormatException)
        {
            return true;
        }
    }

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
                    c.Expires == DateTime.MinValue ? null : c.Expires.ToUniversalTime(), IsHostOnly(c)))
                .ToList();
            _secrets.Write(SecretName, JsonSerializer.Serialize(stored, SignInJson.Default.ListStoredCookie));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            return $"Signed in for now, but the sign-in couldn't be kept for next time: {e.Message}";
        }
    }

    /// <summary>
    /// Drops the session here: the cookies in memory and the kept copy. The cookies in memory are always dropped.
    /// A kept copy that can't be removed is emptied instead, so the next start doesn't sign back in; if it can't be
    /// emptied either, the store's exception is thrown.
    /// </summary>
    public void Forget()
    {
        lock (_gate)
        {
            _generation++;
            foreach (var cookie in SessionCookies())
            {
                cookie.Expired = true;
            }

            try
            {
                _secrets.Delete(SecretName);
            }
            catch (Exception e) when (IsStoreFailure(e))
            {
                try
                {
                    _secrets.Write(SecretName, "[]");
                }
                catch (Exception emptying) when (IsStoreFailure(emptying))
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e);
                }
            }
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
            var kept = (JsonSerializer.Deserialize(text, SignInJson.Default.ListStoredCookie) ?? [])
                .Where(c => c.ExpiresUtc is not { } expires || expires > DateTime.UtcNow)
                .ToList();

            // Tried in a scratch jar first, so a copy that is only partly good restores nothing rather than half a
            // session.
            var scratch = new CookieContainer();
            foreach (var c in kept)
            {
                scratch.Add(AtPath(c.Path), ToCookie(c));
            }

            foreach (var c in kept)
            {
                Cookies.Add(AtPath(c.Path), ToCookie(c));
            }
        }
        catch (Exception e) when (e is JsonException or CookieException or UriFormatException)
        {
            // A kept copy from an older build, or a damaged one: sign in again rather than fail. Removing it is
            // best-effort, so a store that can't delete it leaves the connection signed out, not unconstructed.
            try
            {
                _secrets.Delete(SecretName);
            }
            catch (Exception deleteFailure) when (IsStoreFailure(deleteFailure))
            {
            }
        }
    }

    private Cookie ToCookie(StoredCookie c)
    {
        // The JSON can be well-formed and still incomplete; treat that as a damaged copy.
        if (c.Name is null || c.Value is null || c.Path is null || c.Domain is null)
        {
            throw new JsonException("A kept cookie is missing its name, value, path or domain.");
        }

        // A host-only cookie is added without a domain, so the container scopes it to this host as the server set it;
        // naming the domain would widen it to every subdomain. A copy kept before HostOnly was recorded is host-only
        // when its domain is this host, as a cookie the server set without a Domain attribute always is.
        var hostOnly = c.HostOnly ?? (!c.Domain.StartsWith('.')
                                      && c.Domain.Equals(Origin.Host, StringComparison.OrdinalIgnoreCase));
        var cookie = hostOnly ? new Cookie(c.Name, c.Value, c.Path) : new Cookie(c.Name, c.Value, c.Path, c.Domain);
        cookie.Secure = c.Secure;
        cookie.HttpOnly = c.HttpOnly;
        cookie.Expires = c.ExpiresUtc ?? DateTime.MinValue;
        return cookie;
    }

    private static bool IsStoreFailure(Exception e) =>
        e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException;
}
