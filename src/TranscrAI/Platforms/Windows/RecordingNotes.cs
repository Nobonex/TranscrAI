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
    private Task _dictationWork = Task.CompletedTask;

    [ObservableProperty]
    public partial bool Dictating { get; private set; }

    public bool CanDictate => Dictating || (!Busy && !HasOpenRecording);
    internal DateTimeOffset CreatedAt => _createdAt;

    internal Task StopDictationAsync()
    {
        _dictation?.Stop();
        return _dictationWork;
    }

    internal Task DictateAsync(SessionNotesViewModel notes, int caret, Action<int> moveCaret)
    {
        if (Busy || HasOpenRecording || notes.Unreadable)
            return Task.CompletedTask;
        if (!Model.IsReady)
        {
            notes.DictationStatus = Model.NeedsDownload
                ? "Download eerst een transcriptiemodel via Modellen." : Model.Status;
            return Task.CompletedTask;
        }
        return _dictationWork = RunDictationAsync(notes, caret, moveCaret);
    }

    private async Task RunDictationAsync(SessionNotesViewModel notes, int caret, Action<int> moveCaret)
    {
        notes.Dictating = Dictating = true;
        // The same lock also prevents an automatic Teams start or a model
        // change from racing microphone discovery or the final recognition.
        Busy = true;
        var heardSpeech = false;
        try
        {
            notes.DictationStatus = "Microfoon voorbereiden…";
            var dictation = _dictation = new NoteDictation(_capture, FileSystem.CacheDirectory);
            await ManualSetup.StopDeviceWorkAsync();
            await ManualSetup.RefreshDevicesCommand.ExecuteAsync(null);
            if (ManualSetup.DeviceMessage is not null || ManualSetup.Microphone is not { } mic)
            {
                notes.DictationStatus = "Geen microfoon beschikbaar. Kies een microfoon bij Nieuwe opname.";
                return;
            }
            var positions = new Dictionary<string, SpeechCursor?>();
            var status = await dictation.RunAsync(mic, () => notes.DictationStatus = $"Dicteren · {mic.Name}",
                async track =>
                {
                    if (track.Complete)
                        notes.DictationStatus = "Dictaat afronden…";
                    var phrases = new List<string>();
                    try
                    {
                        await _transcription.ReadAvailableAsync(Model.SelectedModel, Model.Language, new[] { track },
                            positions, passage => phrases.Add(passage.Text));
                    }
                    finally
                    {
                        // Keep completed phrases even if the following fragment fails.
                        if (phrases.Count > 0)
                        {
                            heardSpeech = true;
                            caret = notes.Insert(caret, string.Join(" ", phrases));
                            moveCaret(caret);
                        }
                    }
                });
            notes.DictationStatus = status ?? (heardSpeech ? null : "Geen spraak herkend. Probeer opnieuw.");
        }
        catch (NoteDictation.CleanupException ex)
        {
            notes.DictationStatus = ex.Message;
        }
        catch (Exception ex) when (TranscriptAnalysis.IsUnavailable(ex) || ex is System.Runtime.InteropServices.COMException)
        {
            notes.DictationStatus = "Dicteren onderbroken. Controleer de microfoon, het model en de vrije ruimte.";
        }
        finally
        {
            await notes.FlushAsync();
            _dictation = null;
            Busy = false;
            notes.Dictating = Dictating = false;
        }
    }
}
