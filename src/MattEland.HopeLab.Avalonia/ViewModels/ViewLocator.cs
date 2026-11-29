using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace MattEland.HopeLab.Avalonia.ViewModels;

/// <summary>
/// Maps view models to their views by registration rather than by name, so nothing depends on reflection and the app
/// stays safe to trim. Register each pair once, then add the locator to <c>Application.DataTemplates</c>:
/// <code>
/// var views = new ViewLocator()
///     .Register&lt;SettingsPageViewModel&gt;(() =&gt; new SettingsPage())
///     .Register&lt;PainViewModel&gt;(() =&gt; new PainView());
/// DataTemplates.Add(views);
/// </code>
/// Each shared package adds its own pages with one call: <see cref="UseSharedViews"/> here, and
/// <c>UseConnectViews</c> in MattEland.HopeLab.Avalonia.Connect. Register an app's view after them to replace one.
/// </summary>
public sealed class ViewLocator : IDataTemplate
{
    private readonly List<(Type Model, Func<Control> View)> _views = [];

    /// <summary>Shows <typeparamref name="TViewModel"/> (and anything derived from it) with a new view from <paramref name="view"/>.</summary>
    public ViewLocator Register<TViewModel>(Func<Control> view)
    {
        _views.Add((typeof(TViewModel), view));
        return this;
    }

    /// <summary>Adds the core package's pages: the Settings page and its theme section, and the notice list.</summary>
    public ViewLocator UseSharedViews() => this
        .Register<Settings.SettingsPageViewModel>(() => new Settings.SettingsPage())
        .Register<Settings.ThemeSettingsViewModel>(() => new Settings.ThemeSettingsView())
        .Register<Notices.NoticeList>(() => new Notices.NoticeHost());

    public bool Match(object? data) => data is not null && Find(data.GetType()) is not null;

    public Control? Build(object? param)
    {
        if (param is null) return null;
        if (Find(param.GetType()) is not { } view)
        {
            return new TextBlock { Text = "No view for " + param.GetType().Name };
        }

        var control = view();
        control.DataContext = param;
        return control;
    }

    private Func<Control>? Find(Type type)
    {
        // The latest registration wins, so an app can swap a shared page for its own.
        for (var i = _views.Count - 1; i >= 0; i--)
        {
            if (_views[i].Model.IsAssignableFrom(type)) return _views[i].View;
        }

        return null;
    }
}
