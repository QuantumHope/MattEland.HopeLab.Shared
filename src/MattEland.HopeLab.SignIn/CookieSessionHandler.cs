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
public sealed class CookieSessionHandler(
    CookieContainer cookies, string sessionCookiePrefix, HttpMessageHandler inner, Action? sessionCookieChanged = null)
    : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
        if (request.Headers.Accept.Count == 0)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        if (request.RequestUri is { } uri && cookies.GetCookieHeader(uri) is { Length: > 0 } header)
        {
            request.Headers.Remove("Cookie");
            request.Headers.TryAddWithoutValidation("Cookie", header);
        }

        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (request.RequestUri is { } sent && response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            var session = false;
            foreach (var setCookie in setCookies)
            {
                try
                {
                    cookies.SetCookies(sent, setCookie);
                    session |= setCookie.StartsWith(sessionCookiePrefix, StringComparison.Ordinal);
                }
                catch (CookieException)
                {
                    // One malformed cookie is not a failed call.
                }
            }

            // A sliding cookie is reissued as the session is used. Keeping the renewal means the kept copy lasts as
            // long as a browser's would, not a fixed term from the first sign-in.
            if (session)
            {
                sessionCookieChanged?.Invoke();
            }
        }

        return response;
    }
}
