using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace MattEland.HopeLab.Avalonia.Connect.Views;

/// <summary>The starting, connect and offline screens of a <see cref="ConnectFlowViewModel"/>.</summary>
public partial class ConnectView : UserControl
{
    private ConnectFlowViewModel? _flow;

    public ConnectView() => AvaloniaXamlLoader.Load(this);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_flow is not null) _flow.PropertyChanged -= OnFlowChanged;
        _flow = DataContext as ConnectFlowViewModel;
        if (_flow is not null) _flow.PropertyChanged += OnFlowChanged;
    }

    /// <summary>
    /// Gives the address box the caret when it appears: on picking another server, or when the connect screen opens on
    /// one. The box is only visible once layout has run, so the focus waits for the dispatcher.
    /// </summary>
    private void OnFlowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_flow is not { ShowsConnect: true, ShowsAddressBox: true }) return;
        var opened = e.PropertyName == nameof(ConnectFlowViewModel.ShowsConnect);
        if (!opened && e.PropertyName != nameof(ConnectFlowViewModel.ShowsAddressBox)) return;
        if (this.FindControl<TextBox>("Address") is not { } address || address.IsFocused) return;
        Dispatcher.UIThread.Post(() =>
        {
            address.Focus();
            if (opened) address.SelectAll();
        });
    }
}
