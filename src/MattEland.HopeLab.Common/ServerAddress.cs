namespace MattEland.HopeLab.Common;

/// <summary>What is wrong with an address someone typed for a server.</summary>
public enum ServerAddressProblem
{
    None,

    /// <summary>Nothing was typed.</summary>
    Empty,

    /// <summary>It isn't an http or https address with a host.</summary>
    NotWeb,

    /// <summary>It has a name or password in it (<c>https://me:secret@host</c>).</summary>
    WithSignIn,

    /// <summary>It has a path, query or fragment, and the rules ask for the server's root only.</summary>
    NotRoot,
}

/// <summary>What to do with the rest of an address after the server's origin.</summary>
public enum ServerAddressRules
{
    /// <summary>Keep only the origin, so a pasted link to any page of the server works.</summary>
    TrimToOrigin,

    /// <summary>Refuse anything with a path, query or fragment, for apps that must be given the root exactly.</summary>
    RootOnly,
}

/// <summary>
/// Turns what someone types for a server into the origin an app talks to. <c>myserver.tailnet.ts.net</c> becomes
/// <c>https://myserver.tailnet.ts.net/</c>; http is kept only when it was typed, for a server on this machine; a name
/// or password in the address is always refused, because the app signs in by its own means.
/// </summary>
public static class ServerAddress
{
    /// <summary>The origin with a trailing slash, or false with what's wrong.</summary>
    public static bool TryParse(string? typed, out Uri origin, out ServerAddressProblem problem,
        ServerAddressRules rules = ServerAddressRules.TrimToOrigin)
    {
        origin = null!;
        problem = ServerAddressProblem.None;
        var text = typed?.Trim() ?? "";
        if (text.Length == 0)
        {
            problem = ServerAddressProblem.Empty;
            return false;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || string.IsNullOrEmpty(uri.Host))
        {
            problem = ServerAddressProblem.NotWeb;
            return false;
        }

        if (uri.UserInfo.Length > 0)
        {
            problem = ServerAddressProblem.WithSignIn;
            return false;
        }

        if (rules == ServerAddressRules.RootOnly
            && (uri.AbsolutePath is not ("/" or "") || uri.Query.Length > 0 || uri.Fragment.Length > 0))
        {
            problem = ServerAddressProblem.NotRoot;
            return false;
        }

        origin = new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
        return true;
    }

    /// <summary>The origin, or null when the text isn't a usable address.</summary>
    public static Uri? Parse(string? typed, ServerAddressRules rules = ServerAddressRules.TrimToOrigin) =>
        TryParse(typed, out var origin, out _, rules) ? origin : null;

    /// <summary>Whether two addresses are the same server: scheme, host and port, ignoring case and any path.</summary>
    public static bool SameOrigin(Uri? a, Uri? b) =>
        a is not null && b is not null
        && Uri.Compare(a, b, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
}
