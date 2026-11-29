using System.Collections.ObjectModel;
using System.Reactive;
using MattEland.HopeLab.Avalonia.ViewModels;
using ReactiveUI;

namespace MattEland.HopeLab.Avalonia.Notices;

/// <summary>How a notice reads at a glance; each tone colours the card's edge.</summary>
public enum NoticeTone
{
    Neutral,
    Accent,
    Good,
    Warn,
    Bad,
}

/// <summary>
/// A card in a corner of the window: what happened, in one line why, and at most one button. It stays until it is
/// dismissed, so something that went wrong while the person looked elsewhere is still there when they look back.
/// </summary>
public sealed class Notice : ViewModelBase
{
    internal Notice(string title, string message, NoticeTone tone, string? detail, string? actionText, Action? action,
        Action<Notice> dismiss)
    {
        Title = title;
        Message = message;
        Detail = detail ?? message;
        Tone = tone;
        ActionText = actionText;
        DismissCommand = ReactiveCommand.Create(() => dismiss(this));
        ActionCommand = ReactiveCommand.Create(() =>
        {
            dismiss(this);
            action?.Invoke();
        });
    }

    /// <summary>What happened: "Couldn't pull main".</summary>
    public string Title { get; }

    /// <summary>Why, in one line.</summary>
    public string Message { get; }

    /// <summary>The whole story (a tool's full error, say), for the tooltip.</summary>
    public string Detail { get; }

    public NoticeTone Tone { get; }


    public bool IsGood => Tone == NoticeTone.Good;
    public bool IsWarn => Tone == NoticeTone.Warn;
    public bool IsBad => Tone == NoticeTone.Bad;
    public bool IsAccent => Tone == NoticeTone.Accent;

    public string? ActionText { get; }

    public bool HasAction => ActionText is not null;

    public ReactiveCommand<Unit, Unit> ActionCommand { get; }

    public ReactiveCommand<Unit, Unit> DismissCommand { get; }
}

/// <summary>
/// The notices a window shows, newest last. Show one from anywhere on the UI thread; the window draws them with
/// <see cref="NoticeHost"/>. A notice with the same title as one already showing replaces it, so a repeated failure
/// doesn't stack up.
/// </summary>
public sealed class NoticeList : ViewModelBase
{
    /// <summary>At most this many show; the oldest goes first.</summary>
    public int Limit { get; init; } = 4;

    public ObservableCollection<Notice> Items { get; } = [];

    public bool HasItems => Items.Count > 0;

    public Notice Show(string title, string message, NoticeTone tone = NoticeTone.Neutral, string? detail = null,
        string? actionText = null, Action? action = null)
    {
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (Items[i].Title == title) Items.RemoveAt(i);
        }

        var notice = new Notice(title, message, tone, detail, actionText, action, Dismiss);
        Items.Add(notice);
        while (Items.Count > Math.Max(1, Limit)) Items.RemoveAt(0);
        this.RaisePropertyChanged(nameof(HasItems));
        return notice;
    }

    public void Dismiss(Notice notice)
    {
        if (Items.Remove(notice)) this.RaisePropertyChanged(nameof(HasItems));
    }

    public void Clear()
    {
        Items.Clear();
        this.RaisePropertyChanged(nameof(HasItems));
    }
}
