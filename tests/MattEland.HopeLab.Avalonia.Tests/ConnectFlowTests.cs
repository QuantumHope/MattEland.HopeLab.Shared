using Avalonia.Controls;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using MattEland.HopeLab.Avalonia.Connect;
using MattEland.HopeLab.Common;

namespace MattEland.HopeLab.Avalonia.Tests;

public sealed class MemoryStore : IServerAddressStore
{
    public string? ServerAddress { get; set; }
    public int Saves { get; private set; }
    public string? SaveProblem { get; set; }

    public string? Save()
    {
        Saves++;
        return SaveProblem;
    }
}

public sealed record FakeSession(Uri Origin, bool SignedIn);

/// <summary>Answers each origin as told; anything not told is unreachable.</summary>
public sealed class FakeOpener : IServerOpener<FakeSession>
{
    public Dictionary<string, Func<Uri, OpenResult<FakeSession>>> Answers { get; } = [];
    public List<Uri> Tried { get; } = [];

    /// <summary>When set, each check waits for it, so a test can act while a check is still running.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public async Task<OpenResult<FakeSession>> OpenAsync(Uri origin, CancellationToken cancellationToken)
    {
        Tried.Add(origin);
        if (Gate is { } gate) await gate.Task.WaitAsync(cancellationToken);
        return await Task.FromResult(Answers.TryGetValue(origin.ToString(), out var answer)
            ? answer(origin)
            : OpenResult<FakeSession>.Unreachable($"{origin.Host} didn't answer."));
    }

    public FakeOpener Opens(string origin) => Set(origin, o => OpenResult<FakeSession>.Opened(new FakeSession(o, true)));

    public FakeOpener WantsSignIn(string origin) => Set(origin, o => OpenResult<FakeSession>.NeedsSignIn(new FakeSession(o, false)));

    public FakeOpener Refuses(string origin) => Set(origin, _ => OpenResult<FakeSession>.Refused("That isn't a server this app can use."));

    public FakeOpener Throws(string origin, Exception e) => Set(origin, _ => throw e);

    private FakeOpener Set(string origin, Func<Uri, OpenResult<FakeSession>> answer)
    {
        Answers[origin] = answer;
        return this;
    }
}

public sealed class ConnectFlowTests
{
    private const string Home = "https://home.example.test/";
    private const string Lab = "https://lab.example.test/";

    private static ConnectOptions Options(bool offline = false, bool presets = false) => new()
    {
        ServerName = "Demo",
        Example = "demo.your-tailnet.ts.net",
        OffersOffline = offline,
        Presets = presets ? [new ServerPreset("Everyday", new Uri(Home)), new ServerPreset("Trying things", new Uri(Lab))] : [],
    };

    private static (ConnectFlow<FakeSession> Flow, MemoryStore Store, FakeOpener Opener) Make(string? saved = null,
        bool offline = false, bool presets = false)
    {
        var store = new MemoryStore { ServerAddress = saved };
        var opener = new FakeOpener();
        return (new ConnectFlow<FakeSession>(Options(offline, presets), store, opener), store, opener);
    }

    private static Task Run(ReactiveUI.ReactiveCommand<System.Reactive.Unit, System.Reactive.Unit> command) =>
        command.Execute().ToTask();

    [Fact]
    public Task Nothing_saved_asks_for_a_server() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make();
        await flow.StartAsync();
        Assert.True(flow.ShowsConnect);
        Assert.Empty(opener.Tried);
        Assert.Equal("Connect to Demo", flow.ConnectTitle);
        Assert.False(flow.CanCancel);
    });

    [Fact]
    public Task A_saved_server_that_answers_opens_the_main_screens() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make(Home);
        opener.Opens(Home);
        FakeSession? opened = null;
        flow.Opened += (s, _) => opened = s;
        await flow.StartAsync();
        Assert.True(flow.ShowsMain);
        Assert.Equal(new Uri(Home), opened!.Origin);
        Assert.Same(opened, flow.Session);
        Assert.Equal(0, store.Saves);
    });

    [Fact]
    public Task A_saved_server_that_is_down_asks_again_with_the_reason() => Ui.Run(async () =>
    {
        var (flow, _, _) = Make(Home);
        await flow.StartAsync();
        Assert.True(flow.ShowsConnect);
        Assert.Equal("home.example.test didn't answer.", flow.ConnectProblem);
        Assert.Equal(Home, flow.AddressText);
    });

    [Fact]
    public Task With_offline_on_a_down_server_offers_to_try_again() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make(Home, offline: true);
        await flow.StartAsync();
        Assert.True(flow.ShowsOffline);
        Assert.Equal("Demo isn't answering", flow.OfflineTitle);

        opener.Opens(Home);
        await Run(flow.RetryCommand);
        Assert.True(flow.ShowsMain);
    });

    [Fact]
    public Task Offline_still_sends_a_refusal_to_the_connect_screen() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make(Home, offline: true);
        opener.Refuses(Home);
        await flow.StartAsync();
        Assert.True(flow.ShowsConnect);
        Assert.Equal("That isn't a server this app can use.", flow.ConnectProblem);
    });

    [Fact]
    public Task Connecting_saves_the_origin_only_once_it_answers() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make();
        await flow.StartAsync();

        flow.AddressText = "home.example.test/some/page";
        await Run(flow.ConnectCommand);
        Assert.True(flow.ShowsConnect);
        Assert.Null(store.ServerAddress);

        opener.Opens(Home);
        await Run(flow.ConnectCommand);
        Assert.True(flow.ShowsMain);
        Assert.Equal(Home, store.ServerAddress);
        Assert.Equal(1, store.Saves);
    });

    [Theory]
    [InlineData("", "Type Demo's address, such as demo.your-tailnet.ts.net.")]
    [InlineData("ftp://x.test", "That doesn't look like a server address. It's usually like demo.your-tailnet.ts.net.")]
    [InlineData("https://me:pw@x.test", "Leave the name and password out of the address. Demo signs you in itself.")]
    public Task A_bad_address_says_why_without_trying_it(string typed, string problem) => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make();
        await flow.StartAsync();
        flow.AddressText = typed;
        await Run(flow.ConnectCommand);
        Assert.Equal(problem, flow.ConnectProblem);
        Assert.Empty(opener.Tried);

        flow.AddressText = "x";
        Assert.Null(flow.ConnectProblem);
    });

    [Fact]
    public Task A_save_that_fails_still_connects_and_says_so() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make();
        store.SaveProblem = "Disk full.";
        opener.Opens(Home);
        flow.AddressText = Home;
        await Run(flow.ConnectCommand);
        Assert.True(flow.ShowsMain);
        Assert.Equal("Disk full.", flow.SaveProblem);
    });

    [Fact]
    public Task An_opener_that_throws_is_shown_not_crashed() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make();
        opener.Throws(Home, new HttpRequestException("No route to host"));
        flow.AddressText = Home;
        await Run(flow.ConnectCommand);
        Assert.Equal("Demo at home.example.test couldn't be reached: No route to host", flow.ConnectProblem);

        opener.Throws(Home, new InvalidDataException("Not JSON"));
        await Run(flow.ConnectCommand);
        Assert.Equal("Demo at home.example.test couldn't be opened: Not JSON", flow.ConnectProblem);
    });

    [Fact]
    public Task A_server_that_wants_a_sign_in_hands_over_then_opens() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make();
        opener.WantsSignIn(Home);
        flow.AddressText = Home;
        await Run(flow.ConnectCommand);
        Assert.True(flow.ShowsSignIn);
        Assert.False(flow.PendingSignIn!.SignedIn);
        Assert.Equal(Home, store.ServerAddress);

        flow.SignInFailed("The browser was closed.");
        Assert.Equal("The browser was closed.", flow.SignInProblem);

        string? notice = null;
        flow.Opened += (_, n) => notice = n;
        flow.CompleteSignIn(new FakeSession(new Uri(Home), true), "Welcome back.");
        Assert.True(flow.ShowsMain);
        Assert.True(flow.Session!.SignedIn);
        Assert.Null(flow.SignInProblem);
        Assert.Equal("Welcome back.", notice);

        flow.SignedOut();
        Assert.True(flow.ShowsSignIn);
        Assert.Null(flow.Session);
    });

    [Fact]
    public Task Change_server_can_be_cancelled_back_to_the_open_screens() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make(Home);
        opener.Opens(Home);
        await flow.StartAsync();
        flow.ShowConnect();
        Assert.True(flow.ShowsConnect);
        Assert.True(flow.CanCancel);
        Assert.Equal("Change server", flow.ConnectTitle);
        await Run(flow.CancelCommand);
        Assert.True(flow.ShowsMain);
    });

    [Fact]
    public Task A_sign_in_backed_out_of_is_handed_back_to_release() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make(Home);
        opener.Opens(Home).WantsSignIn(Lab);
        var dropped = new List<FakeSession>();
        flow.Dropped += dropped.Add;
        await flow.StartAsync();
        var open = flow.Session;

        flow.ShowConnect();
        flow.AddressText = Lab;
        await Run(flow.ConnectCommand);
        var waiting = flow.PendingSignIn;
        Assert.NotNull(waiting);
        Assert.Empty(dropped);

        await Run(flow.CancelCommand);
        Assert.Same(waiting, Assert.Single(dropped));
        Assert.Same(open, flow.Session);
    });

    [Fact]
    public Task A_sign_in_that_completes_is_never_dropped() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make(Lab);
        opener.WantsSignIn(Lab);
        var dropped = new List<FakeSession>();
        flow.Dropped += dropped.Add;
        await flow.StartAsync();

        flow.CompleteSignIn(flow.PendingSignIn! with { SignedIn = true });
        Assert.True(flow.ShowsMain);
        // The half-made session gave way to the signed-in one, so it is the app's to let go.
        Assert.Single(dropped);

        flow.SignedOut(flow.Session);
        flow.CompleteSignIn(flow.PendingSignIn!);
        Assert.Single(dropped);
    });

    [Fact]
    public Task Presets_fill_the_address_and_typing_never_changes_the_pick() => Ui.Run(() =>
    {
        var (flow, _, _) = Make(presets: true);
        Assert.Equal(3, flow.Choices.Count);
        Assert.Equal("Everyday", flow.Choice!.Name);
        Assert.Equal(Home, flow.AddressText);
        Assert.False(flow.ShowsAddressBox);

        flow.Choice = flow.Choices[1];
        Assert.Equal(Lab, flow.AddressText);

        flow.Choice = flow.Choices[2];
        Assert.True(flow.ShowsAddressBox);
        Assert.Equal(Lab, flow.AddressText);
        // Typed a character at a time, a custom port's address passes through a preset's host on the way.
        foreach (var typed in new[] { "home.example.test", "home.example.test:8443" })
        {
            flow.AddressText = typed;
            Assert.True(flow.Choice!.IsCustom);
            Assert.True(flow.ShowsAddressBox);
        }
    });

    [Fact]
    public Task A_custom_address_that_is_a_preset_shows_as_that_preset_next_time() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make(presets: true);
        opener.Opens(Home);
        flow.Choice = flow.Choices[2];
        flow.AddressText = "HOME.example.test";
        await Run(flow.ConnectCommand);
        Assert.True(flow.ShowsMain);

        flow.ShowConnect();
        Assert.Equal("Everyday", flow.Choice!.Name);
        Assert.False(flow.ShowsAddressBox);
    });

    [Fact]
    public Task A_saved_preset_address_selects_its_preset() => Ui.Run(() =>
    {
        var (flow, _, _) = Make(saved: Lab, presets: true);
        Assert.Equal("Trying things", flow.Choice!.Name);
        var (custom, _, _) = Make(saved: "https://other.example.test/", presets: true);
        Assert.True(custom.Choice!.IsCustom);
        Assert.True(custom.ShowsAddressBox);
    });

    [Fact]
    public Task Root_only_apps_refuse_a_pasted_page() => Ui.Run(async () =>
    {
        var store = new MemoryStore();
        var opener = new FakeOpener().Opens(Home);
        var flow = new ConnectFlow<FakeSession>(new ConnectOptions { ServerName = "Demo", AddressRules = ServerAddressRules.RootOnly },
            store, opener);
        flow.AddressText = Home + "page";
        await Run(flow.ConnectCommand);
        Assert.Equal("Use the server's own address, without a page after it, such as server.your-tailnet.ts.net.", flow.ConnectProblem);
    });
    [Fact]
    public Task Cancelling_drops_the_answer_of_a_check_still_running() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make(Home);
        opener.Opens(Home).Opens(Lab);
        await flow.StartAsync();
        var first = flow.Session;

        flow.ShowConnect();
        flow.AddressText = Lab;
        opener.Gate = new TaskCompletionSource();
        var running = flow.ConnectCommand.Execute().ToTask();
        await Run(flow.CancelCommand);
        opener.Gate.SetResult();
        await running;

        Assert.True(flow.ShowsMain);
        Assert.Same(first, flow.Session);
        Assert.Equal(new Uri(Home), flow.Origin);
        Assert.Null(flow.ConnectProblem);
        Assert.Equal(Home, store.ServerAddress);
    });

    [Fact]
    public Task Cancelling_a_new_servers_sign_in_goes_back_to_the_open_one() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make(Home);
        opener.Opens(Home).WantsSignIn(Lab);
        await flow.StartAsync();
        var first = flow.Session;

        flow.ShowConnect();
        flow.AddressText = Lab;
        await Run(flow.ConnectCommand);
        Assert.True(flow.ShowsSignIn);
        Assert.Equal(new Uri(Lab), flow.Origin);

        await Run(flow.CancelCommand);
        Assert.True(flow.ShowsMain);
        Assert.Same(first, flow.Session);
        Assert.Equal(new Uri(Home), flow.Origin);
        Assert.Null(flow.PendingSignIn);
    });

    [Fact]
    public Task A_new_server_is_kept_only_once_it_opens_when_another_is_open() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make(Home);
        opener.Opens(Home).WantsSignIn(Lab);
        await flow.StartAsync();

        flow.ShowConnect();
        flow.AddressText = Lab;
        await Run(flow.ConnectCommand);
        Assert.True(flow.ShowsSignIn);
        Assert.Equal(Home, store.ServerAddress);

        // Backing out keeps the server that works for next time.
        await Run(flow.CancelCommand);
        Assert.Equal(Home, store.ServerAddress);

        // Signing in to the new one keeps it.
        flow.ShowConnect();
        flow.AddressText = Lab;
        await Run(flow.ConnectCommand);
        flow.CompleteSignIn(flow.PendingSignIn! with { SignedIn = true });
        Assert.True(flow.ShowsMain);
        Assert.Equal(Lab, store.ServerAddress);
    });

    [Fact]
    public Task A_first_server_that_wants_a_sign_in_is_kept_straight_away() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make();
        opener.WantsSignIn(Lab);
        await flow.StartAsync();

        flow.AddressText = Lab;
        await Run(flow.ConnectCommand);
        Assert.True(flow.ShowsSignIn);
        Assert.Equal(Lab, store.ServerAddress);
    });

    [Fact]
    public Task Change_server_drops_a_try_again_still_running() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make(Home, offline: true);
        await flow.StartAsync();
        Assert.True(flow.ShowsOffline);

        opener.Opens(Home);
        opener.Gate = new TaskCompletionSource();
        var running = flow.RetryCommand.Execute().ToTask();
        flow.ShowConnect();
        Assert.True(flow.ShowsConnect);
        Assert.False(flow.IsChecking);

        opener.Gate.SetResult();
        await running;
        Assert.True(flow.ShowsConnect);
        Assert.Null(flow.Session);
    });

    [Fact]
    public Task Cancelling_change_server_from_the_offline_screen_goes_back_to_it() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make(Home, offline: true);
        opener.Opens(Home);
        await flow.StartAsync();
        flow.WentOffline();

        flow.ShowConnect();
        Assert.True(flow.CanCancel);
        await Run(flow.CancelCommand);
        Assert.True(flow.ShowsOffline);

        // From the main screens, Cancel still goes back to them.
        await Run(flow.RetryCommand);
        flow.ShowConnect();
        await Run(flow.CancelCommand);
        Assert.True(flow.ShowsMain);
    });

    [Fact]
    public Task Try_again_tries_the_server_that_stopped_answering() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make(Home);
        opener.Opens(Home).WantsSignIn(Lab);
        await flow.StartAsync();
        flow.ShowConnect();
        flow.AddressText = Lab;
        await Run(flow.ConnectCommand);

        flow.WentOffline();
        opener.Tried.Clear();
        await Run(flow.RetryCommand);
        Assert.Equal(new Uri(Lab), Assert.Single(opener.Tried));
        Assert.True(flow.ShowsSignIn);
        Assert.Equal(Home, store.ServerAddress);
    });

    [Fact]
    public Task An_opener_that_throws_after_being_stopped_says_nothing() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make(Home);
        opener.Opens(Home);
        await flow.StartAsync();

        flow.ShowConnect();
        flow.AddressText = Lab;
        opener.Throws(Lab, new ObjectDisposedException("client"));
        opener.Gate = new TaskCompletionSource();
        var running = flow.ConnectCommand.Execute().ToTask();
        await Run(flow.CancelCommand);
        opener.Gate.SetResult();
        await running;

        Assert.True(flow.ShowsMain);
        Assert.Null(flow.ConnectProblem);
    });

    [Fact]
    public Task Showing_connect_again_refills_the_picked_presets_address() => Ui.Run(async () =>
    {
        var (flow, store, _) = Make(presets: true);
        flow.AddressText = "";
        flow.ShowConnect();
        Assert.Equal("Everyday", flow.Choice!.Name);
        Assert.Equal(Home, flow.AddressText);
        Assert.Null(store.ServerAddress);
    });

    [Fact]
    public Task Change_server_from_an_offline_start_can_go_back_to_it() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make(Home, offline: true);
        await flow.StartAsync();
        Assert.True(flow.ShowsOffline);
        Assert.Null(flow.Session);

        flow.ShowConnect();
        Assert.True(flow.CanCancel);
        Assert.Equal("Change server", flow.ConnectTitle);

        // Even after trying a server that wants a sign-in, Cancel goes back to the one that wasn't answering.
        opener.WantsSignIn(Lab);
        flow.AddressText = Lab;
        await Run(flow.ConnectCommand);
        Assert.True(flow.ShowsSignIn);
        Assert.Equal(Home, store.ServerAddress);
        await Run(flow.CancelCommand);
        Assert.True(flow.ShowsOffline);
        Assert.Equal(new Uri(Home), flow.Origin);

        opener.Opens(Home);
        opener.Tried.Clear();
        await Run(flow.RetryCommand);
        Assert.Equal(new Uri(Home), Assert.Single(opener.Tried));
        Assert.True(flow.ShowsMain);
        Assert.Equal(Home, store.ServerAddress);
    });

    [Fact]
    public Task A_new_server_going_offline_during_its_sign_in_cancels_back_to_the_open_one() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make(Home, offline: true);
        opener.Opens(Home).WantsSignIn(Lab);
        await flow.StartAsync();
        var open = flow.Session;

        flow.ShowConnect();
        flow.AddressText = Lab;
        await Run(flow.ConnectCommand);
        flow.WentOffline();
        Assert.True(flow.ShowsOffline);

        flow.ShowConnect();
        await Run(flow.CancelCommand);
        Assert.True(flow.ShowsMain);
        Assert.Same(open, flow.Session);
        Assert.Equal(new Uri(Home), flow.Origin);
        Assert.Equal(Home, store.ServerAddress);
    });

    [Fact]
    public Task Every_failed_save_is_reported() => Ui.Run(async () =>
    {
        var (flow, store, opener) = Make();
        opener.Opens(Home).Opens(Lab);
        store.SaveProblem = "The disk is read-only.";
        var reports = 0;
        flow.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(flow.SaveProblem)) reports++; };

        flow.AddressText = Home;
        await Run(flow.ConnectCommand);
        flow.ShowConnect();
        flow.AddressText = Lab;
        await Run(flow.ConnectCommand);
        Assert.Equal(2, reports);
        Assert.Equal("The disk is read-only.", flow.SaveProblem);
    });

    [Fact]
    public Task A_first_connect_with_nothing_saved_has_no_cancel() => Ui.Run(async () =>
    {
        var (flow, _, _) = Make();
        await flow.StartAsync();
        Assert.True(flow.ShowsConnect);
        Assert.False(flow.CanCancel);
        await Run(flow.CancelCommand);
        Assert.True(flow.ShowsConnect);
    });

    [Fact]
    public Task An_error_in_the_apps_open_handler_shows_on_the_connect_screen() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make();
        opener.Opens(Home);
        flow.Opened += (_, _) => throw new IOException("the data folder is read-only");
        await flow.StartAsync();

        flow.AddressText = Home;
        // A button's command hands the error to ThrownExceptions; awaiting Execute here still sees it.
        await Assert.ThrowsAsync<IOException>(() => Run(flow.ConnectCommand));
        // ThrownExceptions reaches the flow through ReactiveUI's scheduler, which can be after the awaited Execute has
        // already failed: wait for it rather than race it.
        for (var waited = 0; flow.ConnectProblem is null && waited < 200; waited++)
        {
            Ui.Pump();
            await Task.Delay(10);
        }

        Assert.True(flow.ShowsConnect);
        Assert.False(flow.IsChecking);
        Assert.Contains("the data folder is read-only", flow.ConnectProblem);
    });

    [Fact]
    public Task Going_offline_while_open_shows_the_offline_screen_and_try_again_reopens() => Ui.Run(async () =>
    {
        var (flow, _, opener) = Make(Home);
        opener.Opens(Home);
        await flow.StartAsync();
        var opens = 0;
        flow.Opened += (_, _) => opens++;

        flow.WentOffline("The page didn't load.");
        Assert.True(flow.ShowsOffline);
        Assert.Equal("The page didn't load.", flow.OfflineText);

        await Run(flow.RetryCommand);
        Assert.True(flow.ShowsMain);
        Assert.Equal(1, opens);
    });

    [Fact]
    public Task Picking_another_server_puts_the_caret_in_the_address_box() => Ui.Run(async () =>
    {
        var (flow, _, _) = Make(presets: true);
        await flow.StartAsync();
        var view = new MattEland.HopeLab.Avalonia.Connect.Views.ConnectView { DataContext = flow };
        var window = new global::Avalonia.Controls.Window { Width = 900, Height = 640, Content = view };
        window.Show();
        Ui.Pump();
        var address = view.FindControl<TextBox>("Address")!;
        Assert.False(address.IsFocused);

        flow.Choice = flow.Choices[^1];
        Ui.Pump();

        Assert.True(address.IsFocused);
        window.Close();
    });
}
