using System.Net;
using MattEland.HopeLab.SignIn;

namespace MattEland.HopeLab.Tests.SignIn;

public sealed class SessionTests
{
    private static readonly Uri Origin = new("https://server.example.test/");

    private static (DesktopSession Session, FakeServer Cora, FakeServer Google, MemorySecretStore Secrets) Make(
        Action<FakeServer> cora, Uri? origin = null, Func<Uri, Task>? browser = null, DesktopSessionOptions? options = null)
    {
        var server = new FakeServer();
        cora(server);
        var google = new FakeServer();
        var secrets = new MemorySecretStore();
        var connection = new CookieConnection(origin ?? Origin, secrets, server);
        var signIn = new GoogleDesktopSignIn(new HttpClient(google), browser ?? (_ => Task.CompletedTask), "Example");
        return (new DesktopSession(connection, secrets, signIn, options ?? Servers.Options), server, google, secrets);
    }

    [Fact]
    public async Task ASignedInPersonIsReadFromTheIdentityRoute()
    {
        var (session, _, _, _) = Make(s => s.On("GET", "/identity/me", HttpStatusCode.OK, Servers.Owner));

        var check = await session.CheckAsync(CancellationToken.None);

        Assert.Equal(SessionState.SignedIn, check.State);
        Assert.Equal(new SessionPerson("google:owner", "owner@example.test", "Owner"), session.Person);
        Assert.True(session.Identity!.Value.GetProperty("isOwner").GetBoolean());
    }

    [Fact]
    public async Task TheRoutesAreTheServersOwn()
    {
        var options = Servers.Options with { IdentityPath = "api/whoami" };
        var (session, server, _, _) = Make(s => s.On("GET", "/api/whoami", HttpStatusCode.OK, Servers.Guest), options: options);

        Assert.Equal(SessionState.SignedIn, (await session.CheckAsync(CancellationToken.None)).State);
        Assert.Equal(0, server.Calls("GET", "/identity/me"));
    }

    [Fact]
    public async Task AnswersThatArentAnIdentityAreUnreachableNotAnException()
    {
        var (session, _, _, _) = Make(s => s.On("GET", "/identity/me", HttpStatusCode.OK, "<html>proxy</html>"));

        var check = await session.CheckAsync(CancellationToken.None);

        Assert.Equal(SessionState.Unreachable, check.State);
        Assert.Null(session.Person);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, SessionState.SignInNeeded)]
    [InlineData(HttpStatusCode.Forbidden, SessionState.NotApproved)]
    [InlineData(HttpStatusCode.BadGateway, SessionState.Unreachable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, SessionState.Unreachable)]
    [InlineData(HttpStatusCode.InternalServerError, SessionState.Unreachable)]
    public async Task WhatTheServerAnswersDecidesTheScreen(HttpStatusCode status, SessionState state)
    {
        var (session, _, _, _) = Make(s => s.On("GET", "/identity/me", status));

        var check = await session.CheckAsync(CancellationToken.None);

        Assert.Equal(state, check.State);
        Assert.Null(session.Person);
    }

    [Fact]
    public async Task NoServerAtAllIsUnreachable()
    {
        var connection = new CookieConnection(Origin, new MemorySecretStore(), new NoServer());
        var session = new DesktopSession(connection, new MemorySecretStore(), new GoogleDesktopSignIn(new HttpClient(new NoServer()), _ => Task.CompletedTask, "Example"), Servers.Options);

        var check = await session.CheckAsync(CancellationToken.None);

        Assert.Equal(SessionState.Unreachable, check.State);
        Assert.Equal("Example didn't answer at server.example.test. Check that the server is running.", check.Problem);
    }

    [Fact]
    public async Task AKeptRefreshTokenSignsInAgainWithoutTheBrowser()
    {
        var signedIn = false;
        var (session, cora, google, secrets) = Make(s => s
            .On("GET", "/identity/me", _ => signedIn
                ? FakeServer.Respond(HttpStatusCode.OK, Servers.Guest)
                : FakeServer.Respond(HttpStatusCode.Unauthorized))
            .On("GET", "/identity/desktop-sign-in", HttpStatusCode.OK, Servers.DesktopClient)
            .On("POST", "/identity/session", _ =>
            {
                signedIn = true;
                return FakeServer.Respond(HttpStatusCode.NoContent, null, ("Set-Cookie", ".AspNetCore.Cookies=session-2; path=/"));
            }),
            browser: _ => throw new InvalidOperationException("The browser should not open."));
        secrets.Write("google-refresh:https://server.example.test", "refresh-1");
        google.On("POST", "/token", HttpStatusCode.OK, """{"id_token":"id-2"}""");

        var check = await session.CheckAsync(CancellationToken.None);

        Assert.Equal(SessionState.SignedIn, check.State);
        Assert.Contains("\"idToken\":\"id-2\"", cora.Bodies[cora.Sent.FindIndex(r => r.RequestUri!.AbsolutePath == "/identity/session")]);
        Assert.True(session.Connection.HasSession);
        Assert.Equal("refresh-1", secrets.Read("google-refresh:https://server.example.test"));
    }

    [Fact]
    public async Task ARevokedRefreshTokenIsDropped()
    {
        var (session, _, google, secrets) = Make(s => s
            .On("GET", "/identity/me", HttpStatusCode.Unauthorized)
            .On("GET", "/identity/desktop-sign-in", HttpStatusCode.OK, Servers.DesktopClient));
        secrets.Write("google-refresh:https://server.example.test", "refresh-1");
        google.On("POST", "/token", HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");

        Assert.Equal(SessionState.SignInNeeded, (await session.CheckAsync(CancellationToken.None)).State);
        Assert.Null(secrets.Read("google-refresh:https://server.example.test"));
    }

    [Fact]
    public async Task TheDevelopmentServerNeverTriesGoogle()
    {
        var (session, cora, google, secrets) = Make(s => s.On("GET", "/identity/me", HttpStatusCode.Unauthorized), Servers.DevelopmentServer);
        secrets.Write("google-refresh:http://localhost:5173", "refresh-1");

        Assert.Equal(SessionState.SignInNeeded, (await session.CheckAsync(CancellationToken.None)).State);
        Assert.Empty(google.Sent);
        Assert.Equal(0, cora.Calls("GET", "/identity/desktop-sign-in"));
    }

    [Fact]
    public async Task AServerWithNoDesktopClientSaysWhatItsOwnerDoes()
    {
        var (session, _, google, _) = Make(s => s.On("GET", "/identity/desktop-sign-in", HttpStatusCode.NotFound,
            """{"title":"Desktop sign-in isn't set up","status":404,"code":"DESKTOP_CLIENT_NOT_CONFIGURED"}"""));

        var check = await session.SignInAsync(CancellationToken.None);

        Assert.Equal(SessionState.DesktopSignInNotSetUp, check.State);
        Assert.Equal("This server isn't set up for desktop sign-in yet. Its owner sets the desktop client in the server's settings.", check.Problem);
        Assert.Empty(google.Sent);
    }

    [Fact]
    public async Task SigningOutForgetsTheSessionAndTheRefreshToken()
    {
        var (session, cora, _, secrets) = Make(s => s
            .On("GET", "/identity/me", HttpStatusCode.OK, Servers.Guest)
            .On("POST", "/identity/logout", HttpStatusCode.NoContent));
        secrets.Write("google-refresh:https://server.example.test", "refresh-1");
        session.Connection.Cookies.Add(Origin, new Cookie(".AspNetCore.Cookies", "session-1", "/", Origin.Host));
        await session.CheckAsync(CancellationToken.None);

        await session.SignOutAsync(CancellationToken.None);

        Assert.Equal(1, cora.Calls("POST", "/identity/logout"));
        Assert.False(session.Connection.HasSession);
        Assert.Null(session.Person);
        Assert.Null(secrets.Read("google-refresh:https://server.example.test"));
    }
}
