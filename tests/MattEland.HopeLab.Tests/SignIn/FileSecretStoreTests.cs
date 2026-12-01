using MattEland.HopeLab.SignIn;

namespace MattEland.HopeLab.Tests.SignIn;

/// <summary>The desktop secret store: what is written comes back to this user, and nothing about it names the server.</summary>
public sealed class FileSecretStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"hopelab-secrets-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void SecretsComeBackAndGoAway()
    {
        var store = new FileSecretStore(_folder, "Example secrets");

        store.Write("cookies:https://example.test", "session-1");
        Assert.Equal("session-1", store.Read("cookies:https://example.test"));
        Assert.Null(store.Read("cookies:https://other.example.test"));

        store.Delete("cookies:https://example.test");
        Assert.Null(store.Read("cookies:https://example.test"));
    }

    [Fact]
    public void RemovingWhatWasNeverKeptIsFine()
    {
        var store = new FileSecretStore(_folder, "Example secrets");

        store.Delete("cookies:https://example.test");
    }

    [Fact]
    public void ASecretThatCantBeRemovedSaysSo()
    {
        var store = new FileSecretStore(_folder, "Example secrets");
        // Something that isn't a file where the secret is kept: File.Delete refuses it on every platform.
        Directory.CreateDirectory(store.PathFor("cookies:https://example.test"));

        var failure = Record.Exception(() => store.Delete("cookies:https://example.test"));

        Assert.True(failure is IOException or UnauthorizedAccessException, failure?.GetType().Name ?? "nothing thrown");
    }

    [Fact]
    public void ASecretsFileNameDoesNotSayWhichServerItIsFor()
    {
        var store = new FileSecretStore(_folder, "Example secrets");
        store.Write("cookies:https://example.test", "session-1");

        var name = Path.GetFileName(Directory.GetFiles(_folder).Single());
        Assert.DoesNotContain("example", name);
        Assert.Matches("^[0-9a-f]{32}$", name);
    }

    [Fact]
    public void AFileThatCantBeReadReadsAsNothing()
    {
        var store = new FileSecretStore(_folder, "Example secrets");
        store.Write("cookies:https://example.test", "session-1");
        File.WriteAllBytes(Directory.GetFiles(_folder).Single(), [0xff, 0xfe, 0x00]);

        // Outside Windows the bytes are read as they are; on Windows they fail to decrypt. Either way nothing throws.
        _ = store.Read("cookies:https://example.test");
    }

    [Fact]
    public void OutsideWindowsOnlyThisUserCanReadTheSecrets()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.True(new FileSecretStore(_folder, "Example secrets").Encrypts);
            return;
        }

        var store = new FileSecretStore(_folder, "Example secrets");
        store.Write("google-refresh:https://example.test", "refresh-1");

        Assert.False(store.Encrypts);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Directory.GetFiles(_folder).Single()));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_folder));
    }
}
