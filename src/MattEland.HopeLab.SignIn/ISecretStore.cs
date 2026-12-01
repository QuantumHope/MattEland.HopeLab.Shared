namespace MattEland.HopeLab.SignIn;

/// <summary>
/// Where an app keeps what must not sit in a plain settings file: the session cookie and Google's refresh token.
/// A desktop app encrypts it for the signed-in user; a test keeps it in memory. A store that cannot keep something
/// returns null on read, which the session treats as "sign in again", never as an error.
/// </summary>
public interface ISecretStore
{
    string? Read(string name);

    void Write(string name, string value);

    /// <summary>Removes what is kept under <paramref name="name"/>; nothing kept is not an error, but a removal that fails throws.</summary>
    void Delete(string name);
}

/// <summary>For tests, and for an app that keeps nothing between runs.</summary>
public sealed class MemorySecretStore : ISecretStore
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

    public string? Read(string name) => _values.GetValueOrDefault(name);

    public void Write(string name, string value) => _values[name] = value;

    public void Delete(string name) => _values.TryRemove(name, out _);
}
