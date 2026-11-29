using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace MattEland.HopeLab.Common;

/// <summary>
/// An app's small settings file: one JSON object whose top-level keys are the settings, such as
/// <c>~/.myapp/desktop.json</c>. Each write merges the keys it changes and keeps every other key, so two windows, or
/// two parts of one app, never wipe each other's settings. Writes are atomic and, within a process, one at a time. A
/// missing or unreadable file reads as no settings, and nothing here throws for a disk problem: a write says what went
/// wrong in a sentence instead, because a setting that can't be kept matters less than the app carrying on.
/// </summary>
/// <remarks>Typed values take a <see cref="JsonTypeInfo{T}"/> from the app's source-generated context, so this stays
/// safe to trim and to compile ahead of time.</remarks>
public sealed class SettingsFile
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static readonly ConcurrentDictionary<string, object> Locks =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private readonly object _lock;

    public SettingsFile(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        _lock = Locks.GetOrAdd(Path, _ => new object());
    }

    /// <summary>The file's full path.</summary>
    public string Path { get; }

    /// <summary>
    /// The settings file in a folder under the user's home: <c>ForApp(".myapp", "desktop.json")</c> is
    /// <c>~/.myapp/desktop.json</c>.
    /// </summary>
    public static SettingsFile ForApp(string homeFolder, string fileName = "desktop.json") =>
        new(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), homeFolder, fileName));

    /// <summary>The whole file as it is now; empty when it is missing or can't be read.</summary>
    public JsonObject Read()
    {
        lock (_lock)
        {
            return ReadUnlocked(out _);
        }
    }

    /// <summary>A string setting, or null when it is missing or isn't a string.</summary>
    public string? GetString(string key) =>
        Read()[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>A true-or-false setting, or <paramref name="fallback"/> when it is missing or isn't one.</summary>
    public bool GetBool(string key, bool fallback = false) =>
        Read()[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;

    /// <summary>A setting of any shape, or default when it is missing or doesn't read as <typeparamref name="T"/>.</summary>
    public T? Get<T>(string key, JsonTypeInfo<T> type)
    {
        var node = Read()[key];
        if (node is null) return default;
        try
        {
            return node.Deserialize(type);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException or FormatException)
        {
            return default;
        }
    }

    /// <summary>Sets one string setting; null removes it. Returns why it couldn't be kept, or null.</summary>
    public string? SetString(string key, string? value) => Write(o => o[key] = value is null ? null : JsonValue.Create(value));

    /// <summary>Sets one true-or-false setting. Returns why it couldn't be kept, or null.</summary>
    public string? SetBool(string key, bool value) => Write(o => o[key] = JsonValue.Create(value));

    /// <summary>Sets one setting of any shape. Returns why it couldn't be kept, or null.</summary>
    public string? Set<T>(string key, T value, JsonTypeInfo<T> type) => Write(o => o[key] = JsonSerializer.SerializeToNode(value, type));

    /// <summary>
    /// Changes several settings in one write: <paramref name="change"/> gets the file as it is on disk now and edits it.
    /// A key set to null is removed. Returns why it couldn't be kept, in words for the person, or null.
    /// </summary>
    public string? Write(Action<JsonObject> change)
    {
        lock (_lock)
        {
            var doc = ReadUnlocked(out var unreadable);
            if (unreadable is not null)
            {
                // The file is there but couldn't be read just now (another program has it locked). Writing would
                // replace every other setting in it with only this one, so this change waits for next time.
                return Problem(unreadable);
            }

            change(doc);
            foreach (var key in doc.Where(p => p.Value is null).Select(p => p.Key).ToList())
            {
                doc.Remove(key);
            }

            try
            {
                AtomicFile.WriteAllText(Path, doc.ToJsonString(Indented));
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Problem(e);
            }
        }
    }

    private static string Problem(Exception e) =>
        $"This setting works for now but couldn't be saved for next time: {e.Message}";

    /// <summary>
    /// The file's settings: empty when it is missing or isn't a JSON object (it is then safe to write over), and empty
    /// with <paramref name="unreadable"/> set when it exists but couldn't be read.
    /// </summary>
    private JsonObject ReadUnlocked(out Exception? unreadable)
    {
        unreadable = null;
        try
        {
            return File.Exists(Path) && JsonNode.Parse(File.ReadAllText(Path)) is JsonObject o ? o : new JsonObject();
        }
        catch (JsonException)
        {
            return new JsonObject();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            unreadable = e;
            return new JsonObject();
        }
    }
}
