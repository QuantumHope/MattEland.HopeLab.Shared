using System.Net;
using System.Web;
using MattEland.HopeLab.SignIn;

namespace MattEland.HopeLab.Tests.SignIn;

public sealed class DesktopSignInTests
{
    /// <summary>RFC 7636, appendix B: the verifier and challenge its example gives.</summary>
    [Fact]
    public void TheChallengeIsTheRfcExample()
    {
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            Pkce.ChallengeFor("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    [Fact]
    public void AFreshPairIsNewEachTimeAndUrlSafe()
    {
        var one = Pkce.Create();
        var two = Pkce.Create();
        Assert.NotEqual(one.Verifier, two.Verifier);
        Assert.InRange(one.Verifier.Length, 43, 128);
        Assert.Matches("^[A-Za-z0-9_-]+$", one.Verifier);
        Assert.Equal(Pkce.ChallengeFor(one.Verifier), one.Challenge);
    }

    [Fact]
    public void TheBrowserIsSentToGoogleWithPkceAndTheLoopback()
    {
        var pkce = Pkce.Create();
        var uri = GoogleDesktopSignIn.AuthorizeUri("desktop-client", new Uri("http://127.0.0.1:51234/"), pkce, "state-1");
        var query = HttpUtility.ParseQueryString(uri.Query);

        Assert.Equal("accounts.google.com", uri.Host);
        Assert.Equal("desktop-client", query["client_id"]);
        Assert.Equal("http://127.0.0.1:51234/", query["redirect_uri"]);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("openid email profile", query["scope"]);
        Assert.Equal(pkce.Challenge, query["code_challenge"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("state-1", query["state"]);
        Assert.Equal("offline", query["access_type"]);
    }

    [Fact]
    public async Task ARefreshSendsTheSecretOnlyWhenThereIsOne()
    {
        var google = new FakeServer().On("POST", "/token", HttpStatusCode.OK, """{"id_token":"id-2"}""");
        var signIn = new GoogleDesktopSignIn(new HttpClient(google), _ => Task.CompletedTask, "Example");

        var tokens = await signIn.RefreshAsync("desktop-client", null, "refresh-1", CancellationToken.None);

        Assert.Equal("id-2", tokens.IdToken);
        var form = HttpUtility.ParseQueryString(google.Bodies.Single()!);
        Assert.Equal("refresh_token", form["grant_type"]);
        Assert.Equal("refresh-1", form["refresh_token"]);
        Assert.Null(form["client_secret"]);
    }

    [Fact]
    public async Task ARevokedRefreshAsksForAFreshSignIn()
    {
        var google = new FakeServer().On("POST", "/token", HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
        var signIn = new GoogleDesktopSignIn(new HttpClient(google), _ => Task.CompletedTask, "Example");

        var e = await Assert.ThrowsAsync<GoogleSignInException>(() =>
            signIn.RefreshAsync("desktop-client", "secret", "refresh-1", CancellationToken.None));
        Assert.Equal("Google asked for a fresh sign-in.", e.Message);
    }

    [Theory]
    [InlineData("invalid_client")]
    [InlineData("unauthorized_client")]
    public async Task ARefreshForAReplacedDesktopClientAsksForAFreshSignIn(string error)
    {
        var google = new FakeServer().On("POST", "/token", HttpStatusCode.Unauthorized, $$"""{"error":"{{error}}"}""");
        var signIn = new GoogleDesktopSignIn(new HttpClient(google), _ => Task.CompletedTask, "Example");

        var e = await Assert.ThrowsAsync<GoogleSignInException>(() =>
            signIn.RefreshAsync("desktop-client", "secret", "refresh-1", CancellationToken.None));
        Assert.True(e.FreshSignInNeeded);
    }

    [Fact]
    public async Task CancellingWhileTheBrowserIsOpenIsACancelNotAFailedSignIn()
    {
        var signIn = new GoogleDesktopSignIn(new HttpClient(new FakeServer()), _ => Task.CompletedTask, "Example");
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            signIn.SignInAsync("desktop-client", null, cancel.Token));
    }

    [Fact]
    public async Task ATabClosedBeforeItsPageArrivesStillSignsIn()
    {
        var google = new FakeServer().On("POST", "/token", HttpStatusCode.OK, """{"id_token":"id-1"}""");
        var signIn = new GoogleDesktopSignIn(new HttpClient(google), async authorize =>
        {
            // A raw socket that sends Google's answer and hangs up without reading the page.
            var query = HttpUtility.ParseQueryString(authorize.Query);
            var back = new Uri(query["redirect_uri"]!);
            using var socket = new System.Net.Sockets.TcpClient();
            await socket.ConnectAsync(back.Host, back.Port);
            var line = $"GET /?code=code-1&state={Uri.EscapeDataString(query["state"]!)} HTTP/1.1\r\nHost: {back.Authority}\r\n\r\n";
            await socket.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(line));
            socket.Client.LingerState = new System.Net.Sockets.LingerOption(true, 0);
        }, "Example");

        var tokens = await signIn.SignInAsync("desktop-client", null, CancellationToken.None);

        Assert.Equal("id-1", tokens.IdToken);
    }

    /// <summary>
    /// The whole loopback round trip: the "browser" here is a request to the redirect the app opened,
    /// carrying the code and state Google would send back.
    /// </summary>
    [Fact]
    public async Task TheLoopbackTakesGooglesCodeAndExchangesItWithTheVerifier()
    {
        var google = new FakeServer().On("POST", "/token", HttpStatusCode.OK, """{"id_token":"id-1","refresh_token":"refresh-1"}""");
        using var browser = new HttpClient();
        Task<string>? page = null;
        var signIn = new GoogleDesktopSignIn(new HttpClient(google), authorize =>
        {
            // A browser opens and goes on by itself; the app doesn't wait on it.
            var query = HttpUtility.ParseQueryString(authorize.Query);
            var back = new Uri($"{query["redirect_uri"]}?code=code-1&state={Uri.EscapeDataString(query["state"]!)}");
            page = browser.GetStringAsync(back);
            return Task.CompletedTask;
        }, "Example");

        var tokens = await signIn.SignInAsync("desktop-client", "secret", CancellationToken.None);

        Assert.Equal(new GoogleTokens("id-1", "refresh-1"), tokens);
        Assert.Contains("go back to Example", await page!);
        var form = HttpUtility.ParseQueryString(google.Bodies.Single()!);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal("code-1", form["code"]);
        Assert.Equal("secret", form["client_secret"]);
        Assert.Matches("^[A-Za-z0-9_-]{43,128}$", form["code_verifier"]!);
        Assert.StartsWith("http://127.0.0.1:", form["redirect_uri"]);
    }

    [Fact]
    public async Task AReplyWithTheWrongStateIsRefused()
    {
        var google = new FakeServer();
        using var browser = new HttpClient();
        var signIn = new GoogleDesktopSignIn(new HttpClient(google), authorize =>
        {
            var query = HttpUtility.ParseQueryString(authorize.Query);
            _ = browser.GetAsync(new Uri($"{query["redirect_uri"]}?code=code-1&state=someone-else"));
            return Task.CompletedTask;
        }, "Example");

        await Assert.ThrowsAsync<GoogleSignInException>(() =>
            signIn.SignInAsync("desktop-client", null, CancellationToken.None));
        Assert.Empty(google.Sent);
    }
}
