using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;

namespace MattEland.HopeLab.Avalonia.Busy;

/// <summary>
/// A small busy spinner: a faint ring with an arc going round it, for "still working on this" beside a row, a cell
/// or a status line. It draws itself, so it needs no style; its colours come from the shared theme (the arc is
/// <c>Lab.Accent.Primary</c>, the ring <c>Lab.Border.Subtle</c>) unless <see cref="Foreground"/> is set.
/// </summary>
/// <remarks>
/// It only asks for frames while it is active, visible and on screen, so a row template can hold one and leave it
/// switched off without costing anything. Screen readers hear it as a progress bar named "Busy" (or the
/// <see cref="AutomationProperties.NameProperty"/> it is given).
/// </remarks>
public sealed class BusySpinner : Control
{
    /// <summary>The theme keys the spinner reads when <see cref="Foreground"/> isn't set; every shared theme defines them.</summary>
    public static readonly IReadOnlyList<string> ThemeKeys = ["Lab.Accent.Primary", "Lab.Border.Subtle"];

    /// <summary>One turn of the arc.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(0.9);

    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<BusySpinner, bool>(nameof(IsActive), defaultValue: true);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<BusySpinner, IBrush?>(nameof(Foreground));

    /// <summary>The line's width; a sixth of the spinner's size when not set.</summary>
    public static readonly StyledProperty<double> ThicknessProperty =
        AvaloniaProperty.Register<BusySpinner, double>(nameof(Thickness), defaultValue: double.NaN);

    /// <summary>The size used when no Width or Height is given.</summary>
    public const double DefaultSize = 14;

    private bool _frameAsked;
    private double _turn;

    static BusySpinner()
    {
        AffectsRender<BusySpinner>(ForegroundProperty, ThicknessProperty, IsActiveProperty);
        AutomationProperties.NameProperty.OverrideDefaultValue<BusySpinner>("Busy");
        IsHitTestVisibleProperty.OverrideDefaultValue<BusySpinner>(false);
    }

    /// <summary>True while it should turn; false draws nothing and asks for no frames.</summary>
    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    /// <summary>How far round the arc is, from 0 to 1. Moves with each frame; tests read it.</summary>
    internal double Turn => _turn;

    protected override Size MeasureOverride(Size availableSize)
    {
        var w = double.IsNaN(Width) ? DefaultSize : Width;
        var h = double.IsNaN(Height) ? DefaultSize : Height;
        return new Size(Math.Min(w, availableSize.Width), Math.Min(h, availableSize.Height));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AskForFrame();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsActiveProperty || change.Property == IsVisibleProperty)
        {
            AskForFrame();
        }
    }

    private bool ShouldTurn => IsActive && IsVisible && TopLevel.GetTopLevel(this) is not null;

    private void AskForFrame()
    {
        if (_frameAsked || !ShouldTurn || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        _frameAsked = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan time)
    {
        _frameAsked = false;
        if (!ShouldTurn)
        {
            return;
        }

        _turn = time.TotalMilliseconds / Period.TotalMilliseconds % 1.0;
        InvalidateVisual();
        AskForFrame();
    }

    public override void Render(DrawingContext context)
    {
        if (!IsActive)
        {
            return;
        }

        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 2)
        {
            return;
        }

        var thickness = double.IsNaN(Thickness) ? Math.Max(1.5, size / 6) : Thickness;
        var radius = (size - thickness) / 2;
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);

        var arc = Foreground ?? Brush("Lab.Accent.Primary") ?? Brushes.Gray;
        if (Brush("Lab.Border.Subtle") is { } ring)
        {
            context.DrawEllipse(null, new Pen(ring, thickness), centre, radius, radius);
        }

        // A quarter-and-a-bit of arc, starting where the turn has got to.
        const double sweep = Math.PI * 0.6;
        var start = _turn * Math.PI * 2 - Math.PI / 2;
        var from = new Point(centre.X + radius * Math.Cos(start), centre.Y + radius * Math.Sin(start));
        var to = new Point(centre.X + radius * Math.Cos(start + sweep), centre.Y + radius * Math.Sin(start + sweep));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(from, isFilled: false);
            g.ArcTo(to, new Size(radius, radius), 0, isLargeArc: false, SweepDirection.Clockwise);
            g.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, new Pen(arc, thickness, lineCap: PenLineCap.Round), geometry);
    }

    private IBrush? Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var found) ? found as IBrush ?? (found is Color c ? new SolidColorBrush(c) : null) : null;

    protected override AutomationPeer OnCreateAutomationPeer() => new BusySpinnerAutomationPeer(this);

    private sealed class BusySpinnerAutomationPeer(BusySpinner owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;

        protected override bool IsContentElementCore() => false;

        protected override bool IsControlElementCore() => owner.IsActive && owner.IsVisible;
    }
}
