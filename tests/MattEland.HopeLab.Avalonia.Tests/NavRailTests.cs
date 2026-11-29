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
        var window = new Window { Content = view, Width = 1200, Height = 600 };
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
    public Task A_bad_icon_is_refused_when_the_place_is_made_even_off_the_ui_thread() => Ui.Run(async () =>
    {
        // Reading path data needs Avalonia's renderer, which the headless session provides only to work it runs (and
        // the tasks that work starts), so this test runs inside it rather than racing the other tests for it.
        var error = Assert.Throws<ArgumentException>(() => new RailItem("notes", "Notes", "M4,6 H20 Q"));
        Assert.Contains("notes", error.Message);
        var item = await Task.Run(() => new RailItem("s", "Settings", RailIcons.Settings));
        Assert.True(item.HasIcon);
    });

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
        var window = new Window { Content = view, Width = 1200, Height = 600 };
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
        var window = new Window { Content = view, Width = 1200, Height = 600 };
        window.Show();
        Assert.DoesNotContain(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.IsVisible && t.Classes.Contains("mark"));
        window.Close();
    });

    [Fact]
    public void A_place_s_initial_is_the_first_letter_of_its_label_capitalised()
    {
        Assert.Equal("I", new RailItem("i", "inbox").Initial);
        Assert.Equal("Ü", new RailItem("u", "  übersicht").Initial);
        Assert.Equal("👩‍💻", new RailItem("dev", "👩‍💻 Dev").Initial);
        Assert.Equal("G", new RailItem("g", "#general").Initial);
        Assert.Equal("A", new RailItem("a", "(Archive)").Initial);
        Assert.Equal("2", new RailItem("y", "2026").Initial);
        Assert.Equal("#", new RailItem("h", "##").Initial);
    }

    [Theory]
    [InlineData(1200, false)]
    [InlineData(960, false)]
    [InlineData(959, true)]
    [InlineData(600, true)]
    public Task The_rail_drops_to_icons_in_a_window_narrower_than_compact_below(double width, bool compact) => Ui.Run(() =>
    {
        var view = new NavRail { Mark = "◉", Title = "Demo", DataContext = Demo() };
        var window = new Window { Content = view, Width = width, Height = 600 };
        window.Show();
        Ui.Pump();
        Assert.Equal(compact, view.IsCompact);
        Assert.Equal(compact, view.Classes.Contains(":compact"));
        var rail = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("rail"));
        Assert.Equal(compact ? 60 : 232, rail.Bounds.Width, 0.5);
        window.Close();
    });

    [Fact]
    public Task A_compact_rail_shows_icons_and_initials_with_the_labels_in_tooltips() => Ui.Run(() =>
    {
        var view = new NavRail { Mark = "◉", Title = "Demo", DataContext = Demo() };
        var window = new Window { Content = view, Width = 600, Height = 600 };
        window.Show();
        Ui.Pump();

        var shown = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text).ToList();
        // The mark stays; the name, the heading and the labels go; places with no icon show their initials.
        Assert.Contains("◉", shown);
        Assert.DoesNotContain("Demo", shown);
        Assert.DoesNotContain("Things", shown);
        Assert.DoesNotContain("Inbox", shown);
        Assert.Contains("I", shown);
        Assert.Contains("O", shown);
        Assert.Contains("T", shown);
        // A rule above every group but the first: Things, and Settings at the foot.
        Assert.Equal(2, view.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("railRule") && b.IsEffectivelyVisible));

        var buttons = view.GetLogicalDescendants().OfType<Button>().ToDictionary(b => AutomationProperties.GetName(b)!);
        Assert.Equal(4, buttons.Count);
        Assert.All(buttons, kv =>
        {
            Assert.Equal(kv.Key, ToolTip.GetTip(kv.Value));
            Assert.True(ToolTip.GetServiceEnabled(kv.Value));
            Assert.True(kv.Value.Bounds.Width <= 60);
        });
        // Settings keeps its icon, drawn alone, and no initial beside it.
        var settings = buttons["Settings"];
        Assert.True(settings.GetVisualDescendants().OfType<Path>().Single().IsEffectivelyVisible);
        Assert.DoesNotContain(settings.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible);
        window.Close();
    });

    [Fact]
    public Task A_full_rail_keeps_its_labels_and_no_button_tooltip() => Ui.Run(() =>
    {
        var view = new NavRail { Title = "Demo", DataContext = Demo() };
        var window = new Window { Content = view, Width = 1200, Height = 600 };
        window.Show();
        Ui.Pump();
        Assert.All(view.GetLogicalDescendants().OfType<Button>(), b => Assert.False(ToolTip.GetServiceEnabled(b)));
        // A label cut short still shows in full on hover: the button's tooltip being off mustn't reach it.
        Assert.All(view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("railLabel")), t =>
        {
            Assert.True(ToolTip.GetServiceEnabled(t));
            Assert.Equal(t.Text, ToolTip.GetTip(t));
        });
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBlock>(),
            t => t.Classes.Contains("railInitial") && t.IsEffectivelyVisible);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("railRule") && b.IsEffectivelyVisible);
        window.Close();
    });

    [Fact]
    public Task Resizing_the_window_moves_the_rail_between_full_and_compact() => Ui.Run(() =>
    {
        var view = new NavRail { Title = "Demo", DataContext = Demo() };
        var window = new Window { Content = view, Width = 1200, Height = 600 };
        window.Show();
        Ui.Pump();
        Assert.False(view.IsCompact);

        window.Width = 700;
        Ui.Pump();
        Assert.True(view.IsCompact);

        window.Width = 1100;
        Ui.Pump();
        Assert.False(view.IsCompact);
        window.Close();
    });

    [Fact]
    public Task Compact_below_zero_keeps_the_rail_full_and_can_be_changed_after_showing() => Ui.Run(() =>
    {
        var view = new NavRail { Title = "Demo", DataContext = Demo(), CompactBelow = 0 };
        var window = new Window { Content = view, Width = 500, Height = 600 };
        window.Show();
        Ui.Pump();
        Assert.False(view.IsCompact);

        view.CompactBelow = 800;
        Assert.True(view.IsCompact);
        Assert.Throws<ArgumentException>(() => view.CompactBelow = -1);
        Assert.Throws<ArgumentException>(() => view.CompactBelow = double.NaN);
        window.Close();
    });

    [Fact]
    public Task A_compact_rail_with_no_mark_leaves_no_gap_at_the_top() => Ui.Run(() =>
    {
        var view = new NavRail { Title = "Demo", DataContext = Demo() };
        var window = new Window { Content = view, Width = 600, Height = 600 };
        window.Show();
        Ui.Pump();
        var brand = view.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("railBrand"));
        Assert.False(brand.IsVisible);

        view.Mark = "◉";
        Assert.True(brand.IsVisible);
        window.Width = 1200;
        Ui.Pump();
        view.Mark = null;
        Assert.True(brand.IsVisible);
        window.Close();
    });

    [Fact]
    public Task Unlabelled_groups_get_a_rule_between_them_when_compact() => Ui.Run(() =>
    {
        var rail = new RailViewModel(
        [
            new RailGroup("", [new RailItem("a", "A")]),
            new RailGroup("", [new RailItem("b", "B")]),
        ]);
        var view = new NavRail { Mark = "◉", DataContext = rail };
        var window = new Window { Content = view, Width = 600, Height = 600 };
        window.Show();
        Ui.Pump();
        Assert.Single(view.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("railRule") && b.IsEffectivelyVisible);
        window.Close();
    });

    [Fact]
    public Task A_rail_taken_out_of_its_window_is_full_again() => Ui.Run(() =>
    {
        var view = new NavRail { Title = "Demo", DataContext = Demo() };
        var window = new Window { Content = view, Width = 600, Height = 600 };
        window.Show();
        Ui.Pump();
        Assert.True(view.IsCompact);

        window.Content = null;
        Assert.False(view.IsCompact);
        window.Close();
    });
}
