using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using MattEland.HopeLab.Themes;

namespace MattEland.HopeLab.Avalonia.Theming;

/// <summary>How an app's themes differ from the shared catalogue. Everything is optional.</summary>
public sealed class ThemeServiceOptions
{
    /// <summary>
    /// The app's own themes, offered after the shared ones. An id here that matches a shared theme replaces it in the
    /// list, so an app can rename or redress one without forking the catalogue.
    /// </summary>
    public IReadOnlyList<ThemeInfo> ExtraThemes { get; init; } = [];

    /// <summary>The theme "system" follows when the device is light. The shared Light theme unless set.</summary>
    public string LightThemeId { get; init; } = "light";

    /// <summary>The theme "system" follows when the device is dark. The shared Dark theme unless set.</summary>
    public string DarkThemeId { get; init; } = "dark";

    /// <summary>
    /// Whether the picker offers "system" (follow the device). On by default; an app with a brand theme of its own may
    /// turn it off, and then an unknown preference falls back to <see cref="FallbackThemeId"/>.
    /// </summary>
    public bool OffersSystem { get; init; } = true;

    /// <summary>The theme for an unknown preference when <see cref="OffersSystem"/> is off. The catalogue's default unless set.</summary>
    public string? FallbackThemeId { get; init; }

    /// <summary>
    /// Adds the app's own keys to a theme's resources before they are applied (a brand gradient, a key only this app
    /// uses), so app styles can use <c>DynamicResource</c> on them like any Lab key.
    /// </summary>
    public Action<ThemeInfo, ResourceDictionary>? AddResources { get; init; }

    /// <summary>
    /// The control styles a theme brings beyond its resources (a brand theme's own button and card templates), or null
    /// for none. Asked on every switch; the service takes the last theme's styles out of the application before it adds
    /// the new theme's, so only the theme on screen has its styles in.
    /// </summary>
    public Func<ThemeInfo, IStyle?>? StylesFor { get; init; }

    /// <summary>
    /// Changes Fluent's palette after the service has tinted it from the theme's surface, text and accent keys, for an
    /// app whose themes pick Fluent's colours themselves (the <c>Lab.Fluent.*</c> keys every shared theme also carries).
    /// Gets the theme, its resources as applied and the palette for its light or dark variant.
    /// </summary>
    public Action<ThemeInfo, IResourceProvider, ColorPaletteResources>? TintPalette { get; init; }

    /// <summary>The heading over the app's own themes in the theme gallery ("Bench", say). "App themes" unless set.</summary>
    public string OwnThemesHeading { get; init; } = "App themes";
}

/// <summary>
/// Dresses an app in one theme: puts the theme's Lab.* resources into the application, with the app's own control styles
/// for it if it has any, switches Fluent's light or dark variant to match, and tints Fluent's palette from the theme so
/// stock controls (scroll bars, check boxes, focus rings) fit it. "system" follows the device between a light and a
/// dark theme. One instance per application.
/// </summary>
public sealed class ThemeService
{
    /// <summary>The preference that follows the device.</summary>
    public const string System = "system";

    /// <summary>A key only this service adds, to find its dictionary again when the theme changes.</summary>
    public const string MarkerKey = "HopeLab.Theme.Id";

    private readonly Application _app;
    private readonly ThemeServiceOptions _options;
    private string? _preference;
    private IStyle? _styles;

    public ThemeService(Application app, ThemeServiceOptions? options = null)
    {
        _app = app;
        _options = options ?? new ThemeServiceOptions();
        var extra = _options.ExtraThemes;
        All = ThemeCatalog.All
            .Select(shared => extra.FirstOrDefault(t => t.Id == shared.Id) ?? shared)
            .Concat(extra.Where(t => ThemeCatalog.Find(t.Id) is null))
            .ToList();
    }

    /// <summary>Every theme the app offers: the shared ones, then the app's own.</summary>
    public IReadOnlyList<ThemeInfo> All { get; }

    /// <summary>Whether the app offers "system".</summary>
    public bool OffersSystem => _options.OffersSystem;

    /// <summary>The heading over the app's own themes in the gallery.</summary>
    public string OwnThemesHeading => _options.OwnThemesHeading;

    /// <summary>Whether a theme is one of the app's own, not from the shared catalogue (a redressed shared one is shared).</summary>
    public bool IsOwn(ThemeInfo theme) => ThemeCatalog.Find(theme.Id) is null && _options.ExtraThemes.Any(t => t.Id == theme.Id);

    /// <summary>The theme on screen now, or null before the first <see cref="Apply"/>.</summary>
    public ThemeInfo? Current { get; private set; }

    /// <summary>The preference last applied: "system", a theme id, or null.</summary>
    public string? Preference => _preference;

    /// <summary>Raised after a theme is applied, with the theme now on screen.</summary>
    public event Action<ThemeInfo>? Applied;

    /// <summary>The theme with this id among <see cref="All"/>, or null.</summary>
    public ThemeInfo? Find(string? id) => All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.Ordinal));

    /// <summary>Which theme a preference means, given whether the device is dark now.</summary>
    public ThemeInfo Resolve(string? preference, bool systemDark)
    {
        if (preference is { Length: > 0 } id && id != System && Find(id) is { } chosen)
        {
            return chosen;
        }

        if (!_options.OffersSystem && preference != System)
        {
            return Find(_options.FallbackThemeId) ?? Find(ThemeCatalog.DefaultId) ?? All[0];
        }

        return Find(systemDark ? _options.DarkThemeId : _options.LightThemeId)
               ?? ThemeCatalog.FindOrDefault(systemDark ? "dark" : "light");
    }

    /// <summary>Applies a preference ("system" or a theme id) and returns the theme now on screen.</summary>
    public ThemeInfo Apply(string? preference)
    {
        _preference = preference;
        var systemDark = _app.PlatformSettings?.GetColorValues().ThemeVariant != PlatformThemeVariant.Light;
        var theme = Resolve(preference, systemDark);

        var merged = _app.Resources.MergedDictionaries;
        for (var i = merged.Count - 1; i >= 0; i--)
        {
            if (merged[i].TryGetResource(MarkerKey, null, out _)) merged.RemoveAt(i);
        }

        var resources = theme.CreateResources();
        _options.AddResources?.Invoke(theme, resources);
        resources[MarkerKey] = theme.Id;
        merged.Add(resources);

        if (_styles is not null)
        {
            _app.Styles.Remove(_styles);
            _styles = null;
        }

        if (_options.StylesFor?.Invoke(theme) is { } styles)
        {
            _app.Styles.Add(styles);
            _styles = styles;
        }

        var variant = theme.IsLight ? ThemeVariant.Light : ThemeVariant.Dark;
        _app.RequestedThemeVariant = variant;
        if (_app.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent)
        {
            if (!fluent.Palettes.TryGetValue(variant, out var p))
            {
                fluent.Palettes[variant] = p = new ColorPaletteResources();
            }

            Color C(string key) => ColorOf(resources, key);
            p.Accent = C("Lab.Accent.Primary");
            p.AltHigh = C("Lab.Surface.Canvas");
            p.RegionColor = C("Lab.Surface.Canvas");
            p.BaseHigh = C("Lab.Text.Primary");
            p.ChromeMediumLow = C("Lab.Surface.Panel");
            p.ChromeMedium = C("Lab.Surface.Elevated");
            _options.TintPalette?.Invoke(theme, resources, p);
        }

        Current = theme;
        Applied?.Invoke(theme);
        return theme;
    }

    /// <summary>
    /// Applies the last preference again when it is "system", for an app that listens for the device switching
    /// between light and dark. Does nothing for a chosen theme.
    /// </summary>
    public void FollowSystemChange()
    {
        if (_preference is null or System || Find(_preference) is null)
        {
            Apply(_preference);
        }
    }

    /// <summary>A theme colour by its Lab key (<c>Lab.Accent.Primary</c>), from its <c>.Color</c> twin or its brush.</summary>
    public static Color ColorOf(IResourceProvider resources, string key) =>
        resources.TryGetResource(key + ".Color", null, out var c) && c is Color color ? color
        : resources.TryGetResource(key, null, out var b) && b is ISolidColorBrush brush ? brush.Color
        : Colors.Gray;

    /// <summary>A theme colour by its Lab key from the theme on screen, or gray before one is applied.</summary>
    public Color ColorOf(string key) => ColorOf(_app.Resources, key);
}
