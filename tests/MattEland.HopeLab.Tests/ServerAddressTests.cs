using MattEland.HopeLab.Common;

namespace MattEland.HopeLab.Tests;

public sealed class ServerAddressTests
{
    [Theory]
    [InlineData("server.tail1234.ts.net", "https://server.tail1234.ts.net/")]
    [InlineData("  https://server.tail1234.ts.net/some/page?x=1#top  ", "https://server.tail1234.ts.net/")]
    [InlineData("http://localhost:5173", "http://localhost:5173/")]
    [InlineData("https://server.example.test:8443/", "https://server.example.test:8443/")]
    [InlineData("HTTPS://Server.Example.Test", "https://server.example.test/")]
    public void An_address_becomes_its_origin(string typed, string origin)
    {
        Assert.True(ServerAddress.TryParse(typed, out var parsed, out var problem));
        Assert.Equal(origin, parsed.ToString());
        Assert.Equal(ServerAddressProblem.None, problem);
    }

    [Theory]
    [InlineData(null, ServerAddressProblem.Empty)]
    [InlineData("   ", ServerAddressProblem.Empty)]
    [InlineData("ftp://server.example.test", ServerAddressProblem.NotWeb)]
    [InlineData("https://", ServerAddressProblem.NotWeb)]
    [InlineData("https://me:secret@server.example.test", ServerAddressProblem.WithSignIn)]
    public void An_address_that_wont_do_says_why(string? typed, ServerAddressProblem expected)
    {
        Assert.False(ServerAddress.TryParse(typed, out _, out var problem));
        Assert.Equal(expected, problem);
        Assert.Null(ServerAddress.Parse(typed));
    }

    [Theory]
    [InlineData("https://server.example.test/page")]
    [InlineData("https://server.example.test/?q=1")]
    [InlineData("https://server.example.test/#top")]
    public void Root_only_refuses_anything_after_the_origin(string typed)
    {
        Assert.False(ServerAddress.TryParse(typed, out _, out var problem, ServerAddressRules.RootOnly));
        Assert.Equal(ServerAddressProblem.NotRoot, problem);
        Assert.NotNull(ServerAddress.Parse(typed));
    }

    [Fact]
    public void Root_only_takes_the_root()
    {
        Assert.Equal("https://server.example.test/", ServerAddress.Parse("server.example.test/", ServerAddressRules.RootOnly)!.ToString());
    }

    [Fact]
    public void Same_origin_ignores_case_and_path_but_not_port_or_scheme()
    {
        var a = new Uri("https://Server.Example.Test/");
        Assert.True(ServerAddress.SameOrigin(a, new Uri("https://server.example.test/page")));
        Assert.False(ServerAddress.SameOrigin(a, new Uri("https://server.example.test:8443/")));
        Assert.False(ServerAddress.SameOrigin(a, new Uri("http://server.example.test/")));
        Assert.False(ServerAddress.SameOrigin(a, null));
    }
}
