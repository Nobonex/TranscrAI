#!/usr/bin/env dotnet
#:property PublishAot=false
#:package CommunityToolkit.Mvvm@8.4.2
#:include ../src/TranscrAI/Services/AudioCapture.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Platforms/Windows/NoteDictation.cs
#:include ../src/TranscrAI/Platforms/Windows/RecordingNotes.cs
#:include ../src/TranscrAI/Platforms/Windows/QuickDictationViewModel.cs
#:include ../src/TranscrAI/Platforms/Windows/FloatingPlacement.cs

using System.Drawing;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;
using TranscrAI.ViewModels;
using TranscrAI.WinUI;

var passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine($"OK: {name}");
    passed++;
}

var screen = new Rectangle(-1920, -120, 1920, 1080);
var display = FloatingPlacement.ForDisplay(screen, new Rectangle(0, 40, 1920, 1040), 1.5);
Check(display.Work == new Rectangle(-1920, -80, 1920, 1040) &&
    FloatingPlacement.ForDisplay(screen, display.Work, 1.5) == display, "SecondaryDisplayWithTopTaskbar");
var button = display.Button(null);
Check(button == new Rectangle(-102, 792, 60, 60), "ScaledLauncherOnLeftDisplay");
Check(display.Panel(button, 318, 248, true) == new Rectangle(-360, 529, 318, 248), "MenuAboveRightEdge");
Check(display.Panel(button, 660, 201, false) == new Rectangle(-702, 651, 660, 201), "TranscriptReplacesLauncher");
button = display.Button(new Point(-2080, -180));
Check(button == new Rectangle(-1920, -80, 60, 60) &&
    display.Panel(button, 318, 248, true) == new Rectangle(-1920, -5, 318, 248), "MenuBelowTopEdge");
var smaller = new FloatingPlacement(new Rectangle(0, 40, 1024, 728), 1.25);
button = smaller.Button(button.Location);
Check(button == new Rectangle(0, 40, 50, 50) &&
    smaller.Panel(button, 550, 170, false) == new Rectangle(0, 40, 550, 170), "RecoverAfterDisplayRemoval");
Check(smaller.Button(new Point(1200, 1100)) == new Rectangle(974, 718, 50, 50) &&
    smaller.Panel(button, 1200, 800, true) == smaller.Work, "ConstrainToWorkArea");
var above = FloatingPlacement.ForDisplay(new Rectangle(200, -1200, 1600, 1200),
    new Rectangle(48, 0, 1552, 1200), 1.25);
button = above.Button(new Point(1535, -981));
Check(above.Work == new Rectangle(248, -1200, 1552, 1200) &&
    above.Panel(button, 265, 207, true) == new Rectangle(1535, -1200, 265, 207), "MenuFitsExactlyAboveLauncher");
button.Offset(1, -1);
Check(above.Panel(button, 265, 207, true) == new Rectangle(1321, -920, 265, 207),
    "MenuFlipsAtFirstPixelOutsideDisplay");

var primary = new FloatingPlacement(new Rectangle(0, 0, 1920, 1032), 1);
var grab = new FloatingDrag(new Point(690, 557), primary.Button(new Point(670, 537)));
Check(Enumerable.Range(1, 5).All(i =>
    grab.At(new Point(690 + 12 * i, 557 + 4 * i), primary) == new Rectangle(670 + 12 * i, 537 + 4 * i, 40, 40)),
    "QueuedMovesStayUnderPointer");
grab = new FloatingDrag(new Point(105, 130), primary.Button(new Point(95, 100)));
var crossing = grab.At(new Point(-1, 120), display);
Check(crossing == new Rectangle(-16, 75, 60, 60) &&
    display.Button(crossing.Location) == new Rectangle(-60, 75, 60, 60) &&
    grab.At(new Point(105, 130), primary) == new Rectangle(95, 100, 40, 40),
    "KeepGrabPointAcrossDpiChangesAndConstrainOnDrop");

var limit = TimeSpan.FromSeconds(10);
var clipboard = DictationClipboard.Instance;
const string prompt = "Vat dit samen. Behoud de citaten. 🎙️";
const string noSpeech = "Geen spraak herkend. Probeer opnieuw.";
const string copyError = "Kopiëren mislukt. Probeer opnieuw.";
const string priorText = "Bestaande tekst";
clipboard.Text = priorText;
var cache = FileSystem.CacheDirectory;
bool Empty() => !Directory.EnumerateFileSystemEntries(cache).Any();
try
{
    var capture = new RecordingCaptureViewModel();
    var quick = capture.Quick;
    capture.Speech.Incremental = true;
    var live = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    quick.PropertyChanged += (_, e) =>
    {
        if (e.PropertyName == nameof(quick.Text) && quick.Text.Length > 0) live.TrySetResult();
    };
    var work = capture.ListenAsync();
    Check(quick.Phase == QuickPhase.Listening && !quick.CanHide && !capture.CanDictate && capture.Busy &&
        capture.Dictating && !capture.DictatingNote && !capture.HasOpenRecording && capture.Notes is null &&
        capture.Audio.Sources is [{ Device.Id: "chosen", IsSystemAudio: false }] &&
        capture.DictationLevel == .36 && capture.DictationTime == TimeSpan.FromSeconds(4), "ListenWithoutMeeting");
    await capture.ListenAsync().WaitAsync(limit);
    var note = new SessionNotesViewModel();
    await capture.DictateAsync(note, _ => throw new Exception("Unexpected insert")).WaitAsync(limit);
    Check(!note.Dictating && capture.Audio.Starts == 1, "DictationReservesMicrophone");
    await live.Task.WaitAsync(limit);
    await quick.CopyAsync();
    Check(quick.Text == "Vat dit samen." && quick.Active && clipboard.Writes == 0 && clipboard.Text == priorText,
        "PreviewDoesNotCopy");
    await capture.StopDictationAsync().WaitAsync(limit);
    await work;
    Check(quick.Text == prompt && quick.Uncopied && quick.CanHide && quick.Phase == QuickPhase.Review &&
        clipboard.Writes == 0 && !capture.Dictating && !capture.Busy && capture.CanDictate &&
        capture.DictationLevel == 0 && capture.DictationTime == TimeSpan.Zero && capture.Audio.Ended && Empty(),
        "StopKeepsLastWordsAndRemovesAudio");
    await capture.ListenAsync().WaitAsync(limit);
    Check(quick.Text == prompt && capture.Audio.Starts == 1, "ProtectUncopiedResult");
    foreach (var (name, failure) in new (string, Exception)[]
    {
        ("ClipboardBusy", new IOException()),
        ("ClipboardDenied", new UnauthorizedAccessException()),
        ("ClipboardWindowClosed", new InvalidOperationException()),
        ("ClipboardInteropFailure", new COMException())
    })
    {
        clipboard.Failure = failure;
        await quick.CopyAsync();
        Check(quick.Phase == QuickPhase.Review && quick.Uncopied && quick.Error == copyError && quick.Text == prompt &&
            clipboard.Writes == 0 && clipboard.Text == priorText, name);
    }
    clipboard.Failure = null;
    clipboard.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    var copy = quick.CopyAsync();
    quick.Clear();
    await quick.CopyAsync().WaitAsync(limit);
    Check(!quick.CanHide && !quick.Begin() && quick.Text == prompt && quick.PendingCopy == copy && !copy.IsCompleted,
        "ProtectPendingCopy");
    clipboard.Pending.SetResult();
    await copy.WaitAsync(limit);
    clipboard.Pending = null;
    Check(clipboard.Text == prompt && clipboard.Writes == 1 && quick.Copied && quick.Error is null &&
        !quick.Uncopied && quick.CanHide, "CopyPlainTextAfterRetry");

    capture = new RecordingCaptureViewModel();
    quick = capture.Quick;
    work = capture.ListenAsync();
    await capture.StopDictationAsync(QuickStop.Copy).WaitAsync(limit);
    await work;
    Check(clipboard.Text == "Behoud de citaten. 🎙️" && clipboard.Writes == 2 && quick.Copied && Empty(),
        "StopAndCopyWaitsForFinalRecognition");
    work = capture.ListenAsync();
    Check(quick.Text == "" && !quick.Copied && quick.Active, "StartFreshAfterCopy");
    quick.Append("verwerpen");
    await capture.StopDictationAsync(QuickStop.Discard).WaitAsync(limit);
    await work;
    Check(quick.Phase == QuickPhase.Idle && quick.Text == "" && quick.Error is null && clipboard.Writes == 2 &&
        capture.Speech.FinalReads == 1 && Empty(), "DiscardSkipsFinalRecognition");

    capture = new RecordingCaptureViewModel { HasOpenRecording = true };
    await capture.ListenAsync();
    Check(capture.Audio.Starts == 0 && capture.Quick.Phase == QuickPhase.Idle, "RecordingBlocksListening");
    capture.HasOpenRecording = false;
    capture.Busy = true;
    await capture.ListenAsync();
    Check(capture.Audio.Starts == 0 && capture.Quick.Phase == QuickPhase.Idle, "FinishingBlocksListening");
    capture.Busy = false;
    capture.Model.IsReady = false;
    await capture.ListenAsync();
    Check(capture.Quick.Error == "Download eerst een transcriptiemodel via Modellen." &&
        capture.Quick.Phase == QuickPhase.Review && capture.Audio.Starts == 0 && Empty(),
        "MissingModelDoesNotOpenMicrophone");
    capture.Model.NeedsDownload = false;
    await capture.ListenAsync();
    Check(capture.Quick.Error == "Model controleren…" && capture.Audio.Starts == 0 && !capture.Busy &&
        !capture.Dictating && !capture.Quick.Uncopied, "ModelCheckPreventsListening");
    capture.Model.IsReady = true;
    capture.ManualSetup.DeviceMessage = "Ophalen mislukt.";
    await capture.ListenAsync();
    const string noMicrophone = "Geen microfoon beschikbaar. Kies een microfoon bij Nieuwe opname.";
    Check(capture.Quick.Error == noMicrophone && capture.Audio.Starts == 0 && capture.Quick.CanHide &&
        !capture.Busy, "DiscoveryFailureRejectsStaleMicrophone");
    capture.ManualSetup.DeviceMessage = null;
    capture.ManualSetup.Microphone = null;
    await capture.ListenAsync();
    Check(capture.Quick.Error == noMicrophone && !capture.Busy && !capture.Dictating &&
        capture.Audio.Starts == 0 && Empty(), "NoMicrophoneReleasesLock");

    capture = new RecordingCaptureViewModel();
    capture.ManualSetup.Discovery = new(TaskCreationOptions.RunContinuationsAsynchronously);
    work = capture.ListenAsync();
    Check(capture.Quick.Phase == QuickPhase.Preparing && capture.Busy && !capture.Quick.CanHide, "LockDuringDiscovery");
    var cancel = capture.StopDictationAsync(QuickStop.Discard);
    capture.ManualSetup.Discovery.SetResult();
    await Task.WhenAll(work, cancel).WaitAsync(limit);
    Check(capture.Audio.Starts == 0 && capture.Quick.Phase == QuickPhase.Idle && !capture.Busy && Empty(),
        "CancelBeforeDeviceReady");
    capture.ManualSetup.Discovery = new(TaskCreationOptions.RunContinuationsAsynchronously);
    work = capture.ListenAsync();
    var stop = capture.StopDictationAsync();
    capture.ManualSetup.Discovery.SetResult();
    await Task.WhenAll(work, stop).WaitAsync(limit);
    Check(capture.Audio.Starts == 0 && capture.Quick.Phase == QuickPhase.Review &&
        capture.Quick.Error == noSpeech && !capture.Busy && clipboard.Writes == 2 && Empty(), "StopBeforeDeviceReady");
    capture.Speech.Decoding = new(TaskCreationOptions.RunContinuationsAsynchronously);
    work = capture.ListenAsync();
    await capture.Speech.Decoding.Task.WaitAsync(limit);
    await capture.StopDictationAsync(QuickStop.Discard).WaitAsync(limit);
    await work;
    Check(capture.Speech.Cancelled && capture.Quick.Phase == QuickPhase.Idle && capture.Quick.Text.Length == 0 &&
        !capture.Busy && capture.Audio.Ended && Empty(), "DiscardInterruptsActiveRecognition");
    capture.Speech.Decoding = null;
    capture.Speech.Silent = true;
    work = capture.ListenAsync();
    await capture.StopDictationAsync(QuickStop.Copy).WaitAsync(limit);
    await work;
    Check(capture.Quick.Error == noSpeech && capture.Quick.Text.Length == 0 && !capture.Quick.Copied &&
        clipboard.Text == "Behoud de citaten. 🎙️" && clipboard.Writes == 2 && Empty(), "SilenceLeavesClipboardAlone");
    capture.Speech.Silent = false;
    capture.Speech.Fail = true;
    work = capture.ListenAsync();
    await capture.StopDictationAsync(QuickStop.Copy).WaitAsync(limit);
    await work;
    quick = capture.Quick;
    Check(quick.Uncopied && quick.Text == "Behoud de citaten. 🎙️" &&
        quick.Error == "Dicteren onderbroken. Controleer de microfoon, het model en de vrije ruimte." &&
        !capture.Busy && clipboard.Writes == 2 && Empty(), "RecognitionErrorKeepsPartialTextForReview");
    await quick.CopyAsync();
    Check(clipboard.Text == "Behoud de citaten. 🎙️" && clipboard.Writes == 3 && quick.Copied &&
        !quick.Uncopied && quick.Error is null, "ExplicitCopyOfPartialResult");

    capture.Speech.Fail = false;
    var inserted = "";
    work = capture.DictateAsync(note, words => { inserted += words; return Task.CompletedTask; });
    await capture.ListenAsync();
    Check(note.Dictating && capture.DictatingNote && capture.CanDictate && capture.Audio.Starts == 4,
        "NoteDictationBlocksListening");
    await capture.StopDictationAsync().WaitAsync(limit);
    await work;
    Check(inserted == " Behoud de citaten. 🎙️ " && !note.Dictating && note.Flushed && note.DictationStatus is null &&
        quick.Copied && clipboard.Writes == 3 && Empty(), "NoteDictationRetainsItsOwnTarget");
    quick.Clear();
    Check(quick.Phase == QuickPhase.Idle && !quick.Copied && !quick.Uncopied && quick.Text == "" &&
        clipboard.Text == "Behoud de citaten. 🎙️", "ClearDoesNotEraseClipboard");

    capture = new RecordingCaptureViewModel();
    quick = capture.Quick;
    work = capture.ListenAsync();
    capture.Audio.Disconnect();
    await work.WaitAsync(limit);
    Check(quick.Phase == QuickPhase.Review && quick.Error == "Headset losgekoppeld." && quick.Uncopied &&
        quick.Text == "Behoud de citaten. 🎙️" && !capture.Busy && !capture.Dictating && capture.Audio.Ended &&
        clipboard.Writes == 3 && Empty(), "DeviceLossKeepsLastWordsForReview");
    quick.Clear();

    capture.Speech.Decoding = new(TaskCreationOptions.RunContinuationsAsynchronously);
    work = capture.ListenAsync();
    quick.Append("Hersteld.");
    var finalize = capture.StopDictationAsync(QuickStop.Copy);
    await capture.Speech.Decoding.Task.WaitAsync(limit);
    var repeatedStop = capture.StopDictationAsync(QuickStop.Discard);
    await capture.ListenAsync().WaitAsync(limit);
    Check(quick.Phase == QuickPhase.Finishing && !quick.CanStop && !quick.CanHide && capture.Busy &&
        capture.Audio.Starts == 2 && !finalize.IsCompleted && !Empty() && clipboard.Writes == 3, "LockDuringFinalRecognition");
    capture.Speech.Resume.SetResult();
    await Task.WhenAll(work, finalize, repeatedStop).WaitAsync(limit);
    Check(quick.Phase == QuickPhase.Review && quick.Error is null && quick.Copied && !capture.Busy &&
        !capture.Speech.Cancelled && clipboard.Text == "Hersteld. Behoud de citaten. 🎙️" && clipboard.Writes == 4 &&
        Empty(), "RepeatedStopPreservesOriginalChoice");

    clipboard.Failure = new IOException();
    work = capture.ListenAsync();
    quick.Append("  \r\n");
    await capture.StopDictationAsync(QuickStop.Copy).WaitAsync(limit);
    await work;
    quick.Append("Te laat");
    Check(quick.Text == "Behoud de citaten. 🎙️" && quick.Uncopied && quick.Error == copyError && !capture.Busy &&
        !capture.Dictating && clipboard.Text == "Hersteld. Behoud de citaten. 🎙️" && clipboard.Writes == 4 && Empty(),
        "DirectCopyFailureKeepsResultAndReleasesMicrophone");
    clipboard.Failure = null;
    await quick.CopyAsync();
    Check(quick.Copied && clipboard.Text == "Behoud de citaten. 🎙️" && clipboard.Writes == 5,
        "RetryAfterDirectCopyFailure");
}
finally { Directory.Delete(cache, recursive: true); }
Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");

// Use the shipping capture coordinator and temporary-file lifetime. Replace
// the hardware, model, notebook and system clipboard at their boundaries.
internal static class FileSystem
{
    public static string CacheDirectory { get; } = Directory.CreateTempSubdirectory("transcrai-quick-").FullName;
}

internal static class DictationClipboard
{
    internal static Clipboard Instance { get; } = new();
    public static Task SetTextAsync(string content) => Instance.SetTextAsync(content);
}

internal sealed class Clipboard
{
    internal TaskCompletionSource? Pending;
    internal Exception? Failure;
    internal int Writes;
    internal string? Text;
    public async Task SetTextAsync(string content)
    {
        if (Failure is not null) throw Failure;
        if (Pending is not null) await Pending.Task;
        Text = content;
        Writes++;
    }
}

internal sealed class TestAudio : IAudioCapture, ICaptureInterval
{
    private TaskCompletionSource<CaptureResult> _done = new();
    public int Starts;
    public bool Ended;
    public RecordingSource[] Sources = [];
    public Task<bool> Started => Task.FromResult(true);
    public Task<CaptureResult> Completion => _done.Task;
    public TimeSpan Offset => TimeSpan.Zero;
    public TimeSpan Elapsed => TimeSpan.FromSeconds(4);
    public double GetLevel(int index) => index == 0 ? .36 : throw new ArgumentOutOfRangeException(nameof(index));
    public Task<ICaptureInterval> StartAsync(RecordingSource[] sources, string? folder, int number, long sessionStart)
    {
        Starts++;
        Sources = sources;
        Ended = false;
        _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        File.WriteAllBytes(Path.Combine(folder!, sources.Single().TrackFile(number)), [1, 2]);
        return Task.FromResult<ICaptureInterval>(this);
    }
    public Task<CaptureResult> StopAsync()
    {
        _done.SetResult(new(Offset, Elapsed, [], null));
        return Completion;
    }
    internal void Disconnect() => _done.SetResult(new(Offset, Elapsed, [], "Headset losgekoppeld."));
    public void EndSession() => Ended = true;
    public void Dispose() { }
}

internal sealed record TranscriptTrack(string File, string Source, TimeSpan Offset, bool Complete);
internal sealed class SpeechCursor;
internal static class TranscriptAnalysis
{
    public static bool IsUnavailable(Exception ex) => ex is IOException;
}

internal sealed class TestSpeech
{
    public bool IsReady = true, Silent, Fail, Incremental;
    public bool NeedsDownload = true;
    public string Status => "Model controleren…";
    public string SelectedModel => "test";
    public string Language => "nl";
    public int FinalReads;
    public TaskCompletionSource? Decoding;
    public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Cancelled;
    public async Task ReadAvailableAsync(string model, string language, TranscriptTrack[] tracks,
        Dictionary<string, SpeechCursor?> positions, Action<TranscriptSegment> publish, CancellationToken token)
    {
        var track = tracks.Single();
        if (model != "test" || language != "nl" || !File.Exists(track.File)) throw new Exception("Wrong input");
        if (track.Complete) FinalReads++;
        if (!Silent && (track.Complete || (Incremental && positions.TryAdd(track.File, new SpeechCursor()))))
            publish(new(track.Offset, track.Source, track.Complete ? " Behoud de citaten. 🎙️ " : " Vat dit samen. "));
        if (Fail) throw new IOException("Recognition failed");
        if (Decoding is not null)
        {
            Decoding.TrySetResult();
            try { await Resume.Task.WaitAsync(token); }
            finally { Cancelled = token.IsCancellationRequested; }
        }
    }
}

internal sealed class TestSetup
{
    public AudioEndpoint? Microphone = new("chosen", "Headset");
    public string? DeviceMessage;
    public TaskCompletionSource? Discovery;
    public Task StopDeviceWorkAsync() => Task.CompletedTask;
    public AsyncRelayCommand RefreshDevicesCommand => new(() => Discovery?.Task ?? Task.CompletedTask);
}

namespace TranscrAI.ViewModels
{
    public sealed class SessionNotesViewModel
    {
        public bool Unreadable, Dictating, Flushed;
        public string? DictationStatus;
        public Task FlushAsync() { Flushed = true; return Task.CompletedTask; }
    }

    public partial class RecordingCaptureViewModel : ObservableObject
    {
        internal TestAudio Audio { get; } = new();
        internal TestSpeech Speech { get; } = new();
        internal TestSetup ManualSetup { get; } = new();
        internal TestSpeech Model => Speech;
        internal bool HasOpenRecording, Busy;
        private TestSpeech _transcription => Speech;
        private IAudioCapture _capture => Audio;
        private ICaptureInterval? _interval => null;
        private readonly List<CaptureResult> _intervals = [];
        private DateTimeOffset _createdAt => default;
    }
}
