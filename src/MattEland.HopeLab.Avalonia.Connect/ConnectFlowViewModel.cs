using Unit = System.Reactive.Unit;
using System.Reactive.Linq;
using MattEland.HopeLab.Avalonia.ViewModels;
using MattEland.HopeLab.Common;
using ReactiveUI;

namespace MattEland.HopeLab.Avalonia.Connect;

/// <summary>One line in the connect screen's server list: a preset, or "Another server" for typing one.</summary>
public sealed record ServerChoice(string Name, string? Description, ServerPreset? Preset)
{
    public bool IsCustom => Preset is null;
    public bool HasDescription => Description is not null;
}

/// <summary>
/// The connect flow's screens, without the session type, for the shared views to bind to. Use
/// <see cref="ConnectFlow{TSession}"/>.
/// </summary>
public abstract class ConnectFlowViewModel : ViewModelBase
{
    private ConnectScreen _screen = ConnectScreen.Starting;
    private string _addressText = "";
    private ServerChoice? _choice;
    private string? _connectProblem;
    private string? _signInProblem;
    private bool _isChecking;
    private string _offlineTitle = "";
    private string _offlineText = "";
    private string? _saveProblem;

    protected ConnectFlowViewModel(ConnectOptions options)
    {
        Options = options;
        Choices = options.Presets.Count == 0
            ? []
            : options.Presets.Select(p => new ServerChoice(p.Name, p.Description ?? p.Origin.Host, p))
                .Append(new ServerChoice("Another server", "Type its address", null))
                .ToList();
    }

    public ConnectOptions Options { get; }

    public ConnectScreen Screen
    {
        get => _screen;
        protected set
        {
            this.RaiseAndSetIfChanged(ref _screen, value);
            this.RaisePropertyChanged(nameof(ShowsStarting));
            this.RaisePropertyChanged(nameof(ShowsConnect));
            this.RaisePropertyChanged(nameof(ShowsSignIn));
            this.RaisePropertyChanged(nameof(ShowsOffline));
            this.RaisePropertyChanged(nameof(ShowsMain));
        }
    }

    public bool ShowsStarting => Screen == ConnectScreen.Starting;
    public bool ShowsConnect => Screen == ConnectScreen.Connect;
    public bool ShowsSignIn => Screen == ConnectScreen.SignIn;
    public bool ShowsOffline => Screen == ConnectScreen.Offline;
    public bool ShowsMain => Screen == ConnectScreen.Main;

    public string ProductName => Options.Product;
    public string? Mark => Options.Mark;
    public bool HasMark => Options.Mark is not null;
    public string Example => Options.Example;

    /// <summary>The presets plus "Another server"; empty when the app offers none, and then only the box shows.</summary>
    public IReadOnlyList<ServerChoice> Choices { get; }

    public bool HasChoices => Choices.Count > 0;

    /// <summary>The line picked in the server list. Picking a preset fills the address in.</summary>
    public ServerChoice? Choice
    {
        get => _choice;
        set
        {
            if (value == _choice) return;
            this.RaiseAndSetIfChanged(ref _choice, value);
            this.RaisePropertyChanged(nameof(ShowsAddressBox));
            if (value?.Preset is { } preset)
            {
                SetAddress(preset.Origin.ToString());
            }

            ConnectProblem = null;
        }
    }

    /// <summary>Whether the address box shows: always without presets, else only for "Another server".</summary>
    public bool ShowsAddressBox => !HasChoices || Choice?.IsCustom == true;

    /// <summary>
    /// The address box. Typing never changes <see cref="Choice"/>: an address on its way to a custom port can pass
    /// through a preset's host, and the box must not vanish under the caret. The choice follows the address only when
    /// the screen opens (<see cref="ShowAddress"/>).
    /// </summary>
    public string AddressText
    {
        get => _addressText;
        set
        {
            SetAddress(value);
            ConnectProblem = null;
        }
    }

    /// <summary>Fills the box with an address and picks the line it is: its preset, or "Another server".</summary>
    protected void ShowAddress(string? address)
    {
        SetAddress(address ?? "");
        ConnectProblem = null;
        if (!HasChoices) return;
        var choice = string.IsNullOrWhiteSpace(address) ? Choices[0] : ChoiceFor(address);
        // A preset always brings its own address, also when it was already the line picked.
        if (choice?.Preset is { } preset) SetAddress(preset.Origin.ToString());
        if (choice == _choice)
        {
            return;
        }

        _choice = choice;
        this.RaisePropertyChanged(nameof(Choice));
        this.RaisePropertyChanged(nameof(ShowsAddressBox));
    }

    private void SetAddress(string value) => this.RaiseAndSetIfChanged(ref _addressText, value, nameof(AddressText));

    /// <summary>The preset an address is, however it was typed, or "Another server".</summary>
    protected ServerChoice? ChoiceFor(string? address)
    {
        if (!HasChoices) return null;
        var origin = ServerAddress.Parse(address, Options.AddressRules);
        return Choices.FirstOrDefault(c => c.Preset is { } p && ServerAddress.SameOrigin(p.Origin, origin))
               ?? Choices[^1];
    }

    public string? ConnectProblem
    {
        get => _connectProblem;
        protected set
        {
            this.RaiseAndSetIfChanged(ref _connectProblem, value);
            this.RaisePropertyChanged(nameof(HasConnectProblem));
        }
    }

    public bool HasConnectProblem => ConnectProblem is not null;

    /// <summary>Why the last sign-in didn't work, for the app's sign-in screen, or null.</summary>
    public string? SignInProblem
    {
        get => _signInProblem;
        protected set
        {
            this.RaiseAndSetIfChanged(ref _signInProblem, value);
            this.RaisePropertyChanged(nameof(HasSignInProblem));
        }
    }

    public bool HasSignInProblem => SignInProblem is not null;

    public bool IsChecking
    {
        get => _isChecking;
        protected set
        {
            this.RaiseAndSetIfChanged(ref _isChecking, value);
            this.RaisePropertyChanged(nameof(ConnectLabel));
            this.RaisePropertyChanged(nameof(RetryLabel));
        }
    }

    public string ConnectLabel => IsChecking ? "Checking…" : "Connect";
    public string RetryLabel => IsChecking ? "Checking…" : "Try again";

    /// <summary>True when the app's screens are open behind the connect screen, so it can be cancelled.</summary>
    public abstract bool CanCancel { get; }

    public string ConnectTitle => CanCancel ? "Change server" : $"Connect to {Options.ServerName}";

    public string ConnectIntro => Options.Intro
        ?? $"Type your {Options.ServerName} server's address once and the app opens from there every time.";

    public string OfflineTitle
    {
        get => _offlineTitle;
        protected set => this.RaiseAndSetIfChanged(ref _offlineTitle, value);
    }

    public string OfflineText
    {
        get => _offlineText;
        protected set => this.RaiseAndSetIfChanged(ref _offlineText, value);
    }

    /// <summary>
    /// Why the address couldn't be kept for next time, or null; an app shows it on Settings. Each failed save raises a
    /// change, even with the same message as the last, so the app can say so again.
    /// </summary>
    public string? SaveProblem
    {
        get => _saveProblem;
        protected set
        {
            _saveProblem = value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(HasSaveProblem));
        }
    }

    public bool HasSaveProblem => SaveProblem is not null;

    public abstract ReactiveCommand<Unit, Unit> ConnectCommand { get; }
    public abstract ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public abstract ReactiveCommand<Unit, Unit> RetryCommand { get; }
    public abstract ReactiveCommand<Unit, Unit> ChangeServerCommand { get; }

    /// <summary>What's wrong with a typed address, in a sentence.</summary>
    public string Describe(ServerAddressProblem problem) => problem switch
    {
        ServerAddressProblem.Empty => $"Type {Options.ServerName}'s address, such as {Options.Example}.",
        ServerAddressProblem.WithSignIn =>
            $"Leave the name and password out of the address. {Options.ServerName} signs you in itself.",
        ServerAddressProblem.NotRoot =>
            $"Use the server's own address, without a page after it, such as {Options.Example}.",
        _ => $"That doesn't look like a server address. It's usually like {Options.Example}.",
    };
}

/// <summary>
/// The whole connect flow for an app whose session is <typeparamref name="TSession"/>: at start-up a saved address is
/// tried; when it opens, <see cref="Opened"/> fires and the main screens show. When nothing is saved, or the server
/// refuses, the connect screen asks. When the server wants a sign-in, the app's sign-in screen shows until the app
/// calls <see cref="CompleteSignIn"/>. An address is saved only once its server answers.
/// </summary>
public sealed class ConnectFlow<TSession> : ConnectFlowViewModel
    where TSession : class
{
    private readonly IServerAddressStore _store;
    private readonly IServerOpener<TSession> _opener;
    private CancellationTokenSource? _attempt;
    private TSession? _session;
    private TSession? _pendingSignIn;
    private Uri? _origin;
    private Uri? _sessionOrigin;
    private bool _saveOnOpen;
    private ConnectScreen _cancelTo = ConnectScreen.Main;
    private Uri? _offlineOrigin;

    public ConnectFlow(ConnectOptions options, IServerAddressStore store, IServerOpener<TSession> opener) : base(options)
    {
        _store = store;
        _opener = opener;
        ShowAddress(store.ServerAddress);

        var idle = this.WhenAnyValue(x => x.IsChecking, c => !c);
        ConnectCommand = ReactiveCommand.CreateFromTask(ConnectAsync, idle);
        RetryCommand = ReactiveCommand.CreateFromTask(RetryAsync, idle);
        CancelCommand = ReactiveCommand.Create(Cancel);
        ChangeServerCommand = ReactiveCommand.Create(ShowConnect);

        // An error past the opener (the app's Opened handler, say) would otherwise end the app through ReactiveUI's
        // default handler. Say what happened on the connect screen instead; the app can watch these too.
        ConnectCommand.ThrownExceptions.Subscribe(Failed);
        RetryCommand.ThrownExceptions.Subscribe(Failed);
    }

    /// <summary>Raised when the main screens open, with the session and anything to tell the person on arrival.</summary>
    public event Action<TSession, string?>? Opened;

    /// <summary>
    /// Raised for a session the flow let go of without opening it: a sign-in that was cancelled or replaced, or an
    /// answer that came back after a newer check started. The app releases what it holds (a connection, a client).
    /// Sessions that reached <see cref="Opened"/> are the app's to release when the next one opens.
    /// </summary>
    public event Action<TSession>? Dropped;

    /// <summary>The open session, or default before the first connect.</summary>
    public TSession? Session => _session;

    /// <summary>What the server's sign-in request carried (a half-made session), while the sign-in screen shows.</summary>
    public TSession? PendingSignIn => _pendingSignIn;

    /// <summary>The server this flow talks to now: the one open, or the one asking for a sign-in.</summary>
    public Uri? Origin => _origin;

    /// <summary>
    /// True with a server open, or when Change server came from the offline screen (even one shown at start-up), so
    /// Cancel goes back to Try again.
    /// </summary>
    public override bool CanCancel => _session is not null || _cancelTo == ConnectScreen.Offline;

    public override ReactiveCommand<Unit, Unit> ConnectCommand { get; }
    public override ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public override ReactiveCommand<Unit, Unit> RetryCommand { get; }
    public override ReactiveCommand<Unit, Unit> ChangeServerCommand { get; }

    /// <summary>The start-up check of the saved address.</summary>
    public async Task StartAsync()
    {
        if (ServerAddress.Parse(_store.ServerAddress, Options.AddressRules) is not { } saved)
        {
            ShowFirstConnect();
            return;
        }

        Screen = ConnectScreen.Starting;
        IsChecking = true;
        try
        {
            if (await OpenAsync(saved) is not { } result) return;
            switch (result.Outcome)
            {
                case OpenOutcome.Opened:
                case OpenOutcome.NeedsSignIn:
                    Arrive(saved, result, remember: false);
                    break;
                case OpenOutcome.Unreachable when Options.OffersOffline:
                    ShowOffline(saved, result.Message);
                    break;
                default:
                    ConnectProblem = result.Message;
                    if (_session is null) ShowFirstConnect();
                    else Screen = ConnectScreen.Connect;
                    break;
            }
        }
        finally
        {
            IsChecking = false;
        }
    }

    /// <summary>Shows the connect screen over whatever is open, for Change server in Settings.</summary>
    public void ShowConnect()
    {
        // A check still running (Try again on the offline screen) belongs to the screen being left, so its answer is
        // dropped rather than allowed to move them off the screen they chose.
        _attempt?.Cancel();
        IsChecking = false;
        if (Screen != ConnectScreen.Connect)
        {
            // Cancel goes back where they came from: the offline screen for a server that stopped answering.
            // When the server not answering is a new one tried from an open session (its sign-in went offline), Cancel
            // goes back to the open one.
            var backToOffline = Screen == ConnectScreen.Offline
                && (_session is null || Equals(_origin, _sessionOrigin));
            _cancelTo = backToOffline ? ConnectScreen.Offline : ConnectScreen.Main;
            _offlineOrigin = backToOffline ? _origin : null;
        }

        ShowAddress(_store.ServerAddress);
        this.RaisePropertyChanged(nameof(CanCancel));
        this.RaisePropertyChanged(nameof(ConnectTitle));
        Screen = ConnectScreen.Connect;
    }

    /// <summary>The app's sign-in worked: open the main screens with this session.</summary>
    public void CompleteSignIn(TSession session, string? notice = null)
    {
        if (_origin is null) return;
        Arrive(_origin, OpenResult<TSession>.Opened(session, notice), remember: false);
    }

    /// <summary>
    /// The server stopped answering while the main screens were open (a page failed to load, a call timed out): show the
    /// Offline screen for it, with Try again. <paramref name="message"/> says what happened, or null for a plain line.
    /// </summary>
    public void WentOffline(string? message = null)
    {
        if (_origin is null) return;
        ShowOffline(_origin, message);
    }

    /// <summary>The app's sign-in didn't work: stay on the sign-in screen and say why.</summary>
    public void SignInFailed(string problem) => SignInProblem = problem;

    /// <summary>Signed out: back to the sign-in screen for the same server, which stays saved.</summary>
    public void SignedOut(TSession? pending = default)
    {
        var previous = _pendingSignIn;
        _session = default;
        _pendingSignIn = pending;
        Drop(previous);
        SignInProblem = null;
        this.RaisePropertyChanged(nameof(Session));
        this.RaisePropertyChanged(nameof(PendingSignIn));
        this.RaisePropertyChanged(nameof(CanCancel));
        if (_origin is null) ShowFirstConnect();
        else Screen = ConnectScreen.SignIn;
    }

    private async Task ConnectAsync()
    {
        if (!ServerAddress.TryParse(AddressText, out var origin, out var problem, Options.AddressRules))
        {
            ConnectProblem = Describe(problem);
            return;
        }

        IsChecking = true;
        try
        {
            if (await OpenAsync(origin) is not { } result) return;
            if (result.Outcome is OpenOutcome.Opened or OpenOutcome.NeedsSignIn)
            {
                Arrive(origin, result, remember: true);
            }
            else
            {
                ConnectProblem = result.Message;
            }
        }
        finally
        {
            IsChecking = false;
        }
    }

    private async Task RetryAsync()
    {
        // The server on screen: the one that stopped answering, else the saved one.
        if ((_origin ?? ServerAddress.Parse(_store.ServerAddress, Options.AddressRules)) is not { } saved)
        {
            ShowConnect();
            return;
        }

        IsChecking = true;
        try
        {
            if (await OpenAsync(saved) is not { } result) return;
            switch (result.Outcome)
            {
                case OpenOutcome.Opened:
                case OpenOutcome.NeedsSignIn:
                    Arrive(saved, result, remember: false);
                    break;
                case OpenOutcome.Unreachable:
                    ShowOffline(saved, result.Message);
                    break;
                default:
                    ConnectProblem = result.Message;
                    if (_session is null) ShowFirstConnect();
                    else Screen = ConnectScreen.Connect;
                    break;
            }
        }
        finally
        {
            IsChecking = false;
        }
    }

    private void Cancel()
    {
        if (!CanCancel) return;
        // A check still running belongs to the server they just backed out of, so its answer is dropped.
        _attempt?.Cancel();
        _origin = _cancelTo == ConnectScreen.Offline ? _offlineOrigin : _sessionOrigin;
        _saveOnOpen = false;
        var pending = _pendingSignIn;
        _pendingSignIn = default;
        Drop(pending);
        SignInProblem = null;
        ConnectProblem = null;
        this.RaisePropertyChanged(nameof(Origin));
        this.RaisePropertyChanged(nameof(PendingSignIn));
        Screen = _cancelTo;
    }

    /// <summary>Asks the opener; null when this check was stopped or a newer one started, so its answer is stale.</summary>
    private async Task<OpenResult<TSession>?> OpenAsync(Uri origin)
    {
        _attempt?.Cancel();
        var attempt = _attempt = new CancellationTokenSource();
        OpenResult<TSession> result;
        try
        {
            result = await _opener.OpenAsync(origin, attempt.Token);
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TimeoutException or OperationCanceledException)
        {
            return attempt.IsCancellationRequested ? null : OpenResult<TSession>.Unreachable($"{Options.ServerName} at {origin.Host} couldn't be reached: {e.Message}");
        }
        catch (Exception) when (attempt.IsCancellationRequested || !ReferenceEquals(attempt, _attempt))
        {
            // A check that was stopped or replaced says nothing, however it failed.
            return null;
        }
        catch (Exception e)
        {
            return OpenResult<TSession>.Refused($"{Options.ServerName} at {origin.Host} couldn't be opened: {e.Message}");
        }

        if (attempt.IsCancellationRequested || !ReferenceEquals(attempt, _attempt))
        {
            Drop(result.Session);
            return null;
        }

        return result;
    }

    /// <summary>Raises <see cref="Dropped"/> for a session the flow no longer holds in any way.</summary>
    private void Drop(TSession? session)
    {
        if (session is null
            || ReferenceEquals(session, _session)
            || ReferenceEquals(session, _pendingSignIn)) return;
        Dropped?.Invoke(session);
    }

    private void Arrive(Uri origin, OpenResult<TSession> result, bool remember)
    {
        _origin = origin;
        this.RaisePropertyChanged(nameof(Origin));
        if (result.Outcome == OpenOutcome.Opened)
        {
            _cancelTo = ConnectScreen.Main;
            _offlineOrigin = null;
        }

        // A first server is kept as soon as it answers. When there's a server to go back to (one open, or a saved one
        // that wasn't answering), the new address is kept only once it opens too, so backing out of its sign-in, or a
        // restart in the middle, returns to that one.
        if (remember) _saveOnOpen = true;
        if (_saveOnOpen && (result.Outcome == OpenOutcome.Opened || !CanCancel))
        {
            _saveOnOpen = false;
            _store.ServerAddress = origin.ToString();
            // Connected is what matters now; an address that can't be kept only means asking again next time.
            SaveProblem = _store.Save();
        }

        ConnectProblem = null;
        var previous = _pendingSignIn;
        if (result.Outcome == OpenOutcome.NeedsSignIn)
        {
            _pendingSignIn = result.Session;
            Drop(previous);
            SignInProblem = result.Message;
            this.RaisePropertyChanged(nameof(PendingSignIn));
            Screen = ConnectScreen.SignIn;
            return;
        }

        _session = result.Session;
        _sessionOrigin = origin;
        _pendingSignIn = default;
        Drop(previous);
        SignInProblem = null;
        this.RaisePropertyChanged(nameof(Session));
        this.RaisePropertyChanged(nameof(PendingSignIn));
        this.RaisePropertyChanged(nameof(CanCancel));
        this.RaisePropertyChanged(nameof(ConnectTitle));
        Screen = ConnectScreen.Main;
        Opened?.Invoke(result.Session!, result.Message);
    }

    /// <summary>The connect screen with nothing to go back to: no server open, and not reached from the offline screen.</summary>
    private void ShowFirstConnect()
    {
        _cancelTo = ConnectScreen.Main;
        _offlineOrigin = null;
        this.RaisePropertyChanged(nameof(CanCancel));
        this.RaisePropertyChanged(nameof(ConnectTitle));
        Screen = ConnectScreen.Connect;
    }

    private void Failed(Exception e)
    {
        if (Screen != ConnectScreen.Connect) ShowConnect();
        IsChecking = false;
        ConnectProblem = $"Something went wrong opening {Options.ServerName}: {e.Message}";
    }

    private void ShowOffline(Uri origin, string? message)
    {
        _origin = origin;
        OfflineTitle = $"{Options.ServerName} isn't answering";
        OfflineText = message ?? $"{origin.Host} didn't answer. It may be asleep or off your network.";
        Screen = ConnectScreen.Offline;
    }
}
