using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MattEland.HopeLab.Common;

namespace MattEland.HopeLab.Tests;

public sealed record WindowBounds(int X, int Y, int Width, int Height);

[JsonSerializable(typeof(WindowBounds))]
internal sealed partial class SettingsTestJson : JsonSerializerContext;

public sealed class SettingsFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("hopelab-settings-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathOf(string name = "desktop.json") => Path.Combine(_dir, ".app", name);

    [Fact]
    public void A_missing_file_reads_as_no_settings()
    {
        var file = new SettingsFile(PathOf());
        Assert.Null(file.GetString("theme"));
        Assert.True(file.GetBool("tray", fallback: true));
        Assert.Null(file.Get("bounds", SettingsTestJson.Default.WindowBounds));
        Assert.Empty(file.Read());
    }

    [Fact]
    public void A_write_keeps_the_keys_it_does_not_touch()
    {
        var file = new SettingsFile(PathOf());
        Assert.Null(file.SetString("theme", "dark"));
        Assert.Null(file.SetBool("tray", true));
        Assert.Null(file.Set("bounds", new WindowBounds(1, 2, 800, 600), SettingsTestJson.Default.WindowBounds));

        // Another instance over the same file, as a second window would have.
        var other = new SettingsFile(PathOf());
        Assert.Null(other.SetString("theme", "light"));

        Assert.Equal("light", file.GetString("theme"));
        Assert.True(file.GetBool("tray"));
        Assert.Equal(new WindowBounds(1, 2, 800, 600), file.Get("bounds", SettingsTestJson.Default.WindowBounds));
    }

    [Fact]
    public void Null_removes_a_setting()
    {
        var file = new SettingsFile(PathOf());
        file.SetString("server", "https://example.test/");
        file.SetString("server", null);
        Assert.False(file.Read().ContainsKey("server"));
    }

    [Fact]
    public void Keys_it_does_not_know_survive_from_older_or_newer_versions()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf())!);
        File.WriteAllText(PathOf(), """{ "future": { "nested": [1, 2] }, "theme": "dark" }""");
        var file = new SettingsFile(PathOf());
        file.Write(o => o["theme"] = "light");
        var doc = JsonNode.Parse(File.ReadAllText(PathOf()))!.AsObject();
        Assert.Equal("light", (string?)doc["theme"]);
        Assert.Equal(2, doc["future"]!["nested"]!.AsArray().Count);
    }

    [Fact]
    public void A_broken_file_reads_as_empty_and_a_write_starts_it_again()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf())!);
        File.WriteAllText(PathOf(), "{ not json");
        var file = new SettingsFile(PathOf());
        Assert.Null(file.GetString("theme"));
        Assert.Null(file.SetString("theme", "dark"));
        Assert.Equal("dark", new SettingsFile(PathOf()).GetString("theme"));
    }

    [Fact]
    public void A_value_of_the_wrong_shape_reads_as_missing()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf())!);
        File.WriteAllText(PathOf(), """{ "theme": 3, "tray": "yes", "bounds": "wide" }""");
        var file = new SettingsFile(PathOf());
        Assert.Null(file.GetString("theme"));
        Assert.False(file.GetBool("tray"));
        Assert.Null(file.Get("bounds", SettingsTestJson.Default.WindowBounds));
    }

    [Fact]
    public void A_write_that_fails_says_why_instead_of_throwing()
    {
        // A folder where the file should be makes the final move fail on every OS.
        Directory.CreateDirectory(PathOf());
        var problem = new SettingsFile(PathOf()).SetString("theme", "dark");
        Assert.NotNull(problem);
        Assert.StartsWith("This setting works for now but couldn't be saved for next time", problem);
    }

    [Fact]
    public void Writes_from_many_threads_all_land()
    {
        var file = new SettingsFile(PathOf());
        Parallel.For(0, 40, i => Assert.Null(new SettingsFile(PathOf()).SetString("k" + i, i.ToString())));
        var doc = file.Read();
        Assert.Equal(40, doc.Count);
    }

    [Fact]
    public void For_app_is_a_folder_under_home()
    {
        var file = SettingsFile.ForApp(".myapp");
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".myapp", "desktop.json"), file.Path);
    }

    [Fact]
    public void A_file_that_cannot_be_read_just_now_is_left_alone()
    {
        var file = new SettingsFile(PathOf());
        Assert.Null(file.SetString("serverAddress", "https://home.example.test/"));

        string? problem;
        using (new FileStream(file.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            problem = file.SetString("theme", "dark");
        }

        Assert.NotNull(problem);
        Assert.Equal("https://home.example.test/", file.GetString("serverAddress"));
        Assert.Null(file.GetString("theme"));
    }

    [Fact]
    public void Saving_keeps_a_file_kept_to_its_user()
    {
        if (OperatingSystem.IsWindows()) return;
        var file = new SettingsFile(PathOf());
        file.SetString("theme", "dark");
        AtomicFile.RestrictToUser(file.Path);

        file.SetString("theme", "light");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file.Path));
    }
}
