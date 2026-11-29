using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LiveMarkdown.Avalonia;

namespace MattEland.HopeLab.Avalonia.Docs;

/// <summary>
/// Shows a <see cref="DocsBrowser"/>: the list on the left, the doc on the right, with Mermaid diagrams drawn
/// natively. Links never open by themselves: each one goes to <see cref="DocsBrowser.Follow"/>, which keeps the
/// reader inside the repo and hands web addresses to the host.
/// </summary>
public partial class DocsView : UserControl
{
    private static bool s_registered;

    private readonly MarkdownRenderer _renderer;
    private readonly ScrollViewer _scroll;
    private DocsBrowser? _browser;
    private DocPage? _shown;
    private TextHighlightStyles? _marker;

    static DocsView()
    {
        Register();
        LoadedEvent.AddClassHandler<MarkdownTextBlock>((block, _) =>
        {
            if (block.FindAncestorOfType<DocsView>() is { _marker: { } marker })
            {
                MarkdownTextBlock.SetHighlightStyles(block, marker);
            }
        });
    }

    public DocsView()
    {
        AvaloniaXamlLoader.Load(this);
        _renderer = this.FindControl<MarkdownRenderer>("Renderer")!;
        _scroll = this.FindControl<ScrollViewer>("PageScroll")!;
        _renderer.LinkClick += (_, e) =>
        {
            e.Handled = true;
            if (e.HRef is { } href && _browser is { } b)
            {
                // The text as the doc wrote it: on Linux and macOS a root link such as "/docs/x.md" would otherwise
                // come back as a file address on the machine's own root.
                b.Follow(href.OriginalString);
            }
        };
        // No right-click menu on links: the library's own "Open" would launch the address with the system's handler,
        // past the checks in Follow. A local value wins over any style that sets one.
        _renderer.LinkContextMenu = null;
        DocsImages.KeepTo(_renderer, () => _browser?.Library.Root ?? "");
        ActualThemeVariantChanged += (_, _) => ApplyCodeTheme();
        ApplyCodeTheme();
    }

    /// <summary>
    /// Turns on Mermaid diagrams for every renderer, once per process. The renderer's pipeline and node list are
    /// global, so this lives here rather than in each app's start-up.
    /// </summary>
    public static void Register()
    {
        if (s_registered)
        {
            return;
        }

        s_registered = true;
        MarkdownRenderer.ConfigurePipeline += b => b.UseMermaid();
        MarkdownNode.Register<MermaidBlockNode>();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Unwatch();
        _browser = DataContext as DocsBrowser;
        _shown = null;
        if (this.IsAttachedToVisualTree())
        {
            Watch();
        }

        ShowPage();
    }

    // Subscribed only while on screen, so a browser that outlives the view (one kept in a view model) doesn't keep the
    // view alive or have it render pages nobody sees.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch();
        ShowPage();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Unwatch();
        base.OnDetachedFromVisualTree(e);
    }

    private bool _watching;

    private void Watch()
    {
        if (!_watching && _browser is not null)
        {
            _browser.PropertyChanged += OnBrowserChanged;
            _watching = true;
        }
    }

    private void Unwatch()
    {
        if (_watching && _browser is not null)
        {
            _browser.PropertyChanged -= OnBrowserChanged;
        }

        _watching = false;
    }

    private void OnBrowserChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DocsBrowser.Page))
        {
            ShowPage();
        }
    }

    private void ShowPage()
    {
        var page = _browser?.Page;
        // The page itself, not its path: an edit on disk gives a new DocPage for the same file, even at the same length.
        if (ReferenceEquals(page, _shown))
        {
            HighlightLater();
            return;
        }

        _shown = page;
        _renderer.ImageBasePath = _browser?.ImageBasePath;
        var builder = new ObservableStringBuilder();
        _renderer.MarkdownBuilder = builder;
        if (page is not null && page.Markdown.Length > 0)
        {
            builder.Append(page.Markdown);
        }

        _scroll.Offset = default;
        HighlightLater();
    }

    /// <summary>Marks the search words once the doc is laid out, and scrolls to the first.</summary>
    private void HighlightLater() => Dispatcher.UIThread.Post(() =>
    {
        var words = _browser?.Highlight;
        if (string.IsNullOrWhiteSpace(words))
        {
            _renderer.ClearTextSearch();
            return;
        }

        if (Marker() is { } brush)
        {
            // Set on each text block, not on the renderer: the blocks sit outside the logical tree, so neither an
            // inherited value nor a style reaches them. Blocks made later take it when they load (see the class handler).
            _marker = new TextHighlightStyles();
            _marker.Set(MarkdownRenderer.DefaultTextSearchHighlightName, new TextHighlightStyle { Background = brush, CornerRadius = new CornerRadius(2) });
            foreach (var block in _renderer.GetVisualDescendants().OfType<MarkdownTextBlock>())
            {
                MarkdownTextBlock.SetHighlightStyles(block, _marker);
            }
        }

        var matches = _renderer.ApplyTextSearch(words.Trim());
        if (matches.Count > 0 && matches[0].Block.TranslatePoint(default, _renderer) is { } at)
        {
            _scroll.Offset = new Vector(0, Math.Max(0, at.Y - 40));
        }
    }, DispatcherPriority.Background);

    /// <summary>
    /// The search marker: the theme's warning colour, see-through so the words stay readable on any surface. A wash
    /// is already see-through; an accent gets an opacity here.
    /// </summary>
    private IBrush? Marker()
    {
        if (this.TryFindResource("Lab.Accent.Warning", ActualThemeVariant, out var accent))
        {
            var color = accent switch
            {
                ISolidColorBrush b => b.Color,
                Color c => c,
                _ => (Color?)null,
            };
            if (color is { } c2)
            {
                return new SolidColorBrush(c2, 0.4);
            }
        }

        return this.TryFindResource("Lab.Wash.Warning", ActualThemeVariant, out var wash) && wash is IBrush brush ? brush : null;
    }

    /// <summary>Code blocks take a light or dark colour scheme to match the app's theme.</summary>
    private void ApplyCodeTheme() =>
        _renderer.CodeBlockColorTheme = ActualThemeVariant == ThemeVariant.Light
            ? TextMateSharp.Grammars.ThemeName.LightPlus
            : TextMateSharp.Grammars.ThemeName.DarkPlus;
}
