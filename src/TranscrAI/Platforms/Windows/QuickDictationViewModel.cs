using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

internal enum QuickPhase { Idle, Preparing, Listening, Finishing, Review, Copying }
internal enum QuickStop { Review, Copy, Discard }

// The floating window never has a session, a page, or a persistence target.
public sealed partial class QuickDictationViewModel : ObservableObject
{
    private QuickStop _stop;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanHide))]
    internal partial QuickPhase Phase { get; private set; }

    [ObservableProperty]
    internal partial string Text { get; private set; } = "";

    [ObservableProperty]
    internal partial string? Error { get; private set; }

    [ObservableProperty]
    internal partial bool Copied { get; private set; }

    public bool CanHide => Phase is QuickPhase.Idle or QuickPhase.Review;
    internal bool CanStop => Phase is QuickPhase.Preparing or QuickPhase.Listening;
    internal bool Active => CanStop || Phase == QuickPhase.Finishing;
    internal bool Uncopied => Text.Length != 0 && !Copied;
    internal bool Discarding => Phase == QuickPhase.Finishing && _stop == QuickStop.Discard;
    internal Task PendingCopy { get; private set; } = Task.CompletedTask;

    internal bool Begin()
    {
        if (!CanHide || Uncopied)
            return false;
        _stop = QuickStop.Review;
        Text = "";
        Copied = false;
        Error = null;
        Phase = QuickPhase.Preparing;
        return true;
    }

    internal void Listen()
    {
        if (Phase == QuickPhase.Preparing)
            Phase = QuickPhase.Listening;
    }

    internal void Append(string words)
    {
        if (!Active || Discarding || string.IsNullOrWhiteSpace(words))
            return;
        Text += (Text.Length == 0 ? "" : " ") + words.Trim();
    }

    internal void Finish(QuickStop action)
    {
        if (!CanStop)
            return;
        _stop = action;
        Phase = QuickPhase.Finishing;
    }

    internal async Task CompleteAsync(string? error)
    {
        if (!Active)
            return;
        if (Discarding)
        {
            Text = "";
            Error = error;
            Phase = error is null ? QuickPhase.Idle : QuickPhase.Review;
            return;
        }

        Error = error ?? (Text.Length == 0 ? "Geen spraak herkend. Probeer opnieuw." : null);
        Phase = QuickPhase.Review;
        // A failed last fragment can leave useful partial text. Only copy it
        // after the user has seen the error and explicitly chosen to do so.
        if (_stop == QuickStop.Copy && Error is null)
            await CopyAsync();
    }

    internal Task CopyAsync() => Phase == QuickPhase.Review && Text.Length != 0
        ? PendingCopy = CopyTextAsync() : Task.CompletedTask;

    private async Task CopyTextAsync()
    {
        Phase = QuickPhase.Copying;
        try
        {
            await DictationClipboard.SetTextAsync(Text);
            Copied = true;
            Error = null;
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or UnauthorizedAccessException or IOException)
        {
            Copied = false;
            Error = "Kopiëren mislukt. Probeer opnieuw.";
        }
        finally { Phase = QuickPhase.Review; }
    }

    internal void Clear()
    {
        if (!CanHide)
            return;
        Text = "";
        Copied = false;
        Error = null;
        Phase = QuickPhase.Idle;
    }
}
