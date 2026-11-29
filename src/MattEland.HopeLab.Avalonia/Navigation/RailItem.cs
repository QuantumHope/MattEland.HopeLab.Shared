using System.Reactive;
using ReactiveUI;

namespace MattEland.HopeLab.Avalonia.Navigation;

/// <summary>
/// One place in a <see cref="RailViewModel"/>: a key the app knows it by, the label the rail draws, and whether it is
/// the place open. Pressing it asks the rail to open it.
/// </summary>
public sealed class RailItem : ReactiveObject
{
    private bool _isCurrent;

    public RailItem(string key, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Key = key;
        Label = label;
        OpenCommand = ReactiveCommand.Create(() => OpenRequested?.Invoke(this));
    }

    public string Key { get; }

    public string Label { get; }

    /// <summary>Whether this is the place open. The rail sets it; the view gives the button the current class.</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        internal set => this.RaiseAndSetIfChanged(ref _isCurrent, value);
    }

    public ReactiveCommand<Unit, Unit> OpenCommand { get; }

    internal event Action<RailItem>? OpenRequested;
}

/// <summary>
/// A heading and the places under it. A heading of "" draws no heading line, for a place that stands alone.
/// <see cref="AtFoot"/> puts the group at the bottom of the rail, where the apps keep Settings.
/// </summary>
public sealed record RailGroup(string Label, IReadOnlyList<RailItem> Items, bool AtFoot = false)
{
    public bool HasLabel => Label.Length > 0;
}
