namespace MattEland.HopeLab.Avalonia.Docs;

/// <summary>What a scan of a repo leaves out and how far it goes.</summary>
public sealed record DocScanOptions
{
    /// <summary>Folders never read, by name at any depth (dot-folders such as <c>.git</c> are always skipped).</summary>
    public IReadOnlySet<string> SkipFolderNames { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bin", "obj", "dist", "out", "target", "packages", "coverage", "vendor", "artifacts", "TestResults",
    };

    /// <summary>
    /// Folders left out by their path from the root (with <c>/</c>), such as the other projects' clones inside the
    /// lab's own folder, which have docs of their own.
    /// </summary>
    public IReadOnlyCollection<string> SkipPaths { get; init; } = [];

    /// <summary>
    /// Leaves out every folder below the root that holds its own <c>.git</c> (another clone, a worktree or a
    /// submodule): its docs belong to that repo, so a link there counts as leading outside, like <see cref="SkipPaths"/>.
    /// </summary>
    public bool SkipNestedRepos { get; init; }

    public int MaxFiles { get; init; } = 3000;

    public int MaxDepth { get; init; } = 10;

    /// <summary>A file bigger than this is listed but not read: its page says it is too big.</summary>
    public long MaxFileBytes { get; init; } = 2 * 1024 * 1024;
}

/// <summary>One doc opened: its front matter, the Markdown to show, and why it couldn't be read, if it couldn't.</summary>
public sealed record DocPage(DocEntry Entry, FrontMatter FrontMatter, string Markdown, string? Problem);

/// <summary>Where a link in a doc leads.</summary>
public abstract record DocLinkTarget
{
    /// <summary>Another doc in this repo (or the same one), with the <c>#anchor</c> if there was one.</summary>
    public sealed record Doc(DocEntry Entry, string? Anchor) : DocLinkTarget;

    /// <summary>A heading in the doc that holds the link.</summary>
    public sealed record SameDoc(string Anchor) : DocLinkTarget;

    /// <summary>An http or https address, for the host to open in a browser.</summary>
    public sealed record Web(Uri Uri) : DocLinkTarget;

    /// <summary>A file in this repo that isn't a doc (code, a picture), by its path from the root.</summary>
    public sealed record RepoFile(string RelativePath) : DocLinkTarget;

    /// <summary>A path outside this repo's folder: the host may know it (another repo in the lab) or refuse it.</summary>
    public sealed record Outside(string FullPath, string? Anchor) : DocLinkTarget;

    /// <summary>A link that goes nowhere this reader will follow, and why.</summary>
    public sealed record Refused(string Reason) : DocLinkTarget;
}

/// <summary>One doc a search found: where the words are, and a line around the first place.</summary>
public sealed record DocSearchHit(DocEntry Entry, bool InTitle, int Count, string? Snippet);

/// <summary>
/// The Markdown docs under one folder (a repo or a worktree). Reading only ever reads: it never writes, never follows
/// a folder link, and never reads a file outside the root, because a branch's docs may come from someone else.
/// </summary>
public sealed class DocLibrary
{
    private readonly Dictionary<string, DocEntry> _byPath;
    private readonly Dictionary<string, DocEntry> _byAdrId;
    private readonly Dictionary<string, (DateTime Written, long Length, string Text)> _textCache = new(StringComparer.Ordinal);
    private long _cachedChars;

    /// <summary>How much text the cache holds before it starts again, so one search can't hold every doc forever.</summary>
    private const long MaxCachedChars = 16 * 1024 * 1024;
    private readonly DocScanOptions _options;

    private DocLibrary(string root, IReadOnlyList<DocEntry> entries, bool truncated, DocScanOptions options)
    {
        Root = root;
        Entries = entries;
        Truncated = truncated;
        _options = options;
        // Case-insensitive so a link written as "Docs/A.md" finds "docs/a.md". Two files that differ only in case (a
        // Linux checkout can hold both) keep the first, rather than failing the whole library.
        _byPath = new Dictionary<string, DocEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            _byPath.TryAdd(e.RelativePath, e);
        }

        _byAdrId = new Dictionary<string, DocEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries.Where(e => e.Adr is not null))
        {
            _byAdrId.TryAdd(e.Adr!.Id, e);
        }
    }

    /// <summary>The folder read, as a full path.</summary>
    public string Root { get; }

    /// <summary>
    /// Every doc, in reading order: the root's README first, then the root's other files, then each folder's
    /// README and files, folders by path and ADRs by id.
    /// </summary>
    public IReadOnlyList<DocEntry> Entries { get; }

    /// <summary>True when the scan stopped at <see cref="DocScanOptions.MaxFiles"/>.</summary>
    public bool Truncated { get; }

    /// <summary>An empty library, for a folder that isn't there.</summary>
    public static DocLibrary Empty(string root) => new(Path.GetFullPath(root), [], false, new DocScanOptions());

    /// <summary>Reads the titles and ADR fields of every Markdown file under <paramref name="root"/>.</summary>
    public static DocLibrary Scan(string root, DocScanOptions? options = null)
    {
        options ??= new DocScanOptions();
        root = Path.GetFullPath(root);
        if (!Directory.Exists(root))
        {
            return new DocLibrary(root, [], false, options);
        }

        var skipPaths = options.SkipPaths.Select(p => p.Replace('\\', '/').Trim('/')).Where(p => p.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var entries = new List<DocEntry>();
        var truncated = false;
        var pending = new Stack<(string Dir, int Depth)>();
        pending.Push((root, 0));
        while (pending.Count > 0 && !truncated)
        {
            var (dir, depth) = pending.Pop();
            string[] files, dirs;
            try
            {
                files = Directory.GetFiles(dir, "*.md");
                dirs = Directory.GetDirectories(dir);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                if (entries.Count >= options.MaxFiles)
                {
                    truncated = true;
                    break;
                }

                var info = new FileInfo(file);
                if (info.LinkTarget is not null && !Inside(root, ResolveLink(info)))
                {
                    continue; // a link out of the repo: never read it
                }

                var rel = Relative(root, file);
                entries.Add(Describe(rel, file, info.Length, options));
            }

            if (depth >= options.MaxDepth)
            {
                continue;
            }

            foreach (var sub in dirs.OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(sub);
                if (name.StartsWith('.') || options.SkipFolderNames.Contains(name) || skipPaths.Contains(Relative(root, sub)))
                {
                    continue;
                }

                if (new DirectoryInfo(sub).LinkTarget is not null)
                {
                    continue; // folder links could lead anywhere, or round in a circle
                }

                if (options.SkipNestedRepos && IsRepo(sub))
                {
                    continue; // another repo's docs, read on its own
                }

                pending.Push((sub, depth + 1));
            }
        }

        return new DocLibrary(root, Order(entries), truncated, options);
    }

    /// <summary>The doc at a path from the root, or null.</summary>
    public DocEntry? Find(string relativePath) =>
        _byPath.GetValueOrDefault(relativePath.Replace('\\', '/').TrimStart('/'));

    /// <summary>The ADR with this id (<c>ADR-092</c>), or null.</summary>
    public DocEntry? FindAdr(string id) => _byAdrId.GetValueOrDefault(id.Trim());

    /// <summary>The doc to open first: the root README, else the first doc.</summary>
    public DocEntry? Home => Find("README.md") ?? Entries.FirstOrDefault();

    /// <summary>Reads a doc. Never throws for a file that has gone or can't be read: the page says why instead.</summary>
    public DocPage Read(DocEntry entry)
    {
        try
        {
            if (ReadText(entry) is not { } text)
            {
                var size = new FileInfo(FullPath(entry)).Length;
                return new DocPage(entry, FrontMatter.Empty, "",
                    $"{entry.FileName} is {size / 1048576.0:0.0} MB, over the {_options.MaxFileBytes / 1048576.0:0.#} MB this reader shows.");
            }

            var (fm, body) = FrontMatter.Split(text);
            return new DocPage(entry, fm, body, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new DocPage(entry, FrontMatter.Empty, "", $"Couldn't read {entry.RelativePath}: {e.Message}");
        }
    }

    /// <summary>The full path of a doc.</summary>
    public string FullPath(DocEntry entry) => Path.GetFullPath(Path.Combine(Root, entry.RelativePath));

    /// <summary>
    /// Works out where a link in <paramref name="from"/> leads. Relative paths are read from the doc's own folder,
    /// and paths starting with <c>/</c> from the root, the way GitHub reads them. Only http and https leave the app.
    /// </summary>
    public DocLinkTarget Resolve(DocEntry? from, string href)
    {
        href = href.Trim();
        if (href.Length == 0)
        {
            return new DocLinkTarget.Refused("The link is empty.");
        }

        if (href.StartsWith('#'))
        {
            return new DocLinkTarget.SameDoc(Uri.UnescapeDataString(href[1..]));
        }

        // Only text that starts with a scheme ("https:", "file:") is an address. On Linux and macOS a bare "/docs/x.md"
        // also parses as an absolute file URI, but in a doc it means the repo's root, the way GitHub reads it.
        if (HasScheme(href) && Uri.TryCreate(href, UriKind.Absolute, out var abs) && abs.Scheme.Length > 1)
        {
            if (abs.Scheme is "http" or "https")
            {
                return new DocLinkTarget.Web(abs);
            }

            if (abs.IsFile)
            {
                return Local(abs.LocalPath, abs.Fragment.Length > 1 ? Uri.UnescapeDataString(abs.Fragment[1..]) : null);
            }

            return new DocLinkTarget.Refused($"A {abs.Scheme}: link isn't opened from here.");
        }

        var hash = href.IndexOf('#');
        var anchor = hash >= 0 ? Uri.UnescapeDataString(href[(hash + 1)..]) : null;
        var pathPart = hash >= 0 ? href[..hash] : href;
        var query = pathPart.IndexOf('?');
        if (query >= 0)
        {
            pathPart = pathPart[..query];
        }

        pathPart = Uri.UnescapeDataString(pathPart).Replace('\\', '/');
        if (pathPart.Length == 0)
        {
            return anchor is null ? new DocLinkTarget.Refused("The link is empty.") : new DocLinkTarget.SameDoc(anchor);
        }

        var baseDir = pathPart.StartsWith('/') || from is null
            ? Root
            : Path.Combine(Root, from.Folder.Replace('/', Path.DirectorySeparatorChar));
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(baseDir, pathPart.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new DocLinkTarget.Refused("The link's path isn't one this reader can follow.");
        }

        return Local(full, anchor);
    }

    private static bool HasScheme(string href)
    {
        var colon = href.IndexOf(':');
        return colon > 1 && char.IsAsciiLetter(href[0])
            && href[..colon].All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.');
    }

    private DocLinkTarget Local(string full, string? anchor)
    {
        full = Path.GetFullPath(full);
        if (!Inside(Root, full) || IsSkipped(full))
        {
            return new DocLinkTarget.Outside(full, anchor);
        }

        if (Directory.Exists(full))
        {
            var readme = Find(Relative(Root, Path.Combine(full, "README.md")));
            return readme is not null
                ? new DocLinkTarget.Doc(readme, anchor)
                : new DocLinkTarget.RepoFile(Relative(Root, full));
        }

        var rel = Relative(Root, full);
        if (Find(rel) is { } entry)
        {
            return new DocLinkTarget.Doc(entry, anchor);
        }

        return File.Exists(full)
            ? new DocLinkTarget.RepoFile(rel)
            : new DocLinkTarget.Refused($"{rel} isn't in this folder.");
    }

    /// <summary>
    /// True for a place under a folder the scan was told to leave out (<see cref="DocScanOptions.SkipPaths"/>): it
    /// belongs to something else, so a link there counts as leading outside.
    /// </summary>
    private bool IsSkipped(string full)
    {
        if (_options.SkipPaths.Select(p => p.Replace('\\', '/').Trim('/')).Where(p => p.Length > 0)
            .Any(p => Inside(Path.GetFullPath(Path.Combine(Root, p.Replace('/', Path.DirectorySeparatorChar))), full)))
        {
            return true;
        }

        if (!_options.SkipNestedRepos)
        {
            return false;
        }

        // Any folder between the root and the place that is a repo of its own.
        var dir = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
        while (dir is not null && Inside(Root, dir) && !SameFolder(dir, Root))
        {
            if (IsRepo(dir))
            {
                return true;
            }

            dir = Path.GetDirectoryName(dir);
        }

        return false;
    }

    private static bool IsRepo(string folder)
    {
        var git = Path.Combine(folder, ".git");
        return Directory.Exists(git) || File.Exists(git);
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// Finds docs whose title or text holds <paramref name="query"/> (ignoring case): title matches first, then the
    /// most mentions. Reads each doc once and keeps its text, so the second search is quick.
    /// </summary>
    public IReadOnlyList<DocSearchHit> Search(string query, int max = 60, CancellationToken cancel = default)
    {
        query = query.Trim();
        if (query.Length == 0)
        {
            return [];
        }

        var hits = new List<DocSearchHit>();
        foreach (var entry in Entries)
        {
            cancel.ThrowIfCancellationRequested();
            var inTitle = entry.ListTitle.Contains(query, StringComparison.OrdinalIgnoreCase)
                || entry.RelativePath.Contains(query, StringComparison.OrdinalIgnoreCase);
            string text;
            try
            {
                text = ReadText(entry) ?? "";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                text = "";
            }

            var (count, first) = Count(text, query);
            if (inTitle || count > 0)
            {
                hits.Add(new DocSearchHit(entry, inTitle, count, first >= 0 ? Snippet(text, first, query.Length) : null));
            }
        }

        return hits.OrderByDescending(h => h.InTitle).ThenByDescending(h => h.Count).Take(max).ToList();
    }

    /// <summary>
    /// A doc's text as it is on disk now, or null when it has grown past <see cref="DocScanOptions.MaxFileBytes"/>.
    /// The text is kept while the file's write time and size stay the same, so an edit shows the next time it opens.
    /// </summary>
    private string? ReadText(DocEntry entry)
    {
        var full = FullPath(entry);
        var info = new FileInfo(full);
        if (!info.Exists)
        {
            throw new FileNotFoundException($"{entry.RelativePath} has gone.", full);
        }

        if (info.LinkTarget is not null && !Inside(Root, ResolveLink(info)))
        {
            throw new UnauthorizedAccessException($"{entry.RelativePath} now links outside this folder.");
        }

        if (info.Length > _options.MaxFileBytes)
        {
            return null;
        }

        var written = info.LastWriteTimeUtc;
        lock (_textCache)
        {
            if (_textCache.TryGetValue(entry.RelativePath, out var cached) && cached.Written == written && cached.Length == info.Length)
            {
                return cached.Text;
            }
        }

        var text = File.ReadAllText(full);
        lock (_textCache)
        {
            if (_textCache.Remove(entry.RelativePath, out var old))
            {
                _cachedChars -= old.Text.Length;
            }

            if (_cachedChars + text.Length > MaxCachedChars)
            {
                _textCache.Clear();
                _cachedChars = 0;
            }

            _textCache[entry.RelativePath] = (written, info.Length, text);
            _cachedChars += text.Length;
        }

        return text;
    }

    private static (int Count, int First) Count(string text, string query)
    {
        var count = 0;
        var first = -1;
        for (var i = text.IndexOf(query, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(query, i + query.Length, StringComparison.OrdinalIgnoreCase))
        {
            if (first < 0)
            {
                first = i;
            }

            count++;
        }

        return (count, first);
    }

    /// <summary>About a line of text around a match, on one line, with "…" where it was cut.</summary>
    private static string Snippet(string text, int at, int length)
    {
        const int before = 50, after = 70;
        var start = Math.Max(0, at - before);
        var end = Math.Min(text.Length, at + length + after);
        var lineStart = text.LastIndexOf('\n', Math.Max(0, at - 1));
        if (lineStart >= start)
        {
            start = lineStart + 1;
        }

        var lineEnd = text.IndexOf('\n', at + length);
        if (lineEnd >= 0 && lineEnd < end)
        {
            end = lineEnd;
        }

        var s = text[start..end].Replace('\t', ' ').Trim();
        return (start > 0 && text[start - 1] != '\n' ? "…" : "") + s + (end < text.Length && text[end] != '\n' ? "…" : "");
    }

    private static DocEntry Describe(string rel, string full, long length, DocScanOptions options)
    {
        var folder = rel.Contains('/') ? rel[..rel.LastIndexOf('/')] : "";
        var fileTitle = Path.GetFileNameWithoutExtension(full);
        if (length > options.MaxFileBytes)
        {
            return new DocEntry(rel, fileTitle, folder, null, length);
        }

        try
        {
            // Titles come from the top of the file, so a big doc isn't read twice to list it.
            using var reader = new StreamReader(full);
            var head = new char[16 * 1024];
            var n = reader.ReadBlock(head, 0, head.Length);
            var (fm, body) = FrontMatter.Split(new string(head, 0, n));
            var title = fm.Text("title") ?? FirstHeading(body) ?? fileTitle;
            return new DocEntry(rel, title, folder, AdrInfo.From(fm), length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new DocEntry(rel, fileTitle, folder, null, length);
        }
    }

    private static string? FirstHeading(string body)
    {
        var inFence = false;
        foreach (var raw in body.Split('\n').Take(80))
        {
            var line = raw.TrimEnd();
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal) || line.TrimStart().StartsWith("~~~", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }

            if (!inFence && line.StartsWith("# ", StringComparison.Ordinal))
            {
                var title = line[2..].Trim().TrimEnd('#').Trim();
                return title.Length > 0 ? StripInline(title) : null;
            }
        }

        return null;
    }

    /// <summary>Takes the Markdown out of a heading: <c>`code`</c>, <c>**bold**</c> and <c>[text](link)</c>.</summary>
    private static string StripInline(string s)
    {
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\[([^\]]*)\]\([^)]*\)", "$1");
        return s.Replace("**", "").Replace("`", "").Replace("__", "");
    }

    private static List<DocEntry> Order(List<DocEntry> entries)
    {
        static int Rank(DocEntry e) => e.FileName.ToUpperInvariant() switch
        {
            "README.MD" => 0,
            "CLAUDE.MD" or "AGENTS.MD" => 2,
            _ => 1,
        };

        return entries
            .OrderBy(e => e.Folder.Length == 0 ? 0 : 1)
            .ThenBy(e => e.Folder, StringComparer.OrdinalIgnoreCase)
            .ThenBy(Rank)
            .ThenBy(e => e.Adr is null ? 1 : 0)
            .ThenBy(e => e.Adr?.Id ?? e.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ResolveLink(FileInfo info)
    {
        try
        {
            return info.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? info.FullName;
        }
        catch (IOException)
        {
            return "";
        }
    }

    /// <summary>True when <paramref name="full"/> is <paramref name="root"/> or under it (both full paths).</summary>
    public static bool Inside(string root, string full)
    {
        if (full.Length == 0 || root.Length == 0)
        {
            return false;
        }

        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var r = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        return string.Equals(Path.TrimEndingDirectorySeparator(full), Path.TrimEndingDirectorySeparator(root), comparison)
            || full.StartsWith(r, comparison);
    }

    internal static string Relative(string root, string full) => Path.GetRelativePath(root, full).Replace('\\', '/');
}
