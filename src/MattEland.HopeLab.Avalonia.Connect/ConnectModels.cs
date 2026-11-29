using MattEland.HopeLab.Common;

namespace MattEland.HopeLab.Avalonia.Connect;

/// <summary>Which part of the connect flow is on screen.</summary>
public enum ConnectScreen
{
    /// <summary>Checking the saved address at start-up.</summary>
    Starting,

    /// <summary>First start, an address that didn't work, or Change server.</summary>
    Connect,

    /// <summary>The server answered and wants the person to sign in; the app draws this screen.</summary>
    SignIn,

    /// <summary>The saved server couldn't be reached at start-up, for apps that offer to try again.</summary>
    Offline,

    /// <summary>Connected: the app's own screens.</summary>
    Main,
}

/// <summary>A server offered on the connect screen so it needn't be typed. The app supplies these from its own config.</summary>
/// <param name="Name">What the choice is called: "Everyday", "Development".</param>
/// <param name="Origin">The server's address.</param>
/// <param name="Description">One line under the name, or null.</param>
public sealed record ServerPreset(string Name, Uri Origin, string? Description = null)
{
    public bool HasDescription => Description is not null;
}

/// <summary>What the connect screens say and offer. Only <see cref="ServerName"/> is needed.</summary>
public sealed class ConnectOptions
{
    /// <summary>What the server is called in sentences: "PainLens", "CORA".</summary>
    public required string ServerName { get; init; }

    /// <summary>The app's name on the starting and connect screens; <see cref="ServerName"/> unless set.</summary>
    public string? ProductName { get; init; }

    /// <summary>The mark beside the name (a glyph such as ◉), or null for none.</summary>
    public string? Mark { get; init; }

    /// <summary>An address to show as the example and placeholder: "painlens.your-tailnet.ts.net".</summary>
    public string Example { get; init; } = "server.your-tailnet.ts.net";

    /// <summary>The paragraph under the connect screen's title, or null for a plain one.</summary>
    public string? Intro { get; init; }

    /// <summary>Servers to pick from instead of typing. With any here, the screen adds "Another server" for typing one.</summary>
    public IReadOnlyList<ServerPreset> Presets { get; init; } = [];

    /// <summary>Whether a pasted link keeps only its origin (the default) or must be the server's root exactly.</summary>
    public ServerAddressRules AddressRules { get; init; } = ServerAddressRules.TrimToOrigin;

    /// <summary>
    /// Whether a saved server that can't be reached at start-up shows the Offline screen, with Try again, rather than
    /// the connect screen. Right for an app whose server is usually there and sometimes asleep.
    /// </summary>
    public bool OffersOffline { get; init; }

    internal string Product => ProductName ?? ServerName;
}

/// <summary>Where the app keeps the server's address between runs. An app's settings class implements this.</summary>
public interface IServerAddressStore
{
    string? ServerAddress { get; set; }

    /// <summary>Writes the settings. Returns why it couldn't, in words for the person, or null.</summary>
    string? Save();
}

/// <summary>How opening a server went.</summary>
public enum OpenOutcome
{
    /// <summary>The server answered and the app is ready: show the main screens.</summary>
    Opened,

    /// <summary>The server answered but wants the person signed in: show the app's sign-in screen.</summary>
    NeedsSignIn,

    /// <summary>Nothing answered at that address (asleep, off the network, a typo).</summary>
    Unreachable,

    /// <summary>Something answered but it isn't a server this app can use, or it said no.</summary>
    Refused,
}

/// <summary>What the app's opener found. Use the static helpers.</summary>
public sealed record OpenResult<TSession>(OpenOutcome Outcome, TSession? Session, string? Message)
{
    /// <summary>Connected. <paramref name="notice"/> is something to tell the person on arrival, or null.</summary>
    public static OpenResult<TSession> Opened(TSession session, string? notice = null) => new(OpenOutcome.Opened, session, notice);

    /// <summary>
    /// The server wants a sign-in. <paramref name="session"/> is whatever the app's sign-in screen needs to carry on
    /// (a half-made session), and <paramref name="problem"/> why, if this follows a sign-in that didn't work.
    /// </summary>
    public static OpenResult<TSession> NeedsSignIn(TSession? session = default, string? problem = null) =>
        new(OpenOutcome.NeedsSignIn, session, problem);

    public static OpenResult<TSession> Unreachable(string message) => new(OpenOutcome.Unreachable, default, message);

    public static OpenResult<TSession> Refused(string message) => new(OpenOutcome.Refused, default, message);
}

/// <summary>The app's half of the flow: try a server, and say how it went. Exceptions are caught and shown.</summary>
public interface IServerOpener<TSession>
{
    Task<OpenResult<TSession>> OpenAsync(Uri origin, CancellationToken cancellationToken);
}
