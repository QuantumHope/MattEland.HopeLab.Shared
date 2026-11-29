using System.Reactive;
using MattEland.HopeLab.Avalonia.Theming;
using MattEland.HopeLab.Avalonia.ViewModels;
using MattEland.HopeLab.Themes;
using ReactiveUI;

namespace MattEland.HopeLab.Avalonia.Settings;

/// <summary>
/// One tile in the theme gallery: "Follow this device", or a theme. <see cref="IsCurrent"/> marks the one picked.
/// </summary>
public sealed class ThemeChoice : ViewModelBase
{
    private bool _isCurrent;

    public ThemeChoice(string id, string name, string description, ThemeInfo? theme, ThemeInfo preview, ThemeInfo? second = null)
    {
        Id = id;
        Name = name;
        Description = description;
        Theme = theme;
        Preview = preview;
        Second = second;
    }

    public string Id { get; }

    public string Name { get; }

    public string Description { get; }

    /// <summary>The theme, or null for "follow this device".</summary>
    public ThemeInfo? Theme { get; }

    public bool IsSystem => Theme is null;

    /// <summary>The theme the tile is drawn in: the theme itself, or the light one for "follow this device".</summary>
    public ThemeInfo Preview { get; }

    /// <summary>The theme drawn over the tile's right half (the dark one for "follow this device"), or null.</summary>
    public ThemeInfo? Second { get; }

    /// <summary>Whether this is the choice picked now.</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        internal set => this.RaiseAndSetIfChanged(ref _isCurrent, value);
    }

    public override string ToString() => Name;
}

/// <summary>A heading in the theme gallery and its tiles.</summary>
public sealed record ThemeGroup(string Heading, IReadOnlyList<ThemeChoice> Choices);

/// <summary>
/// The theme section of Settings: a gallery of tiles, each drawn in its own theme, grouped under "This device", the
/// app's own themes, then the shared dark and light themes by name. Picking a tile applies it at once and keeps it
/// through <c>save</c>, which returns why it couldn't be kept, or null.
/// </summary>
public sealed class ThemeSettingsViewModel : ViewModelBase
{
    private readonly ThemeService _themes;
    private readonly Func<string?, string?> _save;
    private ThemeChoice _selected;
    private string? _saveProblem;

    /// <param name="themes">The app's theme service.</param>
    /// <param name="current">The saved preference ("system", a theme id, or null).</param>
    /// <param name="save">Keeps a new preference; returns why it couldn't, in words for the person, or null.</param>
    public ThemeSettingsViewModel(ThemeService themes, string? current, Func<string?, string?> save)
    {
        _themes = themes;
        _save = save;

        ThemeChoice Tile(ThemeInfo t) => new(t.Id, t.Name, t.Description, t, t);
        var groups = new List<ThemeGroup>();
        if (themes.OffersSystem)
        {
            var light = themes.Resolve(ThemeService.System, systemDark: false);
            var dark = themes.Resolve(ThemeService.System, systemDark: true);
            groups.Add(new ThemeGroup("This device",
                [new ThemeChoice(ThemeService.System, "Follow this device", $"{light.Name} or {dark.Name}, as the device is set", null, light, dark)]));
        }

        var own = themes.All.Where(themes.IsOwn).ToList();
        IEnumerable<ThemeInfo> Shared(bool isLight) => themes.All.Where(t => !themes.IsOwn(t) && t.IsLight == isLight)
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase);
        groups.Add(new ThemeGroup(themes.OwnThemesHeading, [.. own.Select(Tile)]));
        groups.Add(new ThemeGroup("Dark themes", [.. Shared(isLight: false).Select(Tile)]));
        groups.Add(new ThemeGroup("Light themes", [.. Shared(isLight: true).Select(Tile)]));
        Groups = groups.Where(g => g.Choices.Count > 0).ToList();
        Choices = Groups.SelectMany(g => g.Choices).ToList();

        _selected = Choices.FirstOrDefault(c => c.Id == current)
                    ?? Choices.FirstOrDefault(c => !themes.OffersSystem && c.Theme == (themes.Current ?? themes.Resolve(current, systemDark: true)))
                    ?? Choices[0];
        _selected.IsCurrent = true;
        ChooseCommand = ReactiveCommand.Create<ThemeChoice>(c => Selected = c);
    }

    /// <summary>The gallery's groups, in order.</summary>
    public IReadOnlyList<ThemeGroup> Groups { get; }

    /// <summary>Every tile, in the gallery's order.</summary>
    public IReadOnlyList<ThemeChoice> Choices { get; }

    /// <summary>Picks a tile: applies and keeps it, the same as setting <see cref="Selected"/>.</summary>
    public ReactiveCommand<ThemeChoice, Unit> ChooseCommand { get; }

    public ThemeChoice Selected
    {
        get => _selected;
        set
        {
            if (value is null || value == _selected)
            {
                return;
            }

            _selected.IsCurrent = false;
            this.RaiseAndSetIfChanged(ref _selected, value);
            value.IsCurrent = true;
            try
            {
                _themes.Apply(value.Id);
                SaveProblem = _save(value.Id);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // A pick runs from a command, where an exception would end the app: say what went wrong instead.
                SaveProblem = $"That theme couldn't be used: {e.Message}";
            }
            this.RaisePropertyChanged(nameof(CurrentName));
        }
    }

    /// <summary>The picked choice's name, for the corner of the section.</summary>
    public string CurrentName => _selected.Name;

    /// <summary>Why the choice couldn't be kept for next time, or null.</summary>
    public string? SaveProblem
    {
        get => _saveProblem;
        private set
        {
            this.RaiseAndSetIfChanged(ref _saveProblem, value);
            this.RaisePropertyChanged(nameof(HasSaveProblem));
        }
    }

    public bool HasSaveProblem => SaveProblem is not null;
}
