using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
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
    public Task The_theme_section_starts_on_system_for_an_unknown_preference() => Ui.Run(() =>
    {
        var section = new ThemeSettingsViewModel(new ThemeService(Application.Current!), "retired-theme", _ => null);
        Assert.True(section.Selected.IsSystem);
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

    [Fact]
    public Task The_shared_views_draw_in_a_window() => Ui.Run(() =>
    {
        var views = new ViewLocator().UseSharedViews().UseConnectViews();
        var themes = new ThemeService(Application.Current!);
        themes.Apply("dark");
        var notices = new NoticeList();
        notices.Show("Saved", "All good.", NoticeTone.Good, actionText: "Open");
        var flow = new ConnectFlow<FakeSession>(new ConnectOptions
        {
            ServerName = "Demo",
            Mark = "◉",
            Presets = [new ServerPreset("Everyday", new Uri("https://home.example.test/"), "The one you use")],
        }, new MemoryStore(), new FakeOpener());
        var page = new SettingsPageViewModel([new SettingsSection("Theme", new ThemeSettingsViewModel(themes, "dark", _ => null))]);

        foreach (var model in new object[] { flow, page, notices })
        {
            var window = new Window { Width = 900, Height = 700, Content = new ContentControl { Content = model } };
            window.DataTemplates.Add(views);
            window.Show();
            Ui.Pump();
            Assert.NotNull(window.CaptureRenderedFrame());
            window.Close();
        }
    });
}
