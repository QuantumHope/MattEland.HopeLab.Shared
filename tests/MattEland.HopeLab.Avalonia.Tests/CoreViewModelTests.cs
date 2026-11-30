using System.Reactive.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using MattEland.HopeLab.Avalonia.Connect;
using MattEland.HopeLab.Avalonia.Connect.Views;
using MattEland.HopeLab.Avalonia.Notices;
using MattEland.HopeLab.Avalonia.Settings;
using MattEland.HopeLab.Avalonia.Theming;
using MattEland.HopeLab.Avalonia.ViewModels;

namespace MattEland.HopeLab.Avalonia.Tests;

public sealed class CoreViewModelTests
{
    [Fact]
    public void A_notice_with_the_same_title_replaces_the_old_one()
    {
        var notices = new NoticeList { Limit = 2 };
        notices.Show("Couldn't pull", "first");
        notices.Show("Couldn't pull", "second", NoticeTone.Bad);
        Assert.Single(notices.Items);
        Assert.Equal("second", notices.Items[0].Message);
        Assert.True(notices.Items[0].IsBad);

        notices.Show("A", "a");
        notices.Show("B", "b");
        Assert.Equal(["A", "B"], notices.Items.Select(n => n.Title));
    }

    [Fact]
    public Task A_notices_button_dismisses_it_then_acts() => Ui.Run(async () =>
    {
        var notices = new NoticeList();
        var acted = false;
        var notice = notices.Show("Stopped", "It exited.", actionText: "Show output", action: () => acted = true);
        Assert.True(notice.HasAction);
        await notice.ActionCommand.Execute();
        Assert.True(acted);
        Assert.False(notices.HasItems);
    });

    [Fact]
    public Task The_theme_section_applies_and_keeps_a_pick() => Ui.Run(() =>
    {
        var themes = new ThemeService(Application.Current!);
        var saved = new List<string?>();
        var section = new ThemeSettingsViewModel(themes, "dark", p =>
        {
            saved.Add(p);
            return p == "light" ? "Disk full." : null;
        });

        Assert.Equal(ThemeService.System, section.Choices[0].Id);
        Assert.Equal("dark", section.Selected.Id);

        section.Selected = section.Choices.First(c => c.Id == "light");
        Assert.Equal("light", themes.Current!.Id);
        Assert.Equal(["light"], saved);
        Assert.Equal("Disk full.", section.SaveProblem);
    });

    [Fact]
    public Task A_save_that_throws_is_shown_rather_than_ending_the_app() => Ui.Run(() =>
    {
        var themes = new ThemeService(Application.Current!);
        var section = new ThemeSettingsViewModel(themes, "dark", _ => throw new UnauthorizedAccessException("Read-only folder."));

        section.ChooseCommand.Execute(section.Choices.First(c => c.Id == "light")).Subscribe();

        Assert.Equal("light", section.Selected.Id);
        Assert.Contains("Read-only folder.", section.SaveProblem);
    });

    [Fact]
    public Task The_theme_section_starts_on_system_for_an_unknown_preference() => Ui.Run(() =>
    {
        var section = new ThemeSettingsViewModel(new ThemeService(Application.Current!), "retired-theme", _ => null);
        Assert.True(section.Selected.IsSystem);
    });

    [Fact]
    public Task The_gallery_groups_the_device_then_the_apps_own_then_dark_and_light_by_name() => Ui.Run(() =>
    {
        var own = new MattEland.HopeLab.Themes.ThemeInfo("bench", "Bench", "The lab page's palette", "", false, false, "hammer", null,
            () => MattEland.HopeLab.Themes.ThemeCatalog.FindOrDefault("dark").CreateResources());
        var themes = new ThemeService(Application.Current!, new ThemeServiceOptions { ExtraThemes = [own], OwnThemesHeading = "Bench" });
        var section = new ThemeSettingsViewModel(themes, "bench", _ => null);

        Assert.Equal(["This device", "Bench", "Dark themes", "Light themes"], section.Groups.Select(g => g.Heading));
        var device = Assert.Single(section.Groups[0].Choices);
        Assert.True(device.IsSystem);
        Assert.Equal("light", device.Preview.Id);
        Assert.Equal("dark", device.Second!.Id);
        Assert.Equal(["bench"], section.Groups[1].Choices.Select(c => c.Id));
        foreach (var group in section.Groups.Skip(2))
        {
            var names = group.Choices.Select(c => c.Name).ToList();
            Assert.Equal(names.Order(StringComparer.CurrentCultureIgnoreCase), names);
        }

        Assert.All(section.Groups[2].Choices, c => Assert.False(c.Theme!.IsLight));
        Assert.All(section.Groups[3].Choices, c => Assert.True(c.Theme!.IsLight));
        Assert.Equal(section.Groups.Sum(g => g.Choices.Count), section.Choices.Count);
        Assert.Equal(themes.All.Count + 1, section.Choices.Count);
        Assert.Equal(["bench"], section.Choices.Where(c => c.IsCurrent).Select(c => c.Id));
    });

    [Fact]
    public Task Picking_a_tile_moves_the_tick_and_picking_it_again_keeps_it() => Ui.Run(async () =>
    {
        var themes = new ThemeService(Application.Current!);
        var saved = new List<string?>();
        var section = new ThemeSettingsViewModel(themes, "dark", p =>
        {
            saved.Add(p);
            return null;
        });
        var light = section.Choices.First(c => c.Id == "light");

        await section.ChooseCommand.Execute(light);
        Assert.Equal("light", themes.Current!.Id);
        Assert.Equal(["light"], section.Choices.Where(c => c.IsCurrent).Select(c => c.Id));
        Assert.Equal(light.Name, section.CurrentName);

        // Picking the tile already picked changes nothing and saves nothing.
        await section.ChooseCommand.Execute(light);
        Assert.True(light.IsCurrent);
        Assert.Equal(["light"], saved);
    });

    [Fact]
    public Task Without_system_the_gallery_starts_on_the_fallback_and_has_no_device_tile() => Ui.Run(() =>
    {
        var themes = new ThemeService(Application.Current!, new ThemeServiceOptions { OffersSystem = false, FallbackThemeId = "dark" });
        var section = new ThemeSettingsViewModel(themes, "retired-theme", _ => null);
        Assert.DoesNotContain(section.Choices, c => c.IsSystem);
        Assert.Equal(["Dark themes", "Light themes"], section.Groups.Select(g => g.Heading));
        Assert.Equal("dark", section.Selected.Id);
    });

    [Fact]
    public Task A_code_notice_says_so() => Ui.Run(() =>
    {
        var notices = new NoticeList();
        Assert.True(notices.Show("Couldn't pull", "fatal: Not possible to fast-forward", NoticeTone.Bad, isCode: true).IsCode);
        Assert.False(notices.Show("Saved", "Kept for next time.").IsCode);
    });

    [Fact]
    public Task The_locator_builds_the_shared_views_and_the_latest_registration_wins() => Ui.Run(() =>
    {
        var views = new ViewLocator().UseSharedViews().UseConnectViews();
        var page = new SettingsPageViewModel([new SettingsSection("Theme", new NoticeList())]);
        Assert.IsType<SettingsPage>(views.Build(page));
        Assert.IsType<NoticeHost>(views.Build(new NoticeList()));
        var flow = new ConnectFlow<FakeSession>(new ConnectOptions { ServerName = "Demo" }, new MemoryStore(), new FakeOpener());
        Assert.IsType<ConnectView>(views.Build(flow));
        Assert.Same(page, views.Build(page)!.DataContext);

        views.Register<SettingsPageViewModel>(() => new TextBlock { Text = "mine" });
        Assert.IsType<TextBlock>(views.Build(page));
        Assert.False(views.Match("a string"));
        Assert.Null(views.Build(null));
    });

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public Task The_shared_views_draw_in_a_window(string themeId) => Ui.Run(() =>
    {
        var views = new ViewLocator().UseSharedViews().UseConnectViews();
        var themes = new ThemeService(Application.Current!);
        themes.Apply(themeId);
        var notices = new NoticeList();
        notices.Show("Saved", "Your settings are kept for next time.", NoticeTone.Good);
        notices.Show("Couldn't pull main", "fatal: Not possible to fast-forward, aborting.", NoticeTone.Bad, actionText: "Show output", isCode: true);
        var flow = new ConnectFlow<FakeSession>(new ConnectOptions
        {
            ServerName = "Demo",
            Mark = "◉",
            Example = "demo.your-tailnet.ts.net",
            Presets =
            [
                new ServerPreset("Everyday", new Uri("https://home.example.test/"), "The one you use"),
                new ServerPreset("Trying things", new Uri("https://lab.example.test/"), "Where new work goes first"),
            ],
        }, new MemoryStore(), new FakeOpener());
        flow.StartAsync().GetAwaiter().GetResult();
        var page = new SettingsPageViewModel(
        [
            new SettingsSection("Theme", new ThemeSettingsViewModel(themes, themeId, _ => null), "Applies at once on every window."),
        ]);

        foreach (var (name, model) in new (string, object)[] { ("connect", flow), ("settings", page), ("notices", notices) })
        {
            var window = new Window { Width = 900, Height = 640, Content = new ContentControl { Content = model } };
            window.DataTemplates.Add(views);
            window.Show();
            Ui.Pump();
            var path = ShotPath($"{name}-{themeId}.png");
            using (var frame = window.CaptureRenderedFrame())
            {
                Assert.NotNull(frame);
                frame.Save(path, PngBitmapEncoderOptions.Default);
            }

            window.Close();
            Assert.True(new FileInfo(path).Length > 5_000);
        }
    });

    private static string ShotPath(string name)
    {
        var folder = Environment.GetEnvironmentVariable("THEME_SCREENSHOTS") is { Length: > 0 } env
            ? env
            : Path.Combine(Path.GetTempPath(), "hopelab-theme-screenshots");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, name);
    }
}
