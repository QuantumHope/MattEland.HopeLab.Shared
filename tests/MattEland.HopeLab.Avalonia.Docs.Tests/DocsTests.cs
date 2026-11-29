using MattEland.HopeLab.Avalonia.Docs;

namespace MattEland.HopeLab.Avalonia.Docs.Tests;

/// <summary>The docs reader's library: front matter, the scan, where links lead, and search. No window needed.</summary>
public sealed class DocsTests
{
    private const string Adr = """
        ---
        id: ADR-092
        title: "Docs reader: one shared control"
        status: superseded
        date: 2026-11-20
        superseded_by: [ADR-130]
        related:
          - ADR-007
          - ADR-008
        tags: [docs, avalonia]   # inline lists, like CORA's
        summary: The reader is one control the apps share.
        ---

        # ADR-092: Docs reader

        Body text.
        """;

    [Fact]
    public void Front_matter_reads_quoted_text_inline_and_block_lists_and_comments()
    {
        var (fm, body) = FrontMatter.Split(Adr.ReplaceLineEndings("\r\n")); // the literal has the checkout's line endings (CRLF on Windows)

        Assert.Equal("Docs reader: one shared control", fm.Text("title"));
        Assert.Equal(["docs", "avalonia"], fm.List("tags"));
        Assert.Equal(["ADR-007", "ADR-008"], fm.List("related"));
        Assert.Equal(["ADR-130"], fm.List("superseded_by"));
        Assert.StartsWith("\n# ADR-092", body);
        Assert.DoesNotContain('\r', body);
    }

    [Fact]
    public void Front_matter_without_a_closing_line_counts_as_none()
    {
        var (fm, body) = FrontMatter.Split("---\nid: ADR-1\n\n# Title\n");

        Assert.True(fm.IsEmpty);
        Assert.StartsWith("---\nid: ADR-1", body);
    }

    [Fact]
    public void An_adr_needs_an_id_and_a_status_and_says_what_superseded_it()
    {
        var adr = AdrInfo.From(FrontMatter.Split(Adr).Fields);

        Assert.NotNull(adr);
        Assert.Equal("Superseded by ADR-130", adr!.StatusText);
        Assert.Equal(AdrTone.Retired, adr.Tone);
        Assert.Equal([("Superseded by", "ADR-130"), ("Related", "ADR-007"), ("Related", "ADR-008")], adr.Relations());
        Assert.Null(AdrInfo.From(FrontMatter.Split("---\nid: X\n---\n").Fields));
    }

    [Fact]
    public void Scan_lists_docs_in_reading_order_and_skips_build_folders_and_skip_paths()
    {
        using var repo = new TempDir();
        repo.Write("README.md", "# The repo\n");
        repo.Write("CLAUDE.md", "# Notes for Claude\n");
        repo.Write("ARCH.md", "No heading here.\n");
        repo.Write("docs/adr/ADR-092.md", Adr);
        repo.Write("docs/adr/ADR-007.md", "---\nid: ADR-007\nstatus: accepted\ntitle: First\n---\n");
        repo.Write("docs/README.md", "# Docs\n");
        repo.Write("node_modules/pkg/README.md", "# not ours\n");
        repo.Write(".github/README.md", "# hidden\n");
        repo.Write("bin/Debug/x.md", "# build output\n");
        repo.Write("Other/README.md", "# another project's clone\n");

        var library = DocLibrary.Scan(repo.Path, new DocScanOptions { SkipPaths = ["Other"] });

        Assert.Equal(["README.md", "ARCH.md", "CLAUDE.md", "docs/README.md", "docs/adr/ADR-007.md", "docs/adr/ADR-092.md"],
            library.Entries.Select(e => e.RelativePath));
        Assert.Equal("ARCH", library.Find("ARCH.md")!.Title);
        Assert.Equal("Docs reader: one shared control", library.FindAdr("adr-092")!.Title);
        Assert.Equal("ADR-092  Docs reader: one shared control", library.FindAdr("ADR-092")!.ListTitle);
        Assert.Equal("README.md", library.Home!.RelativePath);
    }

    [Fact]
    public void Two_docs_that_differ_only_in_case_keep_the_library_and_an_empty_root_holds_nothing()
    {
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            return; // those file systems can't hold both names
        }

        using var repo = new TempDir();
        repo.Write("docs/a.md", "# Lower\n");
        repo.Write("Docs/a.md", "# Upper\n");

        var library = DocLibrary.Scan(repo.Path);

        Assert.Equal(2, library.Entries.Count);
        Assert.NotNull(library.Find("docs/a.md"));
        Assert.False(DocLibrary.Inside("", repo.Path));
    }

    [Fact]
    public void Scan_never_follows_a_folder_link_or_lists_a_file_link_out_of_the_root()
    {
        using var outside = new TempDir();
        outside.Write("secret.md", "# Secret\n");
        using var repo = new TempDir();
        repo.Write("README.md", "# Repo\n");
        try
        {
            Directory.CreateSymbolicLink(repo.Combine("elsewhere"), outside.Path);
            File.CreateSymbolicLink(repo.Combine("leak.md"), outside.Combine("secret.md"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return; // no symlinks here (Windows without developer mode)
        }

        var library = DocLibrary.Scan(repo.Path);

        Assert.Equal(["README.md"], library.Entries.Select(e => e.RelativePath));
    }

    [Fact]
    public void Links_are_read_from_the_docs_folder_or_the_root_and_never_leave_it_by_themselves()
    {
        using var repo = new TempDir();
        repo.Write("README.md", "# Repo\n");
        repo.Write("docs/guide.md", "# Guide\n");
        repo.Write("docs/adr/README.md", "# ADRs\n");
        repo.Write("src/Program.cs", "class P {}\n");
        repo.Write("Other/README.md", "# Other\n");
        var library = DocLibrary.Scan(repo.Path, new DocScanOptions { SkipPaths = ["Other"] });
        var guide = library.Find("docs/guide.md");

        Assert.Equal("docs/adr/README.md", Assert.IsType<DocLinkTarget.Doc>(library.Resolve(guide, "adr/")).Entry.RelativePath);
        Assert.Equal("README.md", Assert.IsType<DocLinkTarget.Doc>(library.Resolve(guide, "/README.md#top")).Entry.RelativePath);
        Assert.Equal("README.md", Assert.IsType<DocLinkTarget.Doc>(library.Resolve(guide, "../README%2Emd")).Entry.RelativePath);
        Assert.Equal("top", Assert.IsType<DocLinkTarget.SameDoc>(library.Resolve(guide, "#top")).Anchor);
        Assert.Equal("src/Program.cs", Assert.IsType<DocLinkTarget.RepoFile>(library.Resolve(guide, "../src/Program.cs")).RelativePath);
        Assert.IsType<DocLinkTarget.Web>(library.Resolve(guide, "https://example.com/x"));
        Assert.IsType<DocLinkTarget.Refused>(library.Resolve(guide, "javascript:alert(1)"));
        Assert.IsType<DocLinkTarget.Refused>(library.Resolve(guide, "../missing.md"));

        // Up out of the folder, or into a folder left out of the scan, leads outside: the host decides.
        var up = Assert.IsType<DocLinkTarget.Outside>(library.Resolve(guide, "../../sibling/README.md"));
        Assert.False(DocLibrary.Inside(repo.Path, up.FullPath));
        Assert.IsType<DocLinkTarget.Outside>(library.Resolve(guide, "../Other/README.md"));
        Assert.IsType<DocLinkTarget.Outside>(library.Resolve(guide, "file:///etc/passwd"));
    }

    [Fact]
    public void Search_puts_title_matches_first_then_the_most_mentions()
    {
        using var repo = new TempDir();
        repo.Write("README.md", "# Repo\nMermaid once.\n");
        repo.Write("diagrams.md", "# Diagrams\nmermaid, Mermaid and MERMAID.\n");
        repo.Write("mermaid-notes.md", "# Mermaid notes\nNothing else.\n");
        repo.Write("other.md", "# Other\nNo match.\n");
        var library = DocLibrary.Scan(repo.Path);

        var hits = library.Search("mermaid");

        Assert.Equal(["mermaid-notes.md", "diagrams.md", "README.md"], hits.Select(h => h.Entry.RelativePath));
        Assert.Equal(3, hits[1].Count);
        Assert.Contains("Mermaid", hits[1].Snippet);
    }

    [Fact]
    public void Web_pictures_become_links_and_local_ones_stay()
    {
        const string text = "![build](https://ci.example.com/badge.svg) ![map](docs/map.png) ![ref][badge]\n\n[badge]: //cdn.example.com/b.png\n";

        var safe = DocsImages.WebPicturesAsLinks(text);

        Assert.Equal("[build](https://ci.example.com/badge.svg) ![map](docs/map.png) [ref][badge]\n\n[badge]: //cdn.example.com/b.png\n", safe);
        Assert.Equal("No pictures here.", DocsImages.WebPicturesAsLinks("No pictures here."));
    }

    [Fact]
    public async Task Pictures_load_only_from_under_the_root()
    {
        using var repo = new TempDir();
        var inside = repo.Write("docs/map.png", "png");
        repo.Write("docs/notes.txt", "text");
        using var outside = new TempDir();
        var away = outside.Write("x.png", "png");
        var handler = new DocsImages.RootedFileHandler(() => repo.Path);

        await using (var stream = await handler.LoadAsync(new Uri(inside), CancellationToken.None))
        {
            Assert.Equal(3, stream.Length);
        }

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.LoadAsync(new Uri(away), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.LoadAsync(new Uri(repo.Combine("docs", "notes.txt")), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.LoadAsync(new Uri(repo.Combine("docs", "..", "..", "x.png")), CancellationToken.None));
    }

    [Fact]
    public void The_browser_follows_doc_links_keeps_web_ones_for_the_host_and_says_why_it_refused()
    {
        using var repo = new TempDir();
        repo.Write("README.md", "# Repo\n[guide](docs/guide.md)\n");
        repo.Write("docs/guide.md", "# Guide\n![badge](https://ci.example.com/b.svg)\n");
        var opened = new List<Uri>();
        var browser = new DocsBrowser(DocLibrary.Scan(repo.Path), "Repo", host: new DocsHost { OpenWeb = opened.Add });

        browser.OpenHome();
        Assert.Equal("README.md", browser.Path);

        browser.Follow("docs/guide.md");
        Assert.Equal("Guide", browser.Title);
        Assert.Contains("[badge](https://ci.example.com/b.svg)", browser.Markdown);
        Assert.True(browser.CanGoBack);

        browser.Follow("https://example.com/");
        Assert.Equal([new Uri("https://example.com/")], opened);

        browser.Follow("../../outside.md");
        Assert.Contains("outside this repo", browser.Notice);

        browser.GoBack();
        Assert.Equal("README.md", browser.Path);
        Assert.Null(browser.Notice);
    }

    [Fact]
    public void A_made_up_page_comes_first_and_has_no_path()
    {
        using var repo = new TempDir();
        repo.Write("README.md", "# Repo\n");
        var browser = new DocsBrowser(DocLibrary.Scan(repo.Path), "Repo", [new DocExtra("map", "Lab map", "Lab", "# Lab map\n")]);

        browser.OpenHome();

        Assert.Equal("Lab map", browser.Title);
        Assert.Equal("", browser.Path);
        Assert.Null(browser.ImageBasePath);
        Assert.Contains(browser.Rows, r => r is DocsGroupRow { Title: "Lab" });
    }

    [Fact]
    public void An_empty_folder_says_so()
    {
        using var repo = new TempDir();
        var browser = new DocsBrowser(DocLibrary.Scan(repo.Path), "Repo");

        Assert.True(browser.IsEmpty);
        Assert.False(string.IsNullOrWhiteSpace(browser.EmptyText));
    }

    [Fact]
    public void A_folder_that_is_a_repo_of_its_own_is_left_out_and_links_into_it_lead_outside()
    {
        using var lab = new TempDir();
        lab.Write("README.md", "# Lab\n");
        lab.Write("Hymnal/README.md", "# Hymnal\n");
        Directory.CreateDirectory(lab.Combine("Hymnal", ".git"));
        lab.Write("Worktree/README.md", "# A worktree\n");
        lab.Write("Worktree/.git", "gitdir: elsewhere\n");

        var library = DocLibrary.Scan(lab.Path, new DocScanOptions { SkipNestedRepos = true });

        Assert.Equal(["README.md"], library.Entries.Select(e => e.RelativePath));
        Assert.IsType<DocLinkTarget.Outside>(library.Resolve(library.Home, "Hymnal/README.md"));
        Assert.Equal(3, DocLibrary.Scan(lab.Path).Entries.Count); // off unless asked for
    }

    [Fact]
    public void A_doc_edited_on_disk_shows_its_new_text_and_search_finds_it()
    {
        using var repo = new TempDir();
        var path = repo.Write("plan.md", "# Plan\nOld words.\n");
        var library = DocLibrary.Scan(repo.Path);
        var entry = library.Find("plan.md")!;
        Assert.Contains("Old words", library.Read(entry).Markdown);

        File.WriteAllText(path, "# Plan\nNew words, quite a few more of them.\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

        Assert.Contains("New words", library.Read(entry).Markdown);
        Assert.Single(library.Search("new words"));
    }

    [Fact]
    public void A_doc_over_the_limit_says_its_size_and_the_limit()
    {
        using var repo = new TempDir();
        repo.Write("big.md", new string('x', 2_621_440));
        var library = DocLibrary.Scan(repo.Path);

        var page = library.Read(library.Find("big.md")!);

        Assert.Equal("big.md is 2.5 MB, over the 2 MB this reader shows.", page.Problem);
    }

    [Fact]
    public async Task Pictures_never_load_through_a_folder_link()
    {
        using var outside = new TempDir();
        outside.Write("Pictures/private.png", "png");
        using var repo = new TempDir();
        repo.Write("README.md", "# Repo\n");
        try
        {
            Directory.CreateSymbolicLink(repo.Combine("img"), outside.Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return; // no symlinks here (Windows without developer mode)
        }

        var handler = new DocsImages.RootedFileHandler(() => repo.Path);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            handler.LoadAsync(new Uri(repo.Combine("img", "Pictures", "private.png")), CancellationToken.None));
    }

    [Fact]
    public void A_made_up_page_in_results_shows_its_group_not_its_key()
    {
        using var repo = new TempDir();
        repo.Write("README.md", "# Repo\n");
        var browser = new DocsBrowser(DocLibrary.Scan(repo.Path), "Repo", [new DocExtra("map", "Lab map", "Lab", "# Lab map\n")]);

        browser.Query = "L";

        var row = Assert.Single(browser.Rows.OfType<DocsDocRow>(), r => r.Title == "Lab map");
        Assert.Equal("Lab", row.Detail);
    }
}
