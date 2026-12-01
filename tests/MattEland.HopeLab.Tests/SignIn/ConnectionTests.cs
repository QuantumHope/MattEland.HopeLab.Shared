using System.Net;
using MattEland.HopeLab.SignIn;

namespace MattEland.HopeLab.Tests.SignIn;

public sealed class ConnectionTests
{
    private static readonly Uri Origin = new("https://server.example.test/");

    [Fact]
    public async Task EveryCallCarriesTheHeadersACookieServerExpects()
    {
        var server = new FakeServer().On("GET", "/identity/me", HttpStatusCode.OK, Servers.Owner);
        using var connection = new CookieConnection(Origin, new MemorySecretStore(), server);

        using var _ = await connection.Http.GetAsync("identity/me", CancellationToken.None);

        var sent = server.Sent.Single();
        Assert.Equal("XMLHttpRequest", sent.Headers.GetValues("X-Requested-With").Single());
        Assert.Contains(sent.Headers.Accept, a => a.MediaType == "application/json");
        Assert.Equal(new Uri(Origin, "identity/me"), sent.RequestUri);
    }

    [Fact]
    public async Task TheSessionCookieIsKeptSentAndRestored()
    {
        var secrets = new MemorySecretStore();
        var server = new FakeServer()
            .On("POST", "/identity/session", HttpStatusCode.NoContent, null,
                ("Set-Cookie", ".AspNetCore.Cookies=session-1; path=/; secure; httponly"))
            .On("GET", "/identity/me", HttpStatusCode.OK, Servers.Owner);

        using (var first = new CookieConnection(Origin, secrets, server))
        {
            using var __ = await first.Http.PostAsync("identity/session", new StringContent("""{"idToken":"id-1"}"""), CancellationToken.None);
            Assert.True(first.HasSession);
            Assert.Null(first.Save());
        }

        using var second = new CookieConnection(Origin, secrets, server);
        Assert.True(second.HasSession);
        using var _ = await second.Http.GetAsync("identity/me", CancellationToken.None);
        Assert.Contains(".AspNetCore.Cookies=session-1", server.Sent.Last().Headers.GetValues("Cookie").Single());
    }

    [Fact]
    public void ForgettingDropsTheKeptCopy()
    {
        var secrets = new MemorySecretStore();
        using var connection = new CookieConnection(Origin, secrets, new FakeServer());
        connection.Cookies.Add(Origin, new Cookie(".AspNetCore.Cookies", "session-1", "/", Origin.Host));
        connection.Save();

        connection.Forget();

        Assert.False(connection.HasSession);
        using var again = new CookieConnection(Origin, secrets, new FakeServer());
        Assert.False(again.HasSession);
    }

    private static readonly Uri Subdomain = new("https://other.server.example.test/");

    [Fact]
    public async Task AHostOnlyCookieStaysHostOnlyOnceRestored()
    {
        var secrets = new MemorySecretStore();
        var server = new FakeServer().On("POST", "/identity/session", HttpStatusCode.NoContent, null,
            ("Set-Cookie", ".AspNetCore.Cookies=session-1; path=/; secure; httponly"));
        using (var first = new CookieConnection(Origin, secrets, server))
        {
            using var _ = await first.Http.PostAsync("identity/session", new StringContent("{}"), CancellationToken.None);
            // A cookie the server shares with its subdomains keeps that scope too.
            first.Cookies.SetCookies(Origin, ".Shared=1; path=/; domain=server.example.test");
            Assert.Null(first.Save());
        }

        using var second = new CookieConnection(Origin, secrets, new FakeServer());

        Assert.Contains(".AspNetCore.Cookies=session-1", second.Cookies.GetCookieHeader(Origin));
        Assert.Equal(".Shared=1", second.Cookies.GetCookieHeader(Subdomain));
    }

    [Fact]
    public void ACopyKeptBeforeHostOnlyWasRecordedComesBackHostOnly()
    {
        var secrets = new MemorySecretStore();
        secrets.Write("cookies:https://server.example.test", """
            [{"name":".AspNetCore.Cookies","value":"session-1","path":"/","domain":"server.example.test","secure":true,"httpOnly":true,"expiresUtc":null}]
            """);

        using var connection = new CookieConnection(Origin, secrets, new FakeServer());

        Assert.True(connection.HasSession);
        Assert.Equal("", connection.Cookies.GetCookieHeader(Subdomain));
    }

    [Fact]
    public async Task ASessionCookieOnAPathIsKeptRestoredAndForgotten()
    {
        var secrets = new MemorySecretStore();
        var server = new FakeServer()
            .On("POST", "/api/session", HttpStatusCode.NoContent, null, ("Set-Cookie", ".AspNetCore.Cookies=session-1; path=/api"))
            .On("GET", "/api/me", HttpStatusCode.OK, Servers.Owner);
        using (var first = new CookieConnection(Origin, secrets, server))
        {
            using var _ = await first.Http.PostAsync("api/session", new StringContent("{}"), CancellationToken.None);
            Assert.True(first.HasSession);
            Assert.Null(first.Save());
        }

        using var second = new CookieConnection(Origin, secrets, server);
        Assert.True(second.HasSession);
        using (var _ = await second.Http.GetAsync("api/me", CancellationToken.None))
        {
            Assert.Contains(".AspNetCore.Cookies=session-1", server.Sent.Last().Headers.GetValues("Cookie").Single());
        }

        second.Forget();

        // Before any request prunes them: a web view copying the session gets nothing forgotten.
        Assert.Empty(second.SessionCookies());
        Assert.False(second.HasSession);
        Assert.Equal("", second.Cookies.GetCookieHeader(new Uri(Origin, "api/me")));
        using var third = new CookieConnection(Origin, secrets, new FakeServer());
        Assert.False(third.HasSession);
    }

    [Fact]
    public void ADamagedCopyThatCantBeRemovedStillOpensSignedOut()
    {
        using var connection = new CookieConnection(Origin, new UndeletableStore("not json"), new FakeServer());

        Assert.False(connection.HasSession);
    }

    [Fact]
    public void ForgettingWhenTheCopyCantBeRemovedEmptiesItSoTheNextStartIsSignedOut()
    {
        var secrets = new UndeletableStore(null);
        using (var connection = new CookieConnection(Origin, secrets, new FakeServer()))
        {
            connection.Cookies.Add(Origin, new Cookie(".AspNetCore.Cookies", "session-1", "/", Origin.Host));
            Assert.Null(connection.Save());

            connection.Forget();
            Assert.False(connection.HasSession);
        }

        using var next = new CookieConnection(Origin, secrets, new FakeServer());
        Assert.False(next.HasSession);
    }

    [Fact]
    public void ForgettingWhenTheCopyCantBeRemovedOrEmptiedStillDropsTheSessionAndSaysSo()
    {
        using var connection = new CookieConnection(Origin, new ReadOnlyStore(), new FakeServer());
        connection.Cookies.Add(Origin, new Cookie(".AspNetCore.Cookies", "session-1", "/", Origin.Host));

        var thrown = Assert.Throws<IOException>(connection.Forget);
        Assert.Equal("The file is in use.", thrown.Message);
        Assert.False(connection.HasSession);
    }

    [Fact]
    public void ACopyThatIsOnlyPartlyGoodRestoresNothing()
    {
        // The second cookie names a domain this server can't set, so the container refuses it.
        const string kept = """
            [{"Name":".AspNetCore.Cookies","Value":"chunks-2","Path":"/","Domain":"server.example.test","Secure":true,"HttpOnly":true,"ExpiresUtc":null,"HostOnly":true},
             {"Name":".AspNetCore.CookiesC1","Value":"part","Path":"/","Domain":".elsewhere.test","Secure":true,"HttpOnly":true,"ExpiresUtc":null,"HostOnly":false}]
            """;
        using var connection = new CookieConnection(Origin, new UndeletableStore(kept), new FakeServer());

        Assert.False(connection.HasSession);
        Assert.Empty(connection.SessionCookies());
    }

    [Fact]
    public void AHostOnlyCookieForTheParentDomainIsNotPartOfThisSession()
    {
        using var connection = new CookieConnection(Origin, new MemorySecretStore(), new FakeServer());
        connection.Cookies.Add(new Uri("https://example.test/"), new Cookie(".AspNetCore.Cookies", "parent", "/"));
        connection.Cookies.Add(Origin, new Cookie("theme", "dark", "/"));

        Assert.Equal(["theme"], connection.SessionCookies().Select(c => c.Name));
        Assert.False(connection.HasSession);
    }

    [Fact]
    public void ACookieOnAPathThatLooksLikeAHostIsRestoredForThisServer()
    {
        const string kept = """
            [{"Name":".AspNetCore.Cookies","Value":"session-1","Path":"//api","Domain":"server.example.test","Secure":true,"HttpOnly":true,"ExpiresUtc":null,"HostOnly":true}]
            """;
        using var connection = new CookieConnection(Origin, new UndeletableStore(kept), new FakeServer());

        Assert.True(connection.HasSession);
    }

    [Fact]
    public void AnIncompleteCopyOpensSignedOut()
    {
        using var connection = new CookieConnection(Origin, new UndeletableStore("[{}]"), new FakeServer());

        Assert.False(connection.HasSession);
    }

    /// <summary>Can neither remove nor overwrite anything.</summary>
    private sealed class ReadOnlyStore : ISecretStore
    {
        public string? Read(string name) => null;

        public void Write(string name, string value) => throw new IOException("The disk is read-only.");

        public void Delete(string name) => throw new IOException("The file is in use.");
    }

    /// <summary>Reads back what it was given; can't remove anything.</summary>
    private sealed class UndeletableStore(string? kept) : ISecretStore
    {
        public string? Read(string name) => kept;

        public void Write(string name, string value) => kept = value;

        public void Delete(string name) => throw new IOException("The file is in use.");
    }

    [Fact]
    public async Task ACallersOwnRequestedWithIsNotSentTwice()
    {
        var server = new FakeServer().On("GET", "/identity/me", HttpStatusCode.OK, Servers.Owner);
        using var connection = new CookieConnection(Origin, new MemorySecretStore(), server);
        using var request = new HttpRequestMessage(HttpMethod.Get, "identity/me");
        request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");

        using var _ = await connection.Http.SendAsync(request, CancellationToken.None);

        Assert.Equal("XMLHttpRequest", server.Sent.Single().Headers.GetValues("X-Requested-With").Single());
    }

    [Fact]
    public async Task AResponseThatLandsAfterSignOutDoesNotBringTheSessionBack()
    {
        var secrets = new MemorySecretStore();
        var server = new FakeServer()
            .On("GET", "/v1/projects", HttpStatusCode.OK, "[]", ("Set-Cookie", ".AspNetCore.Cookies=renewed; path=/"));
        using var connection = new CookieConnection(Origin, secrets, server);
        connection.Cookies.Add(Origin, new Cookie(".AspNetCore.Cookies", "session-1", "/", Origin.Host));
        connection.Save();

        server.Gate = new TaskCompletionSource();
        var inFlight = connection.Http.GetAsync("v1/projects", CancellationToken.None);
        while (server.Sent.Count == 0) await Task.Delay(5);
        connection.Forget();
        server.Gate.SetResult();
        using var _ = await inFlight;

        Assert.False(connection.HasSession);
        using var reopened = new CookieConnection(Origin, secrets, new FakeServer());
        Assert.False(reopened.HasSession);
    }

    [Fact]
    public async Task RenewalsAtOnceKeepOneWholeCopy()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"hopelab-secrets-{Guid.NewGuid():N}");
        try
        {
            var secrets = new FileSecretStore(folder, "Example secrets");
            var count = 0;
            var server = new FakeServer().On("GET", "/v1/projects",
                _ => FakeServer.Respond(HttpStatusCode.OK, "[]",
                    ("Set-Cookie", $".AspNetCore.Cookies=renewed-{Interlocked.Increment(ref count)}; path=/")));
            using var connection = new CookieConnection(Origin, secrets, server);

            await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
            {
                using var response = await connection.Http.GetAsync("v1/projects", CancellationToken.None);
            }));

            using var reopened = new CookieConnection(Origin, secrets, new FakeServer());
            Assert.StartsWith("renewed-", reopened.SessionCookies().Single(c => c.Name == ".AspNetCore.Cookies").Value);
            Assert.DoesNotContain(Directory.GetFiles(folder), f => f.EndsWith(".tmp", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ADamagedKeptCopyMeansSigningInAgain()
    {
        var secrets = new MemorySecretStore();
        secrets.Write("cookies:https://server.example.test", "not json");

        using var connection = new CookieConnection(Origin, secrets, new FakeServer());

        Assert.False(connection.HasSession);
        Assert.Null(secrets.Read("cookies:https://server.example.test"));
    }
}
