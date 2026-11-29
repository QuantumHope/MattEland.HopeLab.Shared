using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace MattEland.HopeLab.Avalonia.Settings;

public partial class ThemeSettingsView : UserControl
{
    public ThemeSettingsView() => AvaloniaXamlLoader.Load(this);

    /// <summary>The tiles' radio group, one per view, so two windows' galleries don't uncheck each other.</summary>
    public string GroupName { get; } = "theme-" + Guid.NewGuid().ToString("N");
}
