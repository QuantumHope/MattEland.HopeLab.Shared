using MattEland.HopeLab.Avalonia.ViewModels;
using ReactiveUI;

namespace MattEland.HopeLab.Avalonia.Settings;

/// <summary>One titled group on the Settings page. <see cref="Content"/> is any view model the app's view locator can show.</summary>
public sealed record SettingsSection(string Title, object Content, string? Description = null)
{
    public bool HasDescription => Description is not null;
}

/// <summary>
/// The Settings page: a title and the sections in the order given. The core package offers the theme section
/// (<see cref="ThemeSettingsViewModel"/>); an app adds its own (server, privacy, updates) beside it.
/// </summary>
public sealed class SettingsPageViewModel : ViewModelBase
{
    private string? _saveProblem;

    public SettingsPageViewModel(IEnumerable<SettingsSection> sections, string title = "Settings")
    {
        Title = title;
        Sections = sections.ToList();
    }

    public string Title { get; }

    public IReadOnlyList<SettingsSection> Sections { get; }

    /// <summary>Why the last change couldn't be kept for next time, or null. Shown above the sections.</summary>
    public string? SaveProblem
    {
        get => _saveProblem;
        set
        {
            this.RaiseAndSetIfChanged(ref _saveProblem, value);
            this.RaisePropertyChanged(nameof(HasSaveProblem));
        }
    }

    public bool HasSaveProblem => SaveProblem is not null;
}
