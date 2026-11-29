using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace MattEland.HopeLab.Avalonia.Docs;

/// <summary>A page the host makes up, such as the lab map, shown first in the list under its own heading.</summary>
/// <param name="Key">A name for it no file can have, such as <c>lab-map</c>.</param>
/// <param name="Title">What the list and the page header show.</param>
/// <param name="Group">The list heading it goes under.</param>
/// <param name="Markdown">Its text.</param>
public sealed record DocExtra(string Key, string Title, string Group, string Markdown);

/// <summary>
/// What the reader asks of the app that holds it. Every member is optional; without one, the reader says what it
/// would have done instead of doing it.
/// </summary>
public sealed record DocsHost
{
    /// <summary>Opens an http or https address in the browser.</summary>
    public Action<Uri>? OpenWeb { get; init; }

    /// <summary>
    /// Follows a link that leaves this folder, such as one into another repo in the lab. Returns false when the host
    /// doesn't know the place, and the reader says so.
    /// </summary>
    public Func<string, string?, bool>? OpenOutside { get; init; }

    /// <summary>
    /// Tries a web address in the host first (a GitHub link to a doc in another repo of the lab, say) before it goes
    /// to the browser. Returns true when the host opened it.
    /// </summary>
    public Func<Uri, bool>? OpenWebInApp { get; init; }

    /// <summary>The web address of a file in this folder (its page on GitHub), for links to files that aren't docs.</summary>
    public Func<string, Uri?>? WebUrlFor { get; init; }
}

/// <summary>A heading in the doc list.</summary>
public sealed record DocsGroupRow(string Title, int Count);

/// <summary>One doc in the list, or one search result.</summary>
public sealed class DocsDocRow(DocEntry entry, string title, string? detail, AdrTone? tone, string? badge, ICommand open) : INotifyPropertyChanged
{
    private bool _isCurrent;

    public DocEntry Entry { get; } = entry;

    public string Title { get; } = title;

    /// <summary>The path, or the line a search found.</summary>
    public string? Detail { get; } = detail;

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    /// <summary>An ADR's status, shown at the row's end.</summary>
    public string? Badge { get; } = badge;

    public bool HasBadge => Badge is not null;

    public AdrTone? Tone { get; } = tone;

    public bool IsAccepted => Tone == AdrTone.Accepted;

    public bool IsProposed => Tone == AdrTone.Proposed;

    public bool IsRetired => Tone is AdrTone.Retired or AdrTone.Rejected;

    public ICommand OpenCommand { get; } = open;

    /// <summary>True for the doc on show.</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent != value)
            {
                _isCurrent = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrent)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>A link from the ADR on show to another one, which the header shows as a chip.</summary>
public sealed record DocsRelation(string Label, string Id, bool Exists, ICommand OpenCommand);

/// <summary>
/// The reader's state: the doc list (or the search results), the doc on show, its ADR header, and the way back. It
/// knows nothing of the window, so any Avalonia app can show it with <see cref="DocsView"/>, and tests drive it
/// directly.
/// </summary>
public sealed class DocsBrowser : INotifyPropertyChanged
{
    private readonly Dictionary<string, DocExtra> _extras;
    private readonly DocEntry[] _extraEntries;
    private readonly Stack<(DocEntry Entry, string? Highlight)> _back = new();
    private readonly DocsHost _host;
    private IReadOnlyList<object> _rows = [];
    private string _query = "";
    private DocPage? _page;
    private string? _notice;
    private string? _highlight;
    private string _resultsNote = "";
    private CancellationTokenSource? _search;

    public DocsBrowser(DocLibrary library, string name, IReadOnlyList<DocExtra>? extras = null, DocsHost? host = null)
    {
        Library = library;
        Name = name;
        _host = host ?? new DocsHost();
        _extras = (extras ?? []).ToDictionary(e => ExtraPath(e.Key), StringComparer.Ordinal);
        _extraEntries = (extras ?? []).Select(e => new DocEntry(ExtraPath(e.Key), e.Title, "", null, e.Markdown.Length)).ToArray();
        BackCommand = new DocsCommand(_ => GoBack(), _ => CanGoBack);
        ClearQueryCommand = new DocsCommand(_ => Query = "");
        OpenOnWebCommand = new DocsCommand(_ => OpenOnWeb(), _ => CurrentWebUrl is not null);
        DismissNoticeCommand = new DocsCommand(_ => Notice = null);
        Rows = ListRows();
    }

    public DocLibrary Library { get; }

    /// <summary>Whose docs these are (a project's name).</summary>
    public string Name { get; }

    public bool IsEmpty => Library.Entries.Count == 0 && _extraEntries.Length == 0;

    /// <summary>What the list says when there's nothing to list.</summary>
    public string EmptyText => Directory.Exists(Library.Root)
        ? $"{Name} has no Markdown docs in {System.IO.Path.GetFileName(Library.Root)}."
        : $"{Name} isn't cloned, so there are no docs to read.";

    /// <summary>Rows for the list: <see cref="DocsGroupRow"/> headings and <see cref="DocsDocRow"/> docs.</summary>
    public IReadOnlyList<object> Rows
    {
        get => _rows;
        private set
        {
            _rows = value;
            Changed();
            MarkCurrent();
        }
    }

    /// <summary>The words to look for. Two letters or more search the docs' text as well as their titles.</summary>
    public string Query
    {
        get => _query;
        set
        {
            value ??= "";
            if (_query == value)
            {
                return;
            }

            _query = value;
            Changed();
            Changed(nameof(HasQuery));
            _ = RunSearchAsync(value);
        }
    }

    public bool HasQuery => _query.Trim().Length > 0;

    /// <summary>A line above the results: how many docs matched.</summary>
    public string ResultsNote
    {
        get => _resultsNote;
        private set => Set(ref _resultsNote, value);
    }

    /// <summary>The doc on show, or null before one is opened.</summary>
    public DocPage? Page
    {
        get => _page;
        private set
        {
            _page = value;
            Changed();
            foreach (var p in new[] { nameof(Title), nameof(Path), nameof(Markdown), nameof(Problem), nameof(HasProblem), nameof(ImageBasePath),
                         nameof(Adr), nameof(IsAdr), nameof(AdrLine), nameof(AdrSummary), nameof(HasAdrSummary), nameof(Relations), nameof(HasRelations),
                         nameof(CurrentWebUrl), nameof(HasPage) })
            {
                Changed(p);
            }

            OpenOnWebCommand.RaiseCanExecuteChanged();
            MarkCurrent();
        }
    }

    public bool HasPage => _page is not null;

    public string Title => _page?.Entry.Title ?? "";

    /// <summary>The doc's path from the root, or empty for a page the host made.</summary>
    public string Path => _page is { } p && !IsExtra(p.Entry) ? p.Entry.RelativePath : "";

    /// <summary>The Markdown to render, without its front matter.</summary>
    public string Markdown => _page?.Markdown ?? "";

    public string? Problem => _page?.Problem;

    public bool HasProblem => Problem is not null;

    /// <summary>The doc's folder, for relative pictures; null for a made-up page.</summary>
    public string? ImageBasePath => _page is { } p && !IsExtra(p.Entry)
        ? System.IO.Path.GetDirectoryName(Library.FullPath(p.Entry))
        : null;

    public AdrInfo? Adr => _page?.Entry.Adr;

    public bool IsAdr => Adr is not null;

    /// <summary>The ADR's id, status, date and tags on one line.</summary>
    public string AdrLine => Adr is { } a
        ? string.Join("  ·  ", new[] { a.Id, a.StatusText, a.Date, a.Tags.Count > 0 ? string.Join(", ", a.Tags) : null }.Where(s => !string.IsNullOrWhiteSpace(s)))
        : "";

    public string? AdrSummary => Adr?.Summary;

    public bool HasAdrSummary => !string.IsNullOrWhiteSpace(AdrSummary);

    /// <summary>The ADRs this one supersedes, amends or relates to, and the ones that did the same to it.</summary>
    public IReadOnlyList<DocsRelation> Relations => Adr is { } a
        ? a.Relations().Select(r =>
        {
            var target = Library.FindAdr(r.Id);
            return new DocsRelation(r.Label, r.Id, target is not null, new DocsCommand(_ =>
            {
                if (target is not null)
                {
                    Open(target);
                }
            }, _ => target is not null));
        }).ToList()
        : [];

    public bool HasRelations => Relations.Count > 0;

    /// <summary>The doc's own page on the web (GitHub), when the host can say.</summary>
    public Uri? CurrentWebUrl => _page is { } p && !IsExtra(p.Entry) ? _host.WebUrlFor?.Invoke(p.Entry.RelativePath) : null;

    /// <summary>The words to mark in the doc: the search that found it.</summary>
    public string? Highlight
    {
        get => _highlight;
        private set => Set(ref _highlight, value);
    }

    /// <summary>A line about a link that wasn't followed, and why; null when there's nothing to say.</summary>
    public string? Notice
    {
        get => _notice;
        set
        {
            Set(ref _notice, value);
            Changed(nameof(HasNotice));
        }
    }

    public bool HasNotice => _notice is not null;

    public bool CanGoBack => _back.Count > 0;

    public DocsCommand BackCommand { get; }

    public DocsCommand ClearQueryCommand { get; }

    public DocsCommand OpenOnWebCommand { get; }

    public DocsCommand DismissNoticeCommand { get; }

    /// <summary>Opens the first page: the first made-up page, else the README, else the first doc.</summary>
    public void OpenHome()
    {
        if ((_extraEntries.FirstOrDefault() ?? Library.Home) is { } home)
        {
            Show(home, null, remember: false);
        }
    }

    /// <summary>Opens a doc, remembering the one on show for Back.</summary>
    public void Open(DocEntry entry, string? highlight = null) => Show(entry, highlight, remember: true);

    /// <summary>Opens the doc at a path from the root. False when there's no such doc.</summary>
    public bool OpenPath(string relativePath)
    {
        if (Library.Find(relativePath) is { } entry)
        {
            Open(entry);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Follows a link clicked in the doc on show: another doc opens here, a web address goes to the host, and
    /// anything else is refused with a line saying why. Never opens a file on disk with another program.
    /// </summary>
    public void Follow(string href)
    {
        var from = _page?.Entry is { } e && !IsExtra(e) ? e : null;
        switch (Library.Resolve(from, href))
        {
            case DocLinkTarget.Doc d:
                Open(d.Entry);
                break;
            case DocLinkTarget.SameDoc:
                Notice = null; // the reader shows the whole doc; there's no jumping to a heading yet
                break;
            case DocLinkTarget.Web w:
                OpenWebAddress(w.Uri);
                break;
            case DocLinkTarget.RepoFile f:
                if (_host.WebUrlFor?.Invoke(f.RelativePath) is { } url && _host.OpenWeb is { } open)
                {
                    Notice = null;
                    open(url);
                }
                else
                {
                    Notice = $"{f.RelativePath} isn't a Markdown doc, so it isn't shown here.";
                }

                break;
            case DocLinkTarget.Outside o:
                if (_host.OpenOutside?.Invoke(o.FullPath, o.Anchor) == true)
                {
                    Notice = null;
                }
                else
                {
                    Notice = "That link leads outside this repo's folder, so the reader doesn't open it.";
                }

                break;
            case DocLinkTarget.Refused r:
                Notice = r.Reason;
                break;
        }
    }

    private void OpenWebAddress(Uri uri)
    {
        Notice = null;
        if (_host.OpenWebInApp?.Invoke(uri) == true)
        {
            return;
        }

        if (_host.OpenWeb is { } open)
        {
            open(uri);
        }
        else
        {
            Notice = $"Web links open in a browser: {uri}";
        }
    }

    private void OpenOnWeb()
    {
        if (CurrentWebUrl is { } url)
        {
            _host.OpenWeb?.Invoke(url);
        }
    }

    public void GoBack()
    {
        if (_back.Count > 0)
        {
            var (entry, highlight) = _back.Pop();
            Show(entry, highlight, remember: false);
        }
    }

    private void Show(DocEntry entry, string? highlight, bool remember)
    {
        if (remember && _page is { } was && was.Entry != entry)
        {
            _back.Push((was.Entry, _highlight));
        }

        Notice = null;
        Highlight = highlight;
        Page = _extras.TryGetValue(entry.RelativePath, out var extra)
            ? new DocPage(entry, FrontMatter.Empty, extra.Markdown, null)
            : WithoutWebPictures(Library.Read(entry));
        Changed(nameof(CanGoBack));
        BackCommand.RaiseCanExecuteChanged();
    }

    private static DocPage WithoutWebPictures(DocPage page) =>
        page with { Markdown = DocsImages.WebPicturesAsLinks(page.Markdown) };

    private async Task RunSearchAsync(string query)
    {
        _search?.Cancel();
        var q = query.Trim();
        if (q.Length == 0)
        {
            ResultsNote = "";
            Rows = ListRows();
            return;
        }

        // One letter only filters titles; two or more read the text too, off the UI thread.
        if (q.Length < 2)
        {
            var titled = AllEntries().Where(e => e.ListTitle.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            ResultsNote = Count(titled.Count, "title");
            Rows = titled.Select(e => DocRow(e, Detail(e), null)).ToList<object>();
            return;
        }

        var cts = _search = new CancellationTokenSource();
        try
        {
            var extraHits = _extraEntries
                .Select(e => (Entry: e, Text: _extras[e.RelativePath].Markdown))
                .Where(x => x.Entry.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || x.Text.Contains(q, StringComparison.OrdinalIgnoreCase))
                .Select(x => new DocSearchHit(x.Entry, x.Entry.Title.Contains(q, StringComparison.OrdinalIgnoreCase), 1, null))
                .ToList();
            var hits = await Task.Run(() => Library.Search(q, cancel: cts.Token), cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            var all = extraHits.Concat(hits).ToList();
            ResultsNote = all.Count == 0 ? $"No doc mentions “{q}”." : Count(all.Count, "doc");
            Rows = all.Select(h => DocRow(h.Entry, h.Snippet ?? Detail(h.Entry), q)).ToList<object>();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private IEnumerable<DocEntry> AllEntries() => _extraEntries.Concat(Library.Entries);

    private List<object> ListRows()
    {
        var rows = new List<object>();
        foreach (var group in _extraEntries.GroupBy(e => _extras[e.RelativePath].Group))
        {
            rows.Add(new DocsGroupRow(group.Key, group.Count()));
            rows.AddRange(group.Select(e => DocRow(e, null, null)));
        }

        foreach (var group in Library.Entries.GroupBy(e => e.Folder))
        {
            var list = group.ToList();
            rows.Add(new DocsGroupRow(group.Key.Length == 0 ? "Top level" : group.Key, list.Count));
            rows.AddRange(list.Select(e => DocRow(e, null, null)));
        }

        return rows;
    }

    private DocsDocRow DocRow(DocEntry e, string? detail, string? highlight) =>
        new(e, e.ListTitle, detail, e.Adr?.Tone, e.Adr?.StatusText, new DocsCommand(_ => Open(e, highlight)));

    private void MarkCurrent()
    {
        foreach (var row in _rows.OfType<DocsDocRow>())
        {
            row.IsCurrent = _page is { } p && row.Entry.RelativePath == p.Entry.RelativePath;
        }
    }

    private static string ExtraPath(string key) => "::" + key;

    /// <summary>The line under a result: the doc's path, or the group of a page the host made.</summary>
    private string Detail(DocEntry e) => IsExtra(e) && _extras.TryGetValue(e.RelativePath, out var extra) ? extra.Group : e.RelativePath;

    private static bool IsExtra(DocEntry e) => e.RelativePath.StartsWith("::", StringComparison.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            Changed(name);
        }
    }
}

/// <summary>A plain command, so the reader doesn't need ReactiveUI.</summary>
public sealed class DocsCommand(Action<object?> run, Func<object?, bool>? can = null) : ICommand
{
    public bool CanExecute(object? parameter) => can?.Invoke(parameter) ?? true;

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            run(parameter);
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

    public event EventHandler? CanExecuteChanged;
}
