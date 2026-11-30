using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using MattEland.HopeLab.Avalonia.Busy;
using MattEland.HopeLab.Themes;

namespace MattEland.HopeLab.Avalonia.Tests;

public sealed class BusySpinnerTests
{
    [Fact]
    public Task Every_theme_has_the_keys_the_spinner_draws_with() => Ui.Run(() =>
    {
        // On the UI thread: a theme's resources are Avalonia objects.
        foreach (var theme in ThemeCatalog.All)
        {
            var resources = theme.CreateResources();
            var missing = BusySpinner.ThemeKeys.Where(k => !resources.TryGetResource(k, null, out _)).ToList();
            Assert.True(missing.Count == 0, $"{theme.Id} has no {string.Join(", ", missing)}");
        }
    });

    [Fact]
    public Task It_is_small_by_default_and_takes_the_size_it_is_given() => Ui.Run(() =>
    {
        var plain = new BusySpinner();
        plain.Measure(new Size(100, 100));
        Assert.Equal(new Size(BusySpinner.DefaultSize, BusySpinner.DefaultSize), plain.DesiredSize);

        var big = new BusySpinner { Width = 40, Height = 40 };
        big.Measure(new Size(100, 100));
        Assert.Equal(new Size(40, 40), big.DesiredSize);
    });

    [Fact]
    public Task It_draws_an_arc_while_active_and_nothing_when_switched_off() => Ui.Run(async () =>
    {
        var spinner = new BusySpinner { Width = 40, Height = 40, Foreground = Brushes.Red };
        var window = new Window { Width = 60, Height = 60, Background = Brushes.White, Content = spinner };
        window.Show();
        Ui.Pump();

        Assert.True(Reddish(window) > 0, "an active spinner draws its arc");

        spinner.IsActive = false;
        Ui.Pump();
        await Task.Yield();
        Assert.Equal(0, Reddish(window));
        window.Close();
    });

    [Fact]
    public Task Screen_readers_hear_a_busy_progress_bar_only_while_it_turns() => Ui.Run(() =>
    {
        var spinner = new BusySpinner();
        var window = new Window { Content = spinner };
        window.Show();
        var peer = ControlAutomationPeer.CreatePeerForElement(spinner);

        Assert.Equal(AutomationControlType.ProgressBar, peer.GetAutomationControlType());
        Assert.Equal("Busy", peer.GetName());
        Assert.True(peer.IsControlElement());

        spinner.IsActive = false;
        Assert.False(peer.IsControlElement());

        AutomationProperties.SetName(spinner, "Checking CORA");
        Assert.Equal("Checking CORA", peer.GetName());
        window.Close();
    });

    private static int Reddish(Window window)
    {
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        using var stream = new MemoryStream();
        frame!.Save(stream);
        stream.Position = 0;
        using var bitmap = SkiaSharp.SKBitmap.Decode(stream);
        var count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var p = bitmap.GetPixel(x, y);
                if (p.Red > 180 && p.Green < 90 && p.Blue < 90)
                {
                    count++;
                }
            }
        }

        return count;
    }
}
