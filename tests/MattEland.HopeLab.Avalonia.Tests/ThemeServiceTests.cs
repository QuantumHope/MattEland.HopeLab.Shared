using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using MattEland.HopeLab.Avalonia.Theming;
using MattEland.HopeLab.Themes;

namespace MattEland.HopeLab.Avalonia.Tests;

public sealed class ThemeServiceTests
{
    private static ThemeInfo Brand(string id, string basedOn = "dark") =>
        ThemeCatalog.Find(basedOn)! with { Id = id, Name = "Brand " + id, Description = "An app's own theme" };

    [Fact]
    public Task A_chosen_theme_is_applied_with_its_variant() => Ui.Run(() =>
    {
        var app = Application.Current!;
        var themes = new ThemeService(app);
        var light = themes.Apply("light");
        Assert.Equal("light", light.Id);
        Assert.Equal(ThemeVariant.Light, app.RequestedThemeVariant);
        Assert.Equal(ThemeService.ColorOf(light.CreateResources(), "Lab.Surface.Canvas"), themes.ColorOf("Lab.Surface.Canvas"));

        var dark = themes.Apply("dark");
        Assert.Equal(ThemeVariant.Dark, app.RequestedThemeVariant);
        Assert.Same(dark, themes.Current);
    });

    [Fact]
    public Task Switching_leaves_one_theme_dictionary() => Ui.Run(() =>
    {
        var app = Application.Current!;
        var themes = new ThemeService(app);
        themes.Apply("light");
        themes.Apply("dark");
        themes.Apply("light");
        Assert.Single(app.Resources.MergedDictionaries, d => d.TryGetResource(ThemeService.MarkerKey, null, out _));
    });

    [Fact]
    public Task System_follows_the_device_between_light_and_dark() => Ui.Run(() =>
    {
        var themes = new ThemeService(Application.Current!);
        Assert.Equal("dark", themes.Resolve(ThemeService.System, systemDark: true).Id);
        Assert.Equal("light", themes.Resolve(ThemeService.System, systemDark: false).Id);
        Assert.Equal("light", themes.Resolve(null, systemDark: false).Id);
        Assert.Equal("dark", themes.Resolve("no-such-theme", systemDark: true).Id);
    });

    [Fact]
    public Task An_app_adds_its_own_themes_and_keys() => Ui.Run(() =>
    {
        var app = Application.Current!;
        var themes = new ThemeService(app, new ThemeServiceOptions
        {
            ExtraThemes = [Brand("brand-night")],
            DarkThemeId = "brand-night",
            AddResources = (theme, resources) => resources["App.Brand.Glow"] = new SolidColorBrush(Colors.Orange),
        });

        Assert.Equal(ThemeCatalog.All.Count + 1, themes.All.Count);
        Assert.Equal("brand-night", themes.All[^1].Id);
        Assert.Equal("brand-night", themes.Resolve(ThemeService.System, systemDark: true).Id);

        themes.Apply("brand-night");
        Assert.True(app.Resources.TryGetResource("App.Brand.Glow", null, out var glow));
        Assert.Equal(Colors.Orange, ((ISolidColorBrush)glow!).Color);
    });

    [Fact]
    public Task An_app_theme_with_a_shared_id_replaces_it_in_place() => Ui.Run(() =>
    {
        var themes = new ThemeService(Application.Current!, new ThemeServiceOptions { ExtraThemes = [Brand("dark") with { Name = "Night" }] });
        Assert.Equal(ThemeCatalog.All.Count, themes.All.Count);
        Assert.Equal("Night", themes.Find("dark")!.Name);
    });

    [Fact]
    public Task Without_system_an_unknown_preference_takes_the_fallback() => Ui.Run(() =>
    {
        var themes = new ThemeService(Application.Current!, new ThemeServiceOptions
        {
            OffersSystem = false,
            ExtraThemes = [Brand("brand-day", "light")],
            FallbackThemeId = "brand-day",
        });
        Assert.Equal("brand-day", themes.Resolve(null, systemDark: true).Id);
        Assert.Equal("brand-day", themes.Resolve("nope", systemDark: true).Id);
    });

    [Fact]
    public Task Fluents_palette_is_tinted_from_the_theme() => Ui.Run(() =>
    {
        var app = Application.Current!;
        var themes = new ThemeService(app);
        var dark = themes.Apply("dark");
        var fluent = app.Styles.OfType<global::Avalonia.Themes.Fluent.FluentTheme>().Single();
        var palette = fluent.Palettes[ThemeVariant.Dark];
        Assert.Equal(ThemeService.ColorOf(dark.CreateResources(), "Lab.Accent.Primary"), palette.Accent);
    });

    [Fact]
    public Task An_apps_theme_styles_go_in_with_its_theme_and_out_with_the_next() => Ui.Run(() =>
    {
        var app = Application.Current!;
        var night = new global::Avalonia.Styling.Styles();
        var themes = new ThemeService(app, new ThemeServiceOptions
        {
            ExtraThemes = [Brand("brand-night")],
            StylesFor = theme => theme.Id == "brand-night" ? night : null,
        });
        var before = app.Styles.Count;

        themes.Apply("brand-night");
        Assert.Contains(app.Styles, s => ReferenceEquals(s, night));
        themes.Apply("brand-night");
        Assert.Single(app.Styles, s => ReferenceEquals(s, night));

        themes.Apply("dark");
        Assert.DoesNotContain(app.Styles, s => ReferenceEquals(s, night));
        Assert.Equal(before, app.Styles.Count);
    });

    [Fact]
    public Task An_app_can_set_Fluents_palette_from_its_own_keys() => Ui.Run(() =>
    {
        var app = Application.Current!;
        ThemeInfo? seen = null;
        var themes = new ThemeService(app, new ThemeServiceOptions
        {
            TintPalette = (theme, resources, palette) =>
            {
                seen = theme;
                palette.ChromeLow = resources.TryGetResource("Lab.Fluent.ChromeLow", null, out var c) && c is Color low ? low : Colors.Red;
            },
        });

        var dark = themes.Apply("dark");
        var palette = app.Styles.OfType<global::Avalonia.Themes.Fluent.FluentTheme>().Single().Palettes[ThemeVariant.Dark];
        Assert.Same(dark, seen);
        Assert.True(dark.CreateResources().TryGetResource("Lab.Fluent.ChromeLow", null, out var expected));
        Assert.Equal((Color)expected!, palette.ChromeLow);
        // The service's own tint still ran first.
        Assert.Equal(ThemeService.ColorOf(dark.CreateResources(), "Lab.Accent.Primary"), palette.Accent);
    });

    /// <summary>A key that no theme defines draws nothing and says nothing; catch it here instead.</summary>
    [Fact]
    public Task Every_Lab_key_the_shared_views_use_is_in_every_theme() => Ui.Run(() =>
    {
        var src = Path.Combine(Repo.Root, "src");
        var used = Directory.EnumerateFiles(src, "*.axaml", SearchOption.AllDirectories)
            .Where(f => f.Contains("MattEland.HopeLab.Avalonia", StringComparison.Ordinal))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"DynamicResource (Lab\.[A-Za-z.]+)").Select(m => m.Groups[1].Value))
            .ToHashSet();
        Assert.NotEmpty(used);
        foreach (var theme in ThemeCatalog.All)
        {
            var resources = theme.CreateResources();
            var missing = used.Where(k => !resources.TryGetResource(k, null, out _)).ToList();
            Assert.True(missing.Count == 0, $"{theme.Id} has no {string.Join(", ", missing)}");
        }
    });
}

internal static class Repo
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MattEland.HopeLab.Shared.slnx"))) return dir.FullName;
        }

        throw new InvalidOperationException("Can't find the repo root.");
    }
}
