using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace MattEland.HopeLab.Avalonia.Navigation;

/// <summary>
/// Draws a <see cref="RailViewModel"/> down the left of a window, in the shared rail styles (Border.rail,
/// TextBlock.railHeading, Button.railItem). <see cref="Mark"/> and <see cref="Title"/> are the app's own, shown at the
/// top of the rail.
/// </summary>
public partial class NavRail : UserControl
{
    public static readonly StyledProperty<string?> MarkProperty =
        AvaloniaProperty.Register<NavRail, string?>(nameof(Mark));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<NavRail, string?>(nameof(Title));

    private readonly TextBlock _mark;
    private readonly TextBlock _title;

    public NavRail()
    {
        AvaloniaXamlLoader.Load(this);
        _mark = this.FindControl<TextBlock>("MarkText")!;
        _title = this.FindControl<TextBlock>("TitleText")!;
    }

    /// <summary>The app's mark beside its name, such as ◉.</summary>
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

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MarkProperty)
        {
            _mark.Text = Mark;
            _mark.IsVisible = !string.IsNullOrEmpty(Mark);
        }
        else if (change.Property == TitleProperty)
        {
            _title.Text = Title;
        }
    }
}
