using System.Reactive.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using MattEland.HopeLab.Avalonia.Navigation;
using ReactiveUI;

namespace MattEland.HopeLab.Avalonia.Tests;

public sealed class NavRailTests
{
    private static RailViewModel Demo(string? current = null) => new(
    [
        new RailGroup("", [new RailItem("inbox", "Inbox")]),
        new RailGroup("Things", [new RailItem("one", "One"), new RailItem("two", "Two")]),
        new RailGroup("", [new RailItem("settings", "Settings", RailIcons.Settings)], AtFoot: true),
    ], current);

    [Fact]
    public void The_first_place_is_open_at_first_and_only_one_is_current()
    {
        var rail = Demo();
        Assert.Equal("inbox", rail.CurrentKey);
        Assert.Single(rail.Items, i => i.IsCurrent);

        Assert.True(rail.Open("two"));
        Assert.Equal(["two"], rail.Items.Where(i => i.IsCurrent).Select(i => i.Key));
        Assert.False(rail.Find("inbox")!.IsCurrent);
    }

    [Fact]
    public void An_unknown_key_changes_nothing()
    {
        var rail = Demo("one");
        Assert.False(rail.Open("nowhere"));
        Assert.Equal("one", rail.CurrentKey);
    }

    [Fact]
    public async Task Pressing_a_place_opens_it_and_says_so()
    {
        var rail = Demo();
        var seen = new List<string?>();
        using var _ = rail.WhenAnyValue(r => r.CurrentKey).Subscribe(seen.Add);

        await rail.Find("settings")!.OpenCommand.Execute();
        await rail.Find("settings")!.OpenCommand.Execute();

        Assert.Equal("settings", rail.CurrentKey);
        Assert.Equal(["inbox", "settings"], seen);
    }

    [Fact]
    public void The_foot_comes_after_the_top_whatever_the_order_given()
    {
        var rail = new RailViewModel(
        [
            new RailGroup("", [new RailItem("settings", "Settings")], AtFoot: true),
            new RailGroup("", [new RailItem("a", "A")]),
        ]);
        Assert.Equal(["a", "settings"], rail.Items.Select(i => i.Key));
        Assert.Equal("a", rail.CurrentKey);
    }

    [Fact]
    public void Two_places_with_one_key_or_a_missing_first_place_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new RailViewModel(
            [new RailGroup("", [new RailItem("a", "A"), new RailItem("a", "Again")])]));
        Assert.Throws<ArgumentException>(() => Demo("nowhere"));
    }

    [Fact]
    public void A_place_from_another_rail_cant_be_made_current()
    {
        var rail = Demo();
        var other = Demo();
        Assert.Throws<ArgumentException>(() => rail.Current = other.Find("one"));
        Assert.Equal("inbox", rail.CurrentKey);
    }

    [Fact]
    public Task The_rail_draws_the_name_the_headings_and_marks_the_current_place() => Ui.Run(() =>
    {
        var rail = Demo("two");
        var view = new NavRail { Mark = "◉", Title = "Demo", DataContext = rail };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        var texts = view.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).ToList();
        Assert.Contains("◉", texts);
        Assert.Contains("Demo", texts);
        Assert.Contains("Things", texts);

        // Top to bottom as drawn: the foot is held at the bottom of the rail.
        var buttons = view.GetLogicalDescendants().OfType<Button>()
            .OrderBy(b => b.TranslatePoint(default, view)!.Value.Y).ToList();
        Assert.Equal(["Inbox", "One", "Two", "Settings"], buttons.Select(b => AutomationProperties.GetName(b)));
        Assert.True(buttons[3].TranslatePoint(default, view)!.Value.Y > view.Bounds.Height / 2);
        Assert.All(buttons, b => Assert.Contains("railItem", b.Classes));
        Assert.Equal(["Two"], buttons.Where(b => b.Classes.Contains("current")).Select(b => AutomationProperties.GetName(b)));

        // Opening another place moves the current class with it. (The press itself is tested without a window: in
        // this test host a command's state changes arrive off the UI thread, which a bound button can't take.)
        rail.Open("settings");
        Assert.Equal("settings", rail.CurrentKey);
        Assert.Equal(["Settings"], buttons.Where(b => b.Classes.Contains("current")).Select(b => AutomationProperties.GetName(b)));
        window.Close();
    });

    [Fact]
    public void A_place_belongs_to_one_rail_and_the_rail_cant_be_left_with_none_open()
    {
        var shared = new RailItem("a", "A");
        var rail = new RailViewModel([new RailGroup("", [shared])]);
        Assert.Throws<ArgumentException>(() => new RailViewModel([new RailGroup("", [shared])]));
        Assert.Throws<ArgumentNullException>(() => rail.Current = null);
        Assert.Equal("a", rail.CurrentKey);
    }

    [Fact]
    public void The_rail_keeps_its_own_copy_of_the_places()
    {
        var items = new List<RailItem> { new("a", "A") };
        var groups = new List<RailGroup> { new("", items) };
        var rail = new RailViewModel(groups);
        items.Add(new RailItem("b", "B"));
        groups.Add(new RailGroup("", [new RailItem("c", "C")]));
        Assert.Equal(["a"], rail.Items.Select(i => i.Key));
    }

    [Fact]
    public async Task A_bad_icon_is_refused_when_the_place_is_made_even_off_the_ui_thread()
    {
        var error = Assert.Throws<ArgumentException>(() => new RailItem("notes", "Notes", "M4,6 H20 Q"));
        Assert.Contains("notes", error.Message);
        var item = await Task.Run(() => new RailItem("s", "Settings", RailIcons.Settings));
        Assert.True(item.HasIcon);
    }

    [Fact]
    public void An_icon_is_optional_and_a_blank_one_is_none()
    {
        Assert.True(new RailItem("s", "Settings", RailIcons.Settings).HasIcon);
        Assert.False(new RailItem("a", "A").HasIcon);
        Assert.Null(new RailItem("b", "B", "  ").Icon);
    }

    [Fact]
    public Task A_place_with_an_icon_draws_it_beside_its_label_and_one_without_draws_none() => Ui.Run(() =>
    {
        var view = new NavRail { Title = "Demo", DataContext = Demo() };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        var buttons = view.GetLogicalDescendants().OfType<Button>().ToDictionary(b => AutomationProperties.GetName(b)!);
        var icon = buttons["Settings"].GetVisualDescendants().OfType<Path>().Single();
        Assert.True(icon.IsEffectivelyVisible);
        Assert.NotNull(icon.Data);
        Assert.Equal(buttons["Settings"].Foreground, icon.Stroke);
        Assert.True(icon.Bounds.Width > 0);

        Assert.False(buttons["Inbox"].GetVisualDescendants().OfType<Path>().Single().IsEffectivelyVisible);
        Assert.Contains(buttons["Inbox"].GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Inbox");
        window.Close();
    });

    [Fact]
    public Task No_mark_draws_no_gap() => Ui.Run(() =>
    {
        var view = new NavRail { Title = "Demo", DataContext = Demo() };
        var window = new Window { Content = view };
        window.Show();
        Assert.DoesNotContain(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.IsVisible && t.Classes.Contains("mark"));
        window.Close();
    });
}
