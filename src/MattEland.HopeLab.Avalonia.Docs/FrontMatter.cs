namespace MattEland.HopeLab.Avalonia.Docs;

/// <summary>
/// The YAML front matter at the top of a Markdown file, read as plain keys: <c>key: value</c>, quoted strings,
/// inline lists (<c>[a, b]</c>) and block lists (<c>- a</c>). That is all the lab's docs use (CORA's, PainLens's and
/// Tableside's ADRs), so there is no YAML library: anything else (nesting, anchors, multi-line strings) is kept as the
/// raw text after the colon, and a file whose front matter doesn't close is read as having none.
/// </summary>
public sealed class FrontMatter
{
    public static readonly FrontMatter Empty = new(new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));

    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _fields;

    private FrontMatter(IReadOnlyDictionary<string, IReadOnlyList<string>> fields) => _fields = fields;

    /// <summary>Every key, in no particular order.</summary>
    public IEnumerable<string> Keys => _fields.Keys;

    public bool IsEmpty => _fields.Count == 0;

    /// <summary>A scalar field, or the first item of a list; null when absent or blank.</summary>
    public string? Text(string key) =>
        _fields.TryGetValue(key, out var v) && v.Count > 0 && !string.IsNullOrWhiteSpace(v[0]) ? v[0] : null;

    /// <summary>A list field (or a scalar as a list of one); empty when absent.</summary>
    public IReadOnlyList<string> List(string key) =>
        _fields.TryGetValue(key, out var v) ? v.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() : [];

    /// <summary>
    /// Splits <paramref name="text"/> into its front matter and the Markdown after it. Line endings are normalised
    /// to <c>\n</c> in the body.
    /// </summary>
    public static (FrontMatter Fields, string Body) Split(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.StartsWith('﻿'))
        {
            text = text[1..];
        }

        if (!text.StartsWith("---\n", StringComparison.Ordinal))
        {
            return (Empty, text);
        }

        var lines = text.Split('\n');
        var close = -1;
        for (var i = 1; i < lines.Length && i < 400; i++)
        {
            if (lines[i].TrimEnd() is "---" or "...")
            {
                close = i;
                break;
            }
        }

        if (close < 0)
        {
            return (Empty, text);
        }

        var fields = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        List<string>? list = null;
        for (var i = 1; i < close; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith('#') || string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("- ", StringComparison.Ordinal) && list is not null)
            {
                list.Add(Unquote(StripComment(trimmed[2..].Trim())));
                continue;
            }

            if (char.IsWhiteSpace(line[0]))
            {
                continue; // nested YAML this reader doesn't need
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var key = line[..colon].Trim();
            var value = StripComment(line[(colon + 1)..].Trim());
            if (value.Length == 0)
            {
                // A block list may follow: "tags:" then "- a" lines.
                list = [];
                fields[key] = list;
                continue;
            }

            list = null;
            fields[key] = value.StartsWith('[') && value.EndsWith(']') ? InlineList(value[1..^1]) : [Unquote(value)];
        }

        var body = string.Join('\n', lines.Skip(close + 1));
        return (new FrontMatter(fields), body);
    }

    private static List<string> InlineList(string inner)
    {
        var items = new List<string>();
        var current = new System.Text.StringBuilder();
        char? quote = null;
        foreach (var c in inner)
        {
            if (quote is not null)
            {
                if (c == quote)
                {
                    quote = null;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == ',')
            {
                items.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.ToString().Trim() is { Length: > 0 } last)
        {
            items.Add(last);
        }

        return items.Where(s => s.Length > 0).ToList();
    }

    /// <summary>
    /// Drops a trailing <c># comment</c>. A <c>#</c> inside quotes, or with no space before it (<c>C#</c>), is text.
    /// </summary>
    private static string StripComment(string value)
    {
        char? quote = null;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (quote is not null)
            {
                if (c == quote)
                {
                    quote = null;
                }
            }
            else if (c is '"' or '\'' && (i == 0 || value[i - 1] is ' ' or '[' or ','))
            {
                quote = c;
            }
            else if (c == '#' && i > 0 && char.IsWhiteSpace(value[i - 1]))
            {
                return value[..i].TrimEnd();
            }
        }

        return value;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            return value[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
        }

        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
        {
            return value[1..^1].Replace("''", "'");
        }

        return value;
    }
}
