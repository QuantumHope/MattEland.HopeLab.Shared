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
