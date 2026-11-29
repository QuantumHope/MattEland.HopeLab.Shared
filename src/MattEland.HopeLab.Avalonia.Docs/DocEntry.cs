namespace MattEland.HopeLab.Avalonia.Docs;

/// <summary>One Markdown file in a repo, as the doc list shows it.</summary>
/// <param name="RelativePath">The path from the repo's root, with <c>/</c> separators (<c>docs/adr/ADR-001-x.md</c>).</param>
/// <param name="Title">The front matter's <c>title</c>, else the first <c># heading</c>, else the file name.</param>
/// <param name="Folder">The folder it is in, from the root (<c>docs/adr</c>), or empty for the root.</param>
/// <param name="Adr">The ADR fields when the front matter has an <c>id</c> and a <c>status</c>, else null.</param>
/// <param name="Length">The file's size in bytes.</param>
public sealed record DocEntry(string RelativePath, string Title, string Folder, AdrInfo? Adr, long Length)
{
    /// <summary>The file name, without its folder.</summary>
    public string FileName => RelativePath[(RelativePath.LastIndexOf('/') + 1)..];

    /// <summary>What the list shows: an ADR's id before its title, so the ids line up.</summary>
    public string ListTitle => Adr is { } a ? $"{a.Id}  {Title}" : Title;
}

/// <summary>
/// An Architecture Decision Record's front matter, as CORA, PainLens and Tableside write it: <c>id</c>,
/// <c>title</c>, <c>status</c>, <c>date</c>, the ADRs it <c>supersedes</c>, <c>amends</c> or is <c>related</c> to and
/// the ones that did the same to it, its <c>tags</c> and a one-line <c>summary</c>.
/// </summary>
public sealed record AdrInfo(
    string Id,
    string Status,
    string? Date,
    string? Summary,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Supersedes,
    IReadOnlyList<string> SupersededBy,
    IReadOnlyList<string> Amends,
    IReadOnlyList<string> AmendedBy,
    IReadOnlyList<string> Related)
{
    /// <summary>The ADR fields, or null when the front matter isn't an ADR's (no id or no status).</summary>
    public static AdrInfo? From(FrontMatter fm)
    {
        if (fm.Text("id") is not { } id || fm.Text("status") is not { } status)
        {
            return null;
        }

        return new AdrInfo(id.Trim(), status.Trim(), fm.Text("date"), fm.Text("summary"), fm.List("tags"),
            fm.List("supersedes"), fm.List("superseded_by"), fm.List("amends"), fm.List("amended_by"), fm.List("related"));
    }

    /// <summary>The status as the list and header show it: <c>Accepted</c>, or <c>Superseded by ADR-092</c>.</summary>
    public string StatusText
    {
        get
        {
            var s = Status.Length == 0 ? Status : char.ToUpperInvariant(Status[0]) + Status[1..];
            return SupersededBy.Count > 0 && Status.Equals("superseded", StringComparison.OrdinalIgnoreCase)
                ? $"{s} by {string.Join(", ", SupersededBy)}"
                : s;
        }
    }

    /// <summary>The tone a status reads in: accepted is good, proposed waits, superseded and the rest are quiet.</summary>
    public AdrTone Tone => Status.ToLowerInvariant() switch
    {
        "accepted" => AdrTone.Accepted,
        "proposed" or "draft" => AdrTone.Proposed,
        "rejected" => AdrTone.Rejected,
        _ => AdrTone.Retired,
    };

    /// <summary>Every link to another ADR, labelled the way the header shows it.</summary>
    public IEnumerable<(string Label, string Id)> Relations()
    {
        foreach (var id in Supersedes) yield return ("Supersedes", id);
        foreach (var id in SupersededBy) yield return ("Superseded by", id);
        foreach (var id in Amends) yield return ("Amends", id);
        foreach (var id in AmendedBy) yield return ("Amended by", id);
        foreach (var id in Related) yield return ("Related", id);
    }
}

public enum AdrTone
{
    Accepted,
    Proposed,
    Rejected,
    Retired,
}
