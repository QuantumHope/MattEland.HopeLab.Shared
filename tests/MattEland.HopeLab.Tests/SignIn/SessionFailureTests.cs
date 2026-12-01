using System.Net;
using System.Web;
using MattEland.HopeLab.SignIn;

namespace MattEland.HopeLab.Tests.SignIn;

/// <summary>
/// The ways a sign-in or a renewal can go wrong, each ending on a screen with a sentence rather than
/// an exception nobody sees . The happy paths are in <see cref="SessionTests"/>.
/// </summary>
public sealed class SessionFailureTests
{
    private static readonly Uri Origin = new("https://server.example.test/");
    private const string Refresh = "google-refresh:https://server.example.test";

    private static (DesktopSession Session, FakeServer Cora, FakeServer Google, ISecretStore Secrets) Make(
        Action<FakeServer> cora, Func<Uri, Task>? browser = null, ISecretStore? secrets = null, HttpMessageHandler? google = null)
    {
        var server = new FakeServer();
        cora(server);
        var googleServer = new FakeServer();
        secrets ??= new MemorySecretStore();
        var connection = new CookieConnection(Origin, secrets, server);
        var signIn = new GoogleDesktopSignIn(new HttpClient(google ?? googleServer), browser ?? (_ => Task.CompletedTask), "Example");
        return (new DesktopSession(connection, secrets, signIn, Servers.Options), server, googleServer, secrets);
    }

    /// <summary>A browser that goes straight back to the loopback with a code, as Google would.</summary>
    private static Func<Uri, Task> BrowserThatSignsIn(HttpClient browser) => authorize =>
    {
        var query = HttpUtility.ParseQueryString(authorize.Query);
        _ = browser.GetAsync(new Uri($"{query["redirect_uri"]}?code=code-1&state={Uri.EscapeDataString(query["state"]!)}"));
        return Task.CompletedTask;
    };

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task AServerErrorDuringARenewalLeavesTheSignInScreenAndKeepsTheToken(HttpStatusCode status)
    {
        var (session, _, google, secrets) = Make(s => s
            .On("GET", "/identity/me", HttpStatusCode.Unauthorized)
            .On("GET", "/identity/desktop-sign-in", HttpStatusCode.OK, Servers.DesktopClient)
            .On("POST", "/identity/session", status));
        secrets.Write(Refresh, "refresh-1");
        google.On("POST", "/token", HttpStatusCode.OK, """{"id_token":"id-2"}""");

        var check = await session.CheckAsync(CancellationToken.None);

        Assert.Equal(SessionState.SignInNeeded, check.State);
        Assert.Equal("refresh-1", secrets.Read(Refresh));
    }

    [Fact]
    public async Task ARenewalTheServerRefusesDropsTheToken()
    {
        var (session, _, google, secrets) = Make(s => s
            .On("GET", "/identity/me", HttpStatusCode.Unauthorized)
            .On("GET", "/identity/desktop-sign-in", HttpStatusCode.OK, Servers.DesktopClient)
            .On("POST", "/identity/session", HttpStatusCode.Unauthorized));
        secrets.Write(Refresh, "refresh-1");
        google.On("POST", "/token", HttpStatusCode.OK, """{"id_token":"id-2"}""");

        Assert.Equal(SessionState.SignInNeeded, (await session.CheckAsync(CancellationToken.None)).State);
        Assert.Null(secrets.Read(Refresh));
    }

    [Fact]
    public async Task GoogleOutOfReachDuringARenewalKeepsTheToken()
    {
        var (session, _, _, secrets) = Make(s => s
            .On("GET", "/identity/me", HttpStatusCode.Unauthorized)
            .On("GET", "/identity/desktop-sign-in", HttpStatusCode.OK, Servers.DesktopClient),
            google: new NoServer());
        secrets.Write(Refresh, "refresh-1");

        Assert.Equal(SessionState.SignInNeeded, (await session.CheckAsync(CancellationToken.None)).State);
        Assert.Equal("refresh-1", secrets.Read(Refresh));
    }

    [Fact]
    public async Task ADesktopClientLookupThatFailsDuringARenewalIsNotAnException()
    {
        var (session, _, _, secrets) = Make(s => s
            .On("GET", "/identity/me", HttpStatusCode.Unauthorized)
            .On("GET", "/identity/desktop-sign-in", HttpStatusCode.InternalServerError));
        secrets.Write(Refresh, "refresh-1");

        Assert.Equal(SessionState.SignInNeeded, (await session.CheckAsync(CancellationToken.None)).State);
    }

    [Fact]
    public async Task ABrowserThatWontOpenIsSaid()
    {
        var (session, _, _, _) = Make(
            s => s.On("GET", "/identity/desktop-sign-in", HttpStatusCode.OK, Servers.DesktopClient),
            browser: _ => throw new System.ComponentModel.Win32Exception("No application is associated"));

        var check = await session.SignInAsync(CancellationToken.None);

        Assert.Equal(SessionState.SignInNeeded, check.State);
        Assert.Equal("Example couldn't open your browser for Google's sign-in.", check.Problem);
    }

    [Fact]
    public async Task GoogleTakingTooLongIsSaid()
    {
        using var browser = new HttpClient();
        var slow = new FakeServer().On("POST", "/token", _ => throw new TaskCanceledException("HttpClient.Timeout"));
        var (session, _, _, _) = Make(
            s => s.On("GET", "/identity/desktop-sign-in", HttpStatusCode.OK, Servers.DesktopClient),
            browser: BrowserThatSignsIn(browser), google: slow);

        var check = await session.SignInAsync(CancellationToken.None);

        Assert.Equal(SessionState.SignInNeeded, check.State);
        Assert.Contains("took too long", check.Problem);
    }

    [Fact]
    public async Task AServerErrorAfterGoogleIsSaid()
    {
        using var browser = new HttpClient();
        var (session, _, google, _) = Make(s => s
            .On("GET", "/identity/desktop-sign-in", HttpStatusCode.OK, Servers.DesktopClient)
            .On("POST", "/identity/session", HttpStatusCode.InternalServerError),
            browser: BrowserThatSignsIn(browser));
        google.On("POST", "/token", HttpStatusCode.OK, """{"id_token":"id-1"}""");

        var check = await session.SignInAsync(CancellationToken.None);

        Assert.Equal(SessionState.SignInNeeded, check.State);
        Assert.Equal("Example couldn't finish the sign-in (500). Try again in a moment.", check.Problem);
    }

    [Fact]
    public async Task ASignInThatCantBeKeptStillSignsInAndSaysSo()
    {
        using var browser = new HttpClient();
        var (session, _, google, _) = Make(s => s
            .On("GET", "/identity/desktop-sign-in", HttpStatusCode.OK, Servers.DesktopClient)
            .On("POST", "/identity/session", HttpStatusCode.NoContent, null, ("Set-Cookie", ".AspNetCore.Cookies=session-1; path=/"))
            .On("GET", "/identity/me", HttpStatusCode.OK, Servers.Guest),
            browser: BrowserThatSignsIn(browser), secrets: new FailingSecretStore());
        google.On("POST", "/token", HttpStatusCode.OK, """{"id_token":"id-1","refresh_token":"refresh-1"}""");

        var check = await session.SignInAsync(CancellationToken.None);

        Assert.Equal(SessionState.SignedIn, check.State);
        Assert.StartsWith("Signed in for now, but the sign-in couldn't be kept for next time", check.Notice);
    }

    [Fact]
    public async Task AnAcceptedSignInWhoseCookieDidntComeBackIsSaid()
    {
        using var browser = new HttpClient();
        var (session, _, google, _) = Make(s => s
            .On("GET", "/identity/desktop-sign-in", HttpStatusCode.OK, Servers.DesktopClient)
            .On("POST", "/identity/session", HttpStatusCode.NoContent)
            .On("GET", "/identity/me", HttpStatusCode.Unauthorized),
            browser: BrowserThatSignsIn(browser));
        google.On("POST", "/token", HttpStatusCode.OK, """{"id_token":"id-1"}""");

        var check = await session.SignInAsync(CancellationToken.None);

        Assert.Equal(SessionState.SignInNeeded, check.State);
        Assert.StartsWith("Example accepted the sign-in but didn't keep the session.", check.Problem);
    }

    [Fact]
    public async Task SigningOutRevokesTheRefreshTokenAtGoogle()
    {
        var (session, _, google, secrets) = Make(s => s.On("POST", "/identity/logout", HttpStatusCode.NoContent));
        secrets.Write(Refresh, "refresh-1");
        google.On("POST", "/revoke", HttpStatusCode.OK);

        Assert.Null(await session.SignOutAsync(CancellationToken.None));

        Assert.Equal("token=refresh-1", google.Bodies.Single());
        Assert.Null(secrets.Read(Refresh));
    }

    [Fact]
    public async Task SigningOutWithGoogleOutOfReachStillSignsOut()
    {
        var (session, _, _, secrets) = Make(s => s.On("POST", "/identity/logout", HttpStatusCode.NoContent), google: new NoServer());
        secrets.Write(Refresh, "refresh-1");

        Assert.Null(await session.SignOutAsync(CancellationToken.None));

        Assert.Null(secrets.Read(Refresh));
    }

    [Fact]
    public async Task SigningOutWhenTheCookieCantBeRemovedStillRevokesAndForgetsEverythingElse()
    {
        var secrets = new CookiesStuckStore();
        var (session, _, google, _) = Make(s => s
            .On("GET", "/identity/me", HttpStatusCode.OK, Servers.Guest)
            .On("POST", "/identity/logout", HttpStatusCode.NoContent), secrets: secrets);
        secrets.Write(Refresh, "refresh-1");
        google.On("POST", "/revoke", HttpStatusCode.OK);
        session.Connection.Cookies.Add(Origin, new Cookie(".AspNetCore.Cookies", "session-1", "/", Origin.Host));
        await session.CheckAsync(CancellationToken.None);
        Assert.NotNull(session.Person);
        secrets.Stuck = true;

        var problem = await session.SignOutAsync(CancellationToken.None);

        Assert.Equal("Signed out, but the sign-in couldn't be removed from this computer: The file is in use.", problem);
        Assert.Equal("token=refresh-1", google.Bodies.Single());
        Assert.Null(secrets.Read(Refresh));
        Assert.False(session.Connection.HasSession);
        Assert.Null(session.Person);
        Assert.Equal(SessionState.SignInNeeded, session.LastState);
    }

    [Fact]
    public async Task SigningOutSaysWhenTheRefreshTokenCantBeRemoved()
    {
        var (session, _, _, _) = Make(s => s.On("POST", "/identity/logout", HttpStatusCode.NoContent), secrets: new RefreshStuckStore());

        var problem = await session.SignOutAsync(CancellationToken.None);

        Assert.Equal("Signed out, but the sign-in couldn't be removed from this computer: The refresh token is locked.", problem);
        Assert.Equal(SessionState.SignInNeeded, session.LastState);
    }

    [Fact]
    public async Task ASignOutCancelledBeforeGoogleHadTheRevokeKeepsTheRefreshTokenToRevokeLater()
    {
        using var cancel = new CancellationTokenSource();
        var (session, _, _, secrets) = Make(s => s.On("POST", "/identity/logout", HttpStatusCode.NoContent),
            google: new CancelsOnRevoke(cancel));
        secrets.Write(Refresh, "refresh-1");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.SignOutAsync(cancel.Token));

        Assert.Equal("refresh-1", secrets.Read(Refresh));
        Assert.Null(session.Person);
        Assert.Equal(SessionState.SignInNeeded, session.LastState);
    }

    /// <summary>Google, with the caller giving up while the revoke is on its way.</summary>
    private sealed class CancelsOnRevoke(CancellationTokenSource cancel) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancel.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    [Fact]
    public async Task ARenewedCookieIsKeptForNextTime()
    {
        var secrets = new MemorySecretStore();
        var server = new FakeServer()
            .On("GET", "/identity/me", HttpStatusCode.OK, Servers.Guest, ("Set-Cookie", ".AspNetCore.Cookies=renewed; path=/"));
        var connection = new CookieConnection(Origin, secrets, server);
        connection.Cookies.Add(Origin, new Cookie(".AspNetCore.Cookies", "first", "/", Origin.Host));
        connection.Save();
        var session = new DesktopSession(connection, secrets, new GoogleDesktopSignIn(new HttpClient(new NoServer()), _ => Task.CompletedTask, "Example"), Servers.Options);

        await session.CheckAsync(CancellationToken.None);

        var reopened = new CookieConnection(Origin, secrets, new NoServer());
        Assert.Equal("renewed", reopened.SessionCookies().Single(c => c.Name == ".AspNetCore.Cookies").Value);
    }

    [Fact]
    public void TheLoopbackFallsBackWhenTheFirstAddressCantBeHeard()
    {
        // 192.0.2.1 is TEST-NET-1: never this computer, so listening on it fails as an address
        // without a URL reservation fails on Windows, and the next address is used.
        var port = FreePort();
        var (listener, redirect) = new GoogleDesktopSignIn(new HttpClient(), _ => Task.CompletedTask, "Example").Listen(port, "192.0.2.1", "127.0.0.1");
        using (listener)
        {
            Assert.Equal(new Uri($"http://127.0.0.1:{port}/"), redirect);
            Assert.True(listener.IsListening);
        }
    }

    private static int FreePort()
    {
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    /// <summary>Keeps everything, but can't remove the kept cookies.</summary>
    private sealed class CookiesStuckStore : ISecretStore
    {
        private readonly MemorySecretStore _inner = new();

        public string? Read(string name) => _inner.Read(name);

        /// <summary>Once set, the kept cookies can be neither removed nor overwritten.</summary>
        public bool Stuck { get; set; }

        public void Write(string name, string value)
        {
            if (Stuck && name.StartsWith("cookies:", StringComparison.Ordinal))
            {
                throw new IOException("The disk is read-only.");
            }

            _inner.Write(name, value);
        }

        public void Delete(string name)
        {
            if (name.StartsWith("cookies:", StringComparison.Ordinal))
            {
                throw new IOException("The file is in use.");
            }

            _inner.Delete(name);
        }
    }

    /// <summary>Everything works but removing the Google refresh token.</summary>
    private sealed class RefreshStuckStore : ISecretStore
    {
        private readonly MemorySecretStore _inner = new();

        public string? Read(string name) => _inner.Read(name);

        public void Write(string name, string value) => _inner.Write(name, value);

        public void Delete(string name)
        {
            if (name.StartsWith("google-refresh:", StringComparison.Ordinal))
            {
                throw new IOException("The refresh token is locked.");
            }

            _inner.Delete(name);
        }
    }

    private sealed class FailingSecretStore : ISecretStore
    {
        public string? Read(string name) => null;

        public void Write(string name, string value) => throw new IOException("The disk is read-only.");

        public void Delete(string name) => throw new IOException("The disk is read-only.");
    }
}
