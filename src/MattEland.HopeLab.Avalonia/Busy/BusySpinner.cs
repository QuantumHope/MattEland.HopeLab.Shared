using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace MattEland.HopeLab.Avalonia.Busy;

/// <summary>
/// A small busy spinner: a faint ring with an arc going round it, for "still working on this" beside a row, a cell
/// or a status line. It draws itself, so it needs no style; its colours come from the shared theme (the arc is
/// <c>Lab.Accent.Primary</c>, the ring <c>Lab.Border.Subtle</c>) unless <see cref="Foreground"/> is set.
/// </summary>
/// <remarks>
/// It only asks for frames while it is active, shown (with every parent shown too) and on screen, so a row template
/// can hold one and leave it switched off without costing anything; one hidden by a parent looks again a few times a
/// second rather than every frame. Screen readers hear it as a progress bar named "Busy" (or the
/// <see cref="AutomationProperties.NameProperty"/> it is given).
/// </remarks>
public sealed class BusySpinner : Control
{
    /// <summary>The arc's colour when <see cref="Foreground"/> isn't set.</summary>
    public const string ArcKey = "Lab.Accent.Primary";

    /// <summary>The faint ring the arc goes round.</summary>
    public const string RingKey = "Lab.Border.Subtle";

    /// <summary>The theme keys the spinner reads when <see cref="Foreground"/> isn't set; every shared theme defines them.</summary>
    public static readonly IReadOnlyList<string> ThemeKeys = [ArcKey, RingKey];

    /// <summary>How often a spinner hidden by a parent looks again to see whether it shows, instead of asking for frames.</summary>
    internal static readonly TimeSpan HiddenRecheck = TimeSpan.FromMilliseconds(250);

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
    private int _generation;
    private double _turn;
    private DispatcherTimer? _hiddenRecheck;

    // Drawing bits kept between frames; dropped when the colours, line or size change.
    private Pen? _ringPen;
    private Pen? _arcPen;
    private StreamGeometry? _arc;
    private double _arcFor = double.NaN;

    static BusySpinner()
    {
        AffectsRender<BusySpinner>(ForegroundProperty, ThicknessProperty, IsActiveProperty);
        AutomationProperties.NameProperty.OverrideDefaultValue<BusySpinner>("Busy");
        IsHitTestVisibleProperty.OverrideDefaultValue<BusySpinner>(false);
    }

    public BusySpinner()
    {
        // A theme swap replaces the resources the colours come from.
        ResourcesChanged += (_, _) => ForgetDrawing();
        ActualThemeVariantChanged += (_, _) => ForgetDrawing();
        AutomationProperties.SetItemStatus(this, "Busy");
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

    /// <summary>True while a frame has been asked for and not yet come; tests read it.</summary>
    internal bool IsAskingForFrames => _frameAsked;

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

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        // A frame asked of the old top level may never come (a closed popup stops rendering); forget it, so the next
        // top level this joins is asked afresh.
        StopAsking();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsActiveProperty || change.Property == IsVisibleProperty)
        {
            AskForFrame();
            // Screen readers hear it start and stop: its status says Busy or Done, and the change is raised.
            var was = AutomationProperties.GetItemStatus(this);
            var now = IsShowing ? "Busy" : "Done";
            if (was != now)
            {
                AutomationProperties.SetItemStatus(this, now);
                ControlAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(AutomationElementIdentifiers.ItemStatusProperty, was, now);
            }
        }

        if (change.Property == ForegroundProperty || change.Property == ThicknessProperty)
        {
            ForgetDrawing();
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ForgetDrawing();
    }

    /// <summary>Active and shown: its own IsVisible and every parent's.</summary>
    private bool IsShowing => IsActive && IsEffectivelyVisible;

    private void AskForFrame()
    {
        if (_frameAsked || !IsActive || !IsVisible || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        if (!IsEffectivelyVisible)
        {
            // Hidden by a parent, which raises nothing here when it shows again: look now and then rather than
            // asking for a frame every refresh.
            _hiddenRecheck ??= new DispatcherTimer(HiddenRecheck, DispatcherPriority.Background, (_, _) =>
            {
                _hiddenRecheck?.Stop();
                AskForFrame();
            });
            _hiddenRecheck.Start();
            return;
        }

        _hiddenRecheck?.Stop();
        _frameAsked = true;
        var generation = _generation;
        top.RequestAnimationFrame(time => OnFrame(generation, time));
    }

    private void StopAsking()
    {
        _generation++;
        _frameAsked = false;
        _hiddenRecheck?.Stop();
    }

    private void OnFrame(int generation, TimeSpan time)
    {
        if (generation != _generation)
        {
            return;
        }

        _frameAsked = false;
        if (!IsShowing)
        {
            AskForFrame();
            return;
        }

        _turn = time.TotalMilliseconds / Period.TotalMilliseconds % 1.0;
        InvalidateVisual();
        AskForFrame();
    }

    private void ForgetDrawing()
    {
        _ringPen = null;
        _arcPen = null;
        _arc = null;
        _arcFor = double.NaN;
        InvalidateVisual();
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

        // A line can be at most half the size, or the ring would turn inside out.
        var thickness = Math.Min(double.IsNaN(Thickness) || Thickness <= 0 ? Math.Max(1.5, size / 6) : Thickness, size / 2);
        var radius = (size - thickness) / 2;
        if (radius <= 0)
        {
            return;
        }

        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        if (_arcPen is null)
        {
            _arcPen = new Pen(Foreground ?? Brush(ArcKey) ?? Brushes.Gray, thickness, lineCap: PenLineCap.Round);
            _ringPen = Brush(RingKey) is { } ring ? new Pen(ring, thickness) : null;
        }

        if (_ringPen is not null)
        {
            context.DrawEllipse(null, _ringPen, centre, radius, radius);
        }

        // A quarter-and-a-bit of arc from the top, built once for this size and turned to where the turn has got to.
        if (_arc is null || _arcFor != radius)
        {
            const double sweep = Math.PI * 0.6;
            const double top = -Math.PI / 2;
            _arc = new StreamGeometry();
            using (var g = _arc.Open())
            {
                g.BeginFigure(new Point(radius * Math.Cos(top), radius * Math.Sin(top)), isFilled: false);
                g.ArcTo(new Point(radius * Math.Cos(top + sweep), radius * Math.Sin(top + sweep)), new Size(radius, radius), 0, isLargeArc: false,
                    SweepDirection.Clockwise);
                g.EndFigure(isClosed: false);
            }

            _arcFor = radius;
        }

        using (context.PushTransform(Matrix.CreateRotation(_turn * Math.PI * 2) * Matrix.CreateTranslation(centre.X, centre.Y)))
        {
            context.DrawGeometry(null, _arcPen, _arc);
        }
    }

    private IBrush? Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var found) ? found as IBrush ?? (found is Color c ? new SolidColorBrush(c) : null) : null;

    protected override AutomationPeer OnCreateAutomationPeer() => new BusySpinnerAutomationPeer(this);

    private sealed class BusySpinnerAutomationPeer(BusySpinner owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;

        protected override bool IsContentElementCore() => false;

        protected override bool IsControlElementCore() => owner.IsShowing;
    }
}
