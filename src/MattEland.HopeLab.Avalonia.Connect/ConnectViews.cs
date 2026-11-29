using MattEland.HopeLab.Avalonia.Connect.Views;
using MattEland.HopeLab.Avalonia.ViewModels;

namespace MattEland.HopeLab.Avalonia.Connect;

public static class ConnectViews
{
    /// <summary>Adds the connect flow's view to a view locator, so a <c>ContentControl</c> bound to the flow draws it.</summary>
    public static ViewLocator UseConnectViews(this ViewLocator views) =>
        views.Register<ConnectFlowViewModel>(() => new ConnectView());
}
