using Avalonia.Markup.Xaml;

namespace MattEland.HopeLab.Avalonia.Styles;

/// <summary>The base Lab styles. Add after <c>FluentTheme</c>; see the comment at the top of LabStyles.axaml.</summary>
public partial class LabStyles : global::Avalonia.Styling.Styles
{
    public LabStyles() => AvaloniaXamlLoader.Load(this);
}
