using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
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
        try
        {
            Ui.Pump();
            Assert.True(Reddish(window) > 0, "an active spinner draws its arc");

            spinner.IsActive = false;
            Ui.Pump();
            await Task.Yield();
            Assert.Equal(0, Reddish(window));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task A_line_too_thick_for_its_size_still_draws_a_ring() => Ui.Run(() =>
    {
        var spinner = new BusySpinner { Width = 14, Height = 14, Thickness = 40, Foreground = Brushes.Red };
        var window = new Window { Width = 40, Height = 40, Background = Brushes.White, Content = spinner };
        window.Show();
        try
        {
            Ui.Pump();
            Assert.True(Reddish(window) > 0, "the line is held to half the size, so the arc still shows");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task It_stops_asking_for_frames_while_a_parent_hides_it_and_starts_again_when_shown() => Ui.Run(async () =>
    {
        var spinner = new BusySpinner();
        var panel = new Border { Child = spinner };
        var window = new Window { Width = 60, Height = 60, Content = panel };
        window.Show();
        try
        {
            Ui.Pump();
            Assert.True(spinner.IsAskingForFrames);

            panel.IsVisible = false;
            await Frames();
            Assert.False(spinner.IsAskingForFrames);

            panel.IsVisible = true;
            await Task.Delay(BusySpinner.HiddenRecheck * 2);
            await Frames();
            Assert.True(spinner.IsAskingForFrames);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task Moved_to_another_window_it_turns_there() => Ui.Run(async () =>
    {
        var spinner = new BusySpinner();
        var first = new Window { Width = 60, Height = 60, Content = spinner };
        var second = new Window { Width = 60, Height = 60 };
        first.Show();
        second.Show();
        try
        {
            Ui.Pump();
            Assert.True(spinner.IsAskingForFrames);

            // Taken away with a frame still asked of the first window, which then closes without giving it.
            first.Content = null;
            first.Close();
            Assert.False(spinner.IsAskingForFrames);

            second.Content = spinner;
            Ui.Pump();
            Assert.True(spinner.IsAskingForFrames);
            var before = spinner.Turn;
            await Frames();
            Assert.NotEqual(before, spinner.Turn);
        }
        finally
        {
            second.Close();
        }
    });

    [Fact]
    public Task Screen_readers_hear_a_busy_progress_bar_only_while_it_turns() => Ui.Run(() =>
    {
        var spinner = new BusySpinner();
        var window = new Window { Content = spinner };
        window.Show();
        try
        {
            var peer = ControlAutomationPeer.CreatePeerForElement(spinner);

            Assert.Equal(AutomationControlType.ProgressBar, peer.GetAutomationControlType());
            Assert.Equal("Busy", peer.GetName());
            Assert.True(peer.IsControlElement());
            Assert.Equal("Busy", AutomationProperties.GetItemStatus(spinner));

            spinner.IsActive = false;
            Assert.False(peer.IsControlElement());
            Assert.Equal("Done", AutomationProperties.GetItemStatus(spinner));

            AutomationProperties.SetName(spinner, "Checking files");
            Assert.Equal("Checking files", peer.GetName());
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Lets a few rendered frames go by.</summary>
    private static async Task Frames()
    {
        for (var i = 0; i < 6; i++)
        {
            Ui.Pump();
            await Task.Delay(20);
        }
    }

    private static int Reddish(Window window)
    {
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        using var stream = new MemoryStream();
        frame!.Save(stream, PngBitmapEncoderOptions.Default);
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
