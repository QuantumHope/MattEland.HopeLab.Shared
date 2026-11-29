using MattEland.HopeLab.Avalonia.Theming;
using MattEland.HopeLab.Avalonia.ViewModels;
using MattEland.HopeLab.Themes;
using ReactiveUI;

namespace MattEland.HopeLab.Avalonia.Settings;

/// <summary>One line in the theme list: "Follow this device", or a theme.</summary>
public sealed record ThemeChoice(string Id, string Name, string Description, ThemeInfo? Theme)
{
    public bool IsSystem => Theme is null;
}

/// <summary>
/// The theme section of Settings. Picking a line applies it at once and keeps it through <c>save</c>, which returns why
/// it couldn't be kept, or null.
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
        var choices = new List<ThemeChoice>();
        if (themes.OffersSystem)
        {
            choices.Add(new ThemeChoice(ThemeService.System, "Follow this device", "Light or dark, as the device is set", null));
        }

        choices.AddRange(themes.All.Select(t => new ThemeChoice(t.Id, t.Name, t.Description, t)));
        Choices = choices;
        _selected = Choices.FirstOrDefault(c => c.Id == current)
                    ?? Choices.FirstOrDefault(c => !themes.OffersSystem && c.Theme == (themes.Current ?? themes.Resolve(current, systemDark: true)))
                    ?? Choices[0];
    }

    public IReadOnlyList<ThemeChoice> Choices { get; }

    public ThemeChoice Selected
    {
        get => _selected;
        set
        {
            if (value is null || value == _selected) return;
            this.RaiseAndSetIfChanged(ref _selected, value);
            _themes.Apply(value.Id);
            SaveProblem = _save(value.Id);
        }
    }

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
