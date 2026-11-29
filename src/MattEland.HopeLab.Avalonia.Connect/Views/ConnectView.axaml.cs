using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace MattEland.HopeLab.Avalonia.Connect.Views;

/// <summary>The starting, connect and offline screens of a <see cref="ConnectFlowViewModel"/>.</summary>
public partial class ConnectView : UserControl
{
    public ConnectView() => AvaloniaXamlLoader.Load(this);
}
