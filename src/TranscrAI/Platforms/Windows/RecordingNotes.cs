using CommunityToolkit.Mvvm.ComponentModel;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class RecordingCaptureViewModel
{
    [ObservableProperty]
    public partial SessionNotesViewModel? Notes { get; private set; }

    internal TimeSpan NoteOffset => _interval is { } interval ? interval.Offset + interval.Elapsed :
        _intervals.LastOrDefault() is { } last ? last.Offset + last.Duration : TimeSpan.Zero;

    private NoteDictation? _dictation;
    private CancellationTokenSource? _discard;
    private Task _dictationWork = Task.CompletedTask;

    public QuickDictationViewModel Quick { get; } = new();
    internal TimeSpan DictationTime => _dictation?.Elapsed ?? TimeSpan.Zero;
    internal double DictationLevel => _dictation?.Level ?? 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDictate))]
    public partial bool Dictating { get; private set; }

    internal bool DictatingNote { get; private set; }
    public bool CanDictate => DictatingNote || (!Busy && !HasOpenRecording);
    internal DateTimeOffset CreatedAt => _createdAt;

    internal Task StopDictationAsync(QuickStop action = QuickStop.Review)
    {
        if (!DictatingNote)
            Quick.Finish(action);
        _dictation?.Stop();
        if (Quick.Discarding)
            _discard?.Cancel();
        return _dictationWork;
    }

    internal Task ListenAsync()
    {
        if (Busy || HasOpenRecording || !Quick.Begin())
            return Task.CompletedTask;
        if (!Model.IsReady)
            return Quick.CompleteAsync(ModelProblem);
        return _dictationWork = RunDictationAsync(null, text =>
        {
            Quick.Append(text);
            return Task.CompletedTask;
        });
    }

    private string ModelProblem => Model.NeedsDownload
        ? "Download eerst een transcriptiemodel via Modellen." : Model.Status;

    internal Task DictateAsync(SessionNotesViewModel notes, Func<string, Task> insert)
    {
        if (Busy || HasOpenRecording || notes.Unreadable)
            return Task.CompletedTask;
        if (!Model.IsReady)
        {
            notes.DictationStatus = ModelProblem;
            return Task.CompletedTask;
        }
        return _dictationWork = RunDictationAsync(notes, insert);
    }

    private async Task RunDictationAsync(SessionNotesViewModel? notes, Func<string, Task> insert)
    {
        using var discard = _discard = notes is null ? new CancellationTokenSource() : null;
        DictatingNote = notes is not null;
        Dictating = true;
        if (notes is not null)
            notes.Dictating = true;
        // The same lock also prevents an automatic Teams start or a model
        // change from racing microphone discovery or the final recognition.
        Busy = true;
        try
        {
            var error = await CaptureDictationAsync(notes, insert, discard?.Token ?? default);
            if (notes is null)
                await Quick.CompleteAsync(error);
            else
            {
                notes.DictationStatus = error;
                await notes.FlushAsync();
            }
        }
        finally
        {
            if (notes is not null)
                notes.Dictating = false;
            _dictation = null;
            _discard = null;
            DictatingNote = false;
            Busy = false;
            Dictating = false;
        }
    }

    private async Task<string?> CaptureDictationAsync(SessionNotesViewModel? notes, Func<string, Task> insert,
        CancellationToken discard)
    {
        try
        {
            var dictation = _dictation = new NoteDictation(_capture, FileSystem.CacheDirectory);
            if (notes is not null)
                notes.DictationStatus = "Microfoon voorbereiden…";
            await ManualSetup.StopDeviceWorkAsync();
            discard.ThrowIfCancellationRequested();
            await ManualSetup.RefreshDevicesCommand.ExecuteAsync(null);
            discard.ThrowIfCancellationRequested();
            if (ManualSetup.DeviceMessage is not null || ManualSetup.Microphone is not { } mic)
                return "Geen microfoon beschikbaar. Kies een microfoon bij Nieuwe opname.";
            var heardSpeech = false;
            var positions = new Dictionary<string, SpeechCursor?>();
            var error = await dictation.RunAsync(mic, () =>
                {
                    if (notes is null)
                        Quick.Listen();
                    else
                        notes.DictationStatus = $"Dicteren · {mic.Name}";
                },
                async track =>
                {
                    if (discard.IsCancellationRequested)
                        return;
                    if (track.Complete)
                    {
                        if (notes is null)
                            Quick.Finish(QuickStop.Review);
                        else
                            notes.DictationStatus = "Dictaat afronden…";
                    }
                    var phrases = new List<string>();
                    try
                    {
                        await _transcription.ReadAvailableAsync(Model.SelectedModel, Model.Language, new[] { track },
                            positions, passage => phrases.Add(passage.Text), discard);
                    }
                    finally
                    {
                        // Keep completed phrases even if the following fragment fails.
                        if (phrases.Count > 0)
                        {
                            heardSpeech = true;
                            await insert(string.Join(" ", phrases));
                        }
                    }
                });
            return error ?? (notes is not null && !heardSpeech ? "Geen spraak herkend. Probeer opnieuw." : null);
        }
        catch (OperationCanceledException) when (discard.IsCancellationRequested) { return null; }
        catch (NoteDictation.CleanupException ex)
        {
            return ex.Message;
        }
        catch (Exception ex) when (TranscriptAnalysis.IsUnavailable(ex) || ex is System.Runtime.InteropServices.COMException)
        {
            return "Dicteren onderbroken. Controleer de microfoon, het model en de vrije ruimte.";
        }
    }
}
