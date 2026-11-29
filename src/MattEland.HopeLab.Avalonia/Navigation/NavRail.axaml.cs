using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Markup.Xaml;

namespace MattEland.HopeLab.Avalonia.Navigation;

/// <summary>
/// Draws a <see cref="RailViewModel"/> down the left of a window, in the shared rail styles (Border.rail,
/// TextBlock.railHeading, Button.railItem). <see cref="Mark"/> and <see cref="Title"/> are the app's own, shown at the
/// top of the rail. In a window narrower than <see cref="CompactBelow"/> the rail drops to its icons
/// (<see cref="IsCompact"/>), so a window can be snapped to half a small screen and still keep its content.
/// </summary>
[PseudoClasses(":compact")]
public partial class NavRail : UserControl
{
    /// <summary>The window width the full rail needs beside an app's content; below it the rail shows icons only.</summary>
    public const double DefaultCompactBelow = 960;

    public static readonly StyledProperty<string?> MarkProperty =
        AvaloniaProperty.Register<NavRail, string?>(nameof(Mark));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<NavRail, string?>(nameof(Title));

    public static readonly StyledProperty<double> CompactBelowProperty =
        AvaloniaProperty.Register<NavRail, double>(nameof(CompactBelow), DefaultCompactBelow,
            validate: v => !double.IsNaN(v) && v >= 0);

    public static readonly DirectProperty<NavRail, bool> IsCompactProperty =
        AvaloniaProperty.RegisterDirect<NavRail, bool>(nameof(IsCompact), r => r.IsCompact);

    private readonly Border _border;
    private readonly StackPanel _brand;
    private readonly TextBlock _mark;
    private readonly TextBlock _title;
    private TopLevel? _topLevel;
    private IDisposable? _watchingWidth;
    private bool _isCompact;

    public NavRail()
    {
        AvaloniaXamlLoader.Load(this);
        _border = this.FindControl<Border>("RailBorder")!;
        _brand = this.FindControl<StackPanel>("BrandRow")!;
        _mark = this.FindControl<TextBlock>("MarkText")!;
        _title = this.FindControl<TextBlock>("TitleText")!;
    }

    /// <summary>The app's mark beside its name, such as ◉. It stays when the rail is compact; the name goes.</summary>
    public string? Mark
    {
        get => GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    /// <summary>The app's name at the top of the rail.</summary>
    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>
    /// The window width, in device-independent pixels, below which the rail shows its icons only; 0 keeps it full at
    /// every width. The default suits an app whose screens fit beside the full rail in a 960-wide window.
    /// </summary>
    public double CompactBelow
    {
        get => GetValue(CompactBelowProperty);
        set => SetValue(CompactBelowProperty, value);
    }

    /// <summary>Whether the rail is showing icons only, because its window is narrower than <see cref="CompactBelow"/>.</summary>
    public bool IsCompact
    {
        get => _isCompact;
        private set
        {
            if (!SetAndRaise(IsCompactProperty, ref _isCompact, value)) return;
            PseudoClasses.Set(":compact", value);
            _border.Classes.Set("compact", value);
            UpdateBrand();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        _watchingWidth = _topLevel?.GetObservable(TopLevel.ClientSizeProperty).Subscribe(_ => UpdateCompact());
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _watchingWidth?.Dispose();
        _watchingWidth = null;
        _topLevel = null;
        UpdateCompact();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MarkProperty)
        {
            _mark.Text = Mark;
            _mark.IsVisible = !string.IsNullOrEmpty(Mark);
            UpdateBrand();
        }
        else if (change.Property == TitleProperty)
        {
            _title.Text = Title;
        }
        else if (change.Property == CompactBelowProperty)
        {
            UpdateCompact();
        }
    }

    // A compact rail shows only the mark at the top, so with no mark the row goes rather than leave a gap.
    private void UpdateBrand() => _brand.IsVisible = !IsCompact || !string.IsNullOrEmpty(Mark);

    private void UpdateCompact()
    {
        // The window's width, not the rail's own space, so dropping to icons can't flip the answer back.
        var width = _topLevel?.ClientSize.Width ?? double.PositiveInfinity;
        IsCompact = width < CompactBelow;
    }
}
