using System.Net;
using System.Net.Http.Headers;

namespace MattEland.HopeLab.SignIn;

/// <summary>
/// What every request to a cookie-session server carries, in one place rather than at each call.
///
/// <list type="bullet">
/// <item><c>X-Requested-With: XMLHttpRequest</c>, which a server can require on every write from a cookie session as
/// its defence against a cross-site form posting with the person's cookie. A desktop app cannot be tricked that way,
/// but it is indistinguishable from a browser to the server, and that is the point of the cookie.</item>
/// <item><c>Accept: application/json</c>, so an expired session answers 401 rather than a redirect to a sign-in page,
/// which a desktop app cannot follow.</item>
/// <item>The cookie jar, handled here rather than by the socket handler, so the jar is one the app can read and copy
/// into a web view, and so a redirect is never followed with the session on it.</item>
/// </list>
/// </summary>
/// <param name="cookies">The jar that holds the session cookie.</param>
/// <param name="sessionCookiePrefix">The start of the session cookie's name, so other cookies don't count as a session.</param>
/// <param name="inner">The handler that does the sending.</param>
/// <param name="sessionCookieChanged">Called when a response brings a new session cookie.</param>
/// <param name="session">
/// When set, the connection that owns the session: a session cookie arriving on a response is taken only if the
/// session hasn't been forgotten since the request went out, and is kept for next time by it.
/// </param>
public sealed class CookieSessionHandler(
    CookieContainer cookies, string sessionCookiePrefix, HttpMessageHandler inner, Action? sessionCookieChanged = null,
    ISessionKeeper? session = null)
    : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!request.Headers.Contains("X-Requested-With"))
        {
            request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
        }
        if (request.Headers.Accept.Count == 0)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        if (request.RequestUri is { } uri && cookies.GetCookieHeader(uri) is { Length: > 0 } header)
        {
            request.Headers.Remove("Cookie");
            request.Headers.TryAddWithoutValidation("Cookie", header);
        }

        var generation = session?.Generation ?? 0;
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (request.RequestUri is { } sent && response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            var renewed = false;
            foreach (var setCookie in setCookies)
            {
                var isSession = setCookie.StartsWith(sessionCookiePrefix, StringComparison.Ordinal);
                try
                {
                    if (!isSession)
                    {
                        cookies.SetCookies(sent, setCookie);
                    }
                    else if (session is null)
                    {
                        cookies.SetCookies(sent, setCookie);
                        renewed = true;
                    }
                    else
                    {
                        // A response to a request sent before sign-out must not bring the session back.
                        renewed |= session.TakeSessionCookie(generation, () => cookies.SetCookies(sent, setCookie));
                    }
                }
                catch (CookieException)
                {
                    // One malformed cookie is not a failed call.
                }
            }

            // A sliding cookie is reissued as the session is used. Keeping the renewal means the kept copy lasts as
            // long as a browser's would, not a fixed term from the first sign-in. A kept copy that can't be written
            // is not a failed call.
            if (renewed)
            {
                try
                {
                    sessionCookieChanged?.Invoke();
                }
                catch (Exception)
                {
                }
            }
        }

        return response;
    }
}

/// <summary>The owner of a session cookie, as <see cref="CookieSessionHandler"/> sees it.</summary>
public interface ISessionKeeper
{
    /// <summary>Goes up each time the session is forgotten.</summary>
    long Generation { get; }

    /// <summary>
    /// Runs <paramref name="take"/> if the session hasn't been forgotten since <paramref name="generation"/>, and says
    /// whether it did.
    /// </summary>
    bool TakeSessionCookie(long generation, Action take);
}
