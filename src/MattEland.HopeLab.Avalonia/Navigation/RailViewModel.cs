using ReactiveUI;

namespace MattEland.HopeLab.Avalonia.Navigation;

/// <summary>
/// The places down the left of a window and which one is open, drawn by <see cref="NavRail"/>. The app says which
/// places there are; the rail keeps exactly one of them current and tells the app when that changes, so the app only
/// has to show the screen for <see cref="Current"/>.
/// </summary>
public sealed class RailViewModel : ReactiveObject
{
    private readonly Dictionary<string, RailItem> _byKey = new(StringComparer.Ordinal);
    private RailItem? _current;

    /// <param name="groups">
    /// The places, in order. Keys must be unique across the whole rail, and each place belongs to one rail only. The
    /// rail keeps its own copy, so changing the list afterwards changes nothing.
    /// </param>
    /// <param name="current">The key of the place open at first; the first place when left out.</param>
    public RailViewModel(IReadOnlyList<RailGroup> groups, string? current = null)
    {
        ArgumentNullException.ThrowIfNull(groups);
        Groups = groups.Select(g => g with { Items = g.Items.ToArray() }).ToArray();
        foreach (var item in Groups.SelectMany(g => g.Items))
        {
            if (!_byKey.TryAdd(item.Key, item))
            {
                throw new ArgumentException($"The rail has two places with the key '{item.Key}'.", nameof(groups));
            }

            if (item.Rail is not null)
            {
                throw new ArgumentException(
                    $"'{item.Key}' is already a place in another rail; give each rail places of its own.", nameof(groups));
            }
        }

        foreach (var item in _byKey.Values)
        {
            item.Rail = this;
            item.OpenRequested += i => Current = i;
        }

        Current = current is null ? Items.FirstOrDefault() : Find(current)
            ?? throw new ArgumentException($"The rail has no place with the key '{current}'.", nameof(current));
    }

    public IReadOnlyList<RailGroup> Groups { get; }

    /// <summary>The groups at the top of the rail, which scroll when there are more than fit.</summary>
    public IEnumerable<RailGroup> Top => Groups.Where(g => !g.AtFoot);

    /// <summary>The groups held at the bottom of the rail.</summary>
    public IEnumerable<RailGroup> Foot => Groups.Where(g => g.AtFoot);

    /// <summary>Every place, top to bottom as drawn: the top groups, then the foot.</summary>
    public IEnumerable<RailItem> Items => Top.Concat(Foot).SelectMany(g => g.Items);

    /// <summary>
    /// The place open. Setting it to a place that isn't in this rail throws, as does clearing it while the rail has
    /// places, since one of them is always open.
    /// </summary>
    public RailItem? Current
    {
        get => _current;
        set
        {
            if (value is null)
            {
                if (_byKey.Count > 0) throw new ArgumentNullException(nameof(value), "One of the rail's places is always open.");
            }
            else if (!ReferenceEquals(value.Rail, this))
            {
                throw new ArgumentException($"'{value.Key}' isn't a place in this rail.", nameof(value));
            }

            if (ReferenceEquals(_current, value)) return;
            if (_current is not null) _current.IsCurrent = false;
            _current = value;
            if (_current is not null) _current.IsCurrent = true;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(CurrentKey));
        }
    }

    /// <summary>The key of the place open, or null when the rail is empty.</summary>
    public string? CurrentKey => _current?.Key;

    public RailItem? Find(string key) => _byKey.GetValueOrDefault(key);

    /// <summary>Opens the place with <paramref name="key"/>; false, changing nothing, when there is none.</summary>
    public bool Open(string key)
    {
        if (Find(key) is not { } item) return false;
        Current = item;
        return true;
    }
}
