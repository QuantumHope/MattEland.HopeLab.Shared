using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace MattEland.HopeLab.SignIn;

/// <summary>
/// A desktop app's secrets (the session cookie and Google's refresh token), one file per name in a
/// folder of the app's own, such as <c>~/.cora/secrets</c>.
///
/// On Windows each file is encrypted with DPAPI for the signed-in user, so another account on the
/// computer, or a copy of the folder, can't read it. The <c>entropy</c> is the app's own
/// DPAPI entropy: two apps with different entropy can't read each other's files, and an app keeps
/// reading what it wrote before only while its entropy stays the same. Elsewhere the files are
/// written readable by this user only (0600); macOS Keychain and the Linux secret service are left
/// for when an app ships there. A file that can't be read or decrypted reads as nothing, which the
/// app treats as "sign in again".
/// </summary>
public sealed class FileSecretStore : ISecretStore
{
    private readonly string _folder;
    private readonly IProtector _protector;

    public FileSecretStore(string folder, string entropy)
        : this(folder, OperatingSystem.IsWindows() ? new DpapiProtector(entropy) : new PlainProtector())
    {
    }

    internal FileSecretStore(string folder, IProtector protector)
    {
        _folder = folder;
        _protector = protector;
    }

    /// <summary>True when the files are encrypted, not only kept private by their permissions.</summary>
    public bool Encrypts => _protector.Encrypts;

    public string? Read(string name)
    {
        try
        {
            var path = PathFor(name);
            return File.Exists(path) ? Encoding.UTF8.GetString(_protector.Unprotect(File.ReadAllBytes(path))) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    public void Write(string name, string value)
    {
        Directory.CreateDirectory(_folder);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var path = PathFor(name);
        // A temp file of this write's own, so two writes at once never share one.
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            using (var stream = new FileStream(temp, options))
            {
                stream.Write(_protector.Protect(Encoding.UTF8.GetBytes(value)));
            }

            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }
    }

    /// <summary>
    /// Removes the file kept under <paramref name="name"/>; nothing kept is not an error. A file that is there and
    /// can't be removed throws (<see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>), so a
    /// sign-out can say the sign-in is still on this computer.
    /// </summary>
    public void Delete(string name)
    {
        try
        {
            File.Delete(PathFor(name));
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    /// <summary>A name such as <c>cookies:cora.tailnet.ts.net</c>, as a file name that doesn't say which server it is for.</summary>
    internal string PathFor(string name) =>
        Path.Combine(_folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..32].ToLowerInvariant());
}

internal interface IProtector
{
    bool Encrypts { get; }

    byte[] Protect(byte[] data);

    byte[] Unprotect(byte[] data);
}

[SupportedOSPlatform("windows")]
internal sealed class DpapiProtector(string entropy) : IProtector
{
    private readonly byte[] _entropy = Encoding.UTF8.GetBytes(entropy);

    public bool Encrypts => true;

    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, _entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, _entropy, DataProtectionScope.CurrentUser);
}

/// <summary>Leaves the bytes as they are; the file's permissions keep them to this user.</summary>
internal sealed class PlainProtector : IProtector
{
    public bool Encrypts => false;

    public byte[] Protect(byte[] data) => data;

    public byte[] Unprotect(byte[] data) => data;
}
