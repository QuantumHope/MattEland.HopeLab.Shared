using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace MattEland.HopeLab.Avalonia.Notices;

/// <summary>Draws a <see cref="NoticeList"/> in the bottom-right corner of whatever it sits over.</summary>
public partial class NoticeHost : UserControl
{
    public NoticeHost() => AvaloniaXamlLoader.Load(this);
}
