using System.Globalization;
using System.Reactive;
using ReactiveUI;

namespace MattEland.HopeLab.Avalonia.Navigation;

/// <summary>
/// One place in a <see cref="RailViewModel"/>: a key the app knows it by, the label the rail draws, and whether it is
/// the place open, and an optional line icon. Pressing it asks the rail to open it.
/// </summary>
public sealed class RailItem : ReactiveObject
{
    private bool _isCurrent;

    /// <param name="key">What the app knows the place by.</param>
    /// <param name="label">The words on the rail.</param>
    /// <param name="icon">
    /// Optional path data for a line icon on a 24 by 24 grid, drawn as a stroke in the text's colour, such as
    /// <see cref="RailIcons.Settings"/>. Left out, the place shows its label alone.
    /// </param>
    public RailItem(string key, string label, string? icon = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Key = key;
        Label = label;
        Initial = FirstMark(label.Trim()).ToUpperInvariant();
        Icon = string.IsNullOrWhiteSpace(icon) ? null : icon;
        if (Icon is not null && !RailIconConverter.IsValid(Icon))
        {
            throw new ArgumentException($"The icon for '{key}' isn't valid path data.", nameof(icon));
        }
        OpenCommand = ReactiveCommand.Create(() => OpenRequested?.Invoke(this));
    }

    // The first text element that isn't punctuation, so "#general" shows G; an emoji counts. All punctuation: the first.
    private static string FirstMark(string label)
    {
        var elements = StringInfo.GetTextElementEnumerator(label);
        while (elements.MoveNext())
        {
            var element = (string)elements.Current;
            var category = CharUnicodeInfo.GetUnicodeCategory(element, 0);
            if (category is not (UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation
                or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation
                or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation
                or UnicodeCategory.OtherPunctuation))
            {
                return element;
            }
        }

        return StringInfo.GetNextTextElement(label);
    }

    public string Key { get; }

    public string Label { get; }

    /// <summary>
    /// The first letter (or digit or emoji) of the label, capitalised, past any leading punctuation: what a compact
    /// rail shows for a place with no icon.
    /// </summary>
    public string Initial { get; }

    /// <summary>Path data for the place's line icon on a 24 by 24 grid, or null for none.</summary>
    public string? Icon { get; }

    public bool HasIcon => Icon is not null;

    /// <summary>Whether this is the place open. The rail sets it; the view gives the button the current class.</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        internal set => this.RaiseAndSetIfChanged(ref _isCurrent, value);
    }

    public ReactiveCommand<Unit, Unit> OpenCommand { get; }

    /// <summary>The rail this place belongs to, set once when a rail takes it.</summary>
    internal RailViewModel? Rail { get; set; }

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
