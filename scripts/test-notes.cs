#!/usr/bin/env dotnet
#:property PublishAot=false
#:property DefineConstants=WINDOWS
#:package CommunityToolkit.Mvvm@8.4.2
#:package NAudio.Core@2.4.0
#:include ../src/TranscrAI/Services/AudioCapture.cs
#:include ../src/TranscrAI/Services/LocalJson.cs
#:include ../src/TranscrAI/Services/LocalRecordings.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/ViewModels/SessionsViewModel.cs
#:include ../src/TranscrAI/Platforms/Windows/SessionsViewModel.cs
#:include ../src/TranscrAI/Platforms/Windows/SessionNote.cs
#:include ../src/TranscrAI/Platforms/Windows/NotebookStore.cs
#:include ../src/TranscrAI/Platforms/Windows/SessionNotesViewModel.cs
#:include ../src/TranscrAI/Platforms/Windows/NoteDictation.cs

using System.ComponentModel;
using TranscrAI.Services;
using TranscrAI.ViewModels;

var passed = 0;
var skipped = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine($"OK: {name}");
    passed++;
}

static async Task WaitForSearch(SessionsViewModel list)
{
    var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    void Changed(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(list.Searching) && !list.Searching)
            idle.TrySetResult();
    }
    list.PropertyChanged += Changed;
    try
    {
        if (list.Searching)
            await idle.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
    finally { list.PropertyChanged -= Changed; }
}

var root = FileSystem.AppDataDirectory;
var store = new LocalRecordings();
var created = new DateTimeOffset(2026, 12, 4, 10, 15, 0, TimeSpan.FromHours(1));
try
{
    var folder = Directory.CreateDirectory(store.NewFolder()).FullName;
    var recorded = new CaptureResult(TimeSpan.Zero, TimeSpan.FromMinutes(2),
        [new("Microfoon", "Headset", "0001-microfoon.wav", 1920000, 16000)], null);
    await store.SaveAsync(folder, new("Overleg", "nl", created, true, [recorded], false));
    var transcript = new TranscriptDocument("Overleg", "nl", Guid.NewGuid(),
        [new(TimeSpan.Zero, "Microfoon", "Offerte is verstuurd.")]);
    await store.SaveTranscriptAsync(folder, transcript);
    var original = await File.ReadAllTextAsync(Path.Combine(folder, "transcript.json"));
    var meeting = new SessionNotesViewModel(folder, created, title: "Overleg");
    Check(meeting.TranscriptSelected && !meeting.ShowsNotes, "RecordingOpensOnTranscript");
    meeting.Text = " \r\n";
    Check(await meeting.FlushAsync() && !File.Exists(Path.Combine(folder, "notities.json")) &&
        !(await store.ListAsync(null)).Single().HasNotes, "EmptyMeetingEditorLeavesNoNote");
    meeting.SelectPage(NotebookPage.Both);
    Check(meeting.TranscriptSelected, "NoSplitWhenNarrow");
    meeting.CanSplit = true;
    meeting.SelectPage(NotebookPage.Both);
    Check(meeting.IsSplit && meeting.ShowsNotes && meeting.ShowsTranscript, "LiveSplitView");
    var auto = new TaskCompletionSource<SessionNote>(TaskCreationOptions.RunContinuationsAsynchronously);
    meeting.Saved += (_, value) => auto.TrySetResult(value);
    meeting.Text = "Besluit\r\n• vrijdag";
    meeting.CanSplit = false;
    Check(meeting.NotesSelected && !meeting.ShowsTranscript && meeting.IsDirty, "ResizeKeepsEditor");
    var position = meeting.Insert(0, "[00:01:34]", timestamp: true);
    Check(position == 11 && meeting.Text == "[00:01:34] Besluit\r\n• vrijdag", "InsertMeetingTime");
    var saved = await auto.Task.WaitAsync(TimeSpan.FromSeconds(10));
    var reopened = new SessionNotesViewModel(folder, created);
    await reopened.LoadAsync();
    Check(saved.CreatedAt == created && saved.Title == "Overleg" && !meeting.IsDirty &&
        reopened.Text == "[00:01:34] Besluit\r\n• vrijdag" && !reopened.IsDirty, "MeetingNotesRoundTrip");
    Check(await File.ReadAllTextAsync(Path.Combine(folder, "transcript.json")) == original,
        "NotesLeaveTranscriptAndRevisionUntouched");
    var recovered = transcript with { Revision = Guid.NewGuid(), Segments = [new(TimeSpan.Zero, "Microfoon", "Kostenraming")] };
    await store.SaveTranscriptAsync(folder, recovered);
    await reopened.LoadAsync();
    Check(reopened.Text == saved.Text && (await store.LoadTranscriptAsync(folder))?.Revision == recovered.Revision,
        "RecoveryKeepsNotes");
    Check((await store.ListAsync(folder)).Length == 0, "ExcludeActiveRecording");
    var row = (await store.ListAsync(null)).Single();
    Check(row.HasNotes && !row.IsNote && row.Status == "Transcript" && row.Duration == TimeSpan.FromMinutes(2),
        "NotesAndTranscriptShareOneSession");

    var separate = new SessionNotesViewModel(store.NewFolder(), created.AddDays(1), standalone: true, newFolder: true);
    separate.SelectPage(NotebookPage.Transcript);
    separate.Text = " \r\n";
    Check(separate.NotesSelected && !separate.HasTranscriptPage && await separate.FlushAsync() &&
        !Directory.Exists(separate.Folder), "EmptyDraft");
    separate.Text = "  Eén idee \r\nterugbelverzoek 📞";
    await separate.FlushAsync();
    var notes = (await store.ListAsync(null)).First();
    Check(notes.IsNote && notes.Title == "Eén idee" && notes.Folder == separate.Folder && notes.HasNotes &&
        Directory.GetFiles(notes.Folder).Select(Path.GetFileName).SequenceEqual(["notities.json"]), "NoteOnlySession");
    separate.Title = "  Voorbereiding  ";
    await separate.FlushAsync();
    Check((await store.ListAsync(null)).First().Title == "Voorbereiding", "ExplicitTitleBeforeFirstLine");
    var prefix = new string('a', 79);
    Check(new SessionNote("", prefix + "b", created).DisplayTitle() == prefix + "b" &&
        new SessionNote("", prefix + "📞", created).DisplayTitle() == prefix + "…" &&
        new SessionNote("", " \n", created).DisplayTitle() == "Naamloze notitie", "UnicodeTitleBoundary");
    separate.Text = new string('x', 500_000);
    var firstWrite = separate.FlushAsync();
    separate.Text = "Nieuwe tekst";
    var secondWrite = separate.FlushAsync();
    separate.Text = "Definitieve terugbelafspraak";
    var results = await Task.WhenAll(firstWrite, secondWrite, separate.FlushAsync());
    Check(results.All(result => result) && !separate.IsDirty &&
        (await SessionNote.ReadAsync(notes.Folder))?.Text == "Definitieve terugbelafspraak" &&
        !Directory.EnumerateFiles(notes.Folder, "*.tmp").Any(), "LastEditWins");

    var broken = Directory.CreateDirectory(store.NewFolder()).FullName;
    var badFile = Path.Combine(broken, "notities.json");
    await File.WriteAllTextAsync(badFile, "{");
    var unavailable = new SessionNotesViewModel(broken, created, standalone: true);
    await unavailable.LoadAsync();
    unavailable.Insert(0, "vervang");
    await unavailable.FlushAsync();
    Check(unavailable.ReadOnly && unavailable.HasError && unavailable.Text == "" &&
        await File.ReadAllTextAsync(badFile) == "{" && (await store.ListAsync(null)).Any(s =>
            s.Folder == broken && s.Title == "Onleesbare notitie"), "CorruptNoteProtected");
    await File.WriteAllTextAsync(badFile, "null");
    await unavailable.RetryCommand.ExecuteAsync(null);
    Check(unavailable.Unreadable && unavailable.HasError, "NullNoteProtected");
    const string partialNote = """{"Title":"Notitie","Text":"Bewaard"}""";
    await File.WriteAllTextAsync(badFile, partialNote);
    await unavailable.RetryCommand.ExecuteAsync(null);
    unavailable.Insert(0, "vervang");
    await unavailable.FlushAsync();
    Check(unavailable.ReadOnly && await File.ReadAllTextAsync(badFile) == partialNote, "IncompleteNoteProtected");
    await LocalJson.WriteJsonAsync(badFile, new SessionNote("Hersteld", "Leesbaar", created));
    await unavailable.RetryCommand.ExecuteAsync(null);
    Check(!unavailable.ReadOnly && !unavailable.HasError && unavailable.Title == "Hersteld" &&
        unavailable.Text == "Leesbaar", "RetryRead");
    var restored = new SessionNotesViewModel(broken, created.AddDays(10), standalone: true);
    await restored.LoadAsync();
    restored.Text = "Na herstellen bijgewerkt";
    await restored.FlushAsync();
    Check((await SessionNote.ReadAsync(broken))?.CreatedAt == created, "KeepOriginalDateAfterReadRepair");

    var blocked = new SessionNotesViewModel(store.NewFolder(), created, standalone: true, newFolder: true);
    await File.WriteAllTextAsync(blocked.Folder, "bezet");
    blocked.Text = "Wijziging bewaren";
    Check(!await blocked.FlushAsync() && blocked.IsDirty && blocked.HasError &&
        await File.ReadAllTextAsync(blocked.Folder) == "bezet", "WriteFailureRetainsEdit");
    File.Delete(blocked.Folder);
    await blocked.RetryCommand.ExecuteAsync(null);
    Check(!blocked.IsDirty && !blocked.HasError && (await SessionNote.ReadAsync(blocked.Folder))?.Text == "Wijziging bewaren",
        "RetryWrite");

    var list = new SessionsViewModel(store);
    separate.Saved += list.UpdateNote;
    list.Highlight(notes.Folder);
    await list.ReloadCommand.ExecuteAsync(null);
    Check(list.VisibleSessions.Single(s => s.IsCurrent).Title == "Voorbereiding", "SelectionSurvivesReload");
    list.Search = "KOSTENRAMING";
    Check(list.Searching && !list.HasResults && list.EmptyText == "", "NoFalseEmptyStateDuringSearch");
    await WaitForSearch(list);
    Check(list.VisibleSessions.Single().Title == "Overleg", "SearchRecoveredTranscript");
    list.Search = "kostenraming";
    list.Search = "  terugbelafspraak ";
    await WaitForSearch(list);
    Check(list.VisibleSessions.Single().IsCurrent && list.VisibleSessions.Single().Title == "Voorbereiding",
        "SearchNotesAndTranscript");
    separate.Text = "Een ander onderwerp";
    await separate.FlushAsync();
    await WaitForSearch(list);
    Check(!list.HasResults && list.EmptyText == "Geen resultaten", "SearchRemovesOutdatedMatch");
    separate.Text = "Tweede terugbelafspraak";
    await separate.FlushAsync();
    await WaitForSearch(list);
    Check(list.VisibleSessions.Single().Recording.Folder == notes.Folder, "SearchFindsNewBodyMatch");
    list.Search = "Notitie";
    list.Search = "";
    Check(!list.Searching && list.VisibleSessions.Count == 4, "ClearingSearchCancelsPendingQuery");
    var titleOnly = new SessionNotesViewModel(store.NewFolder(), created.AddDays(3), standalone: true, newFolder: true);
    list.Highlight(titleOnly.Folder);
    titleOnly.Saved += list.UpdateNote;
    titleOnly.Title = "Gespreksagenda";
    await titleOnly.FlushAsync();
    Check(list.VisibleSessions.First().IsCurrent && list.VisibleSessions.First().Title == "Gespreksagenda" &&
        (await SessionNote.ReadAsync(titleOnly.Folder))?.Text == "", "TitleOnlyNoteAppearsInList");
    titleOnly.Title = "Weekagenda";
    await titleOnly.FlushAsync();
    Check(list.VisibleSessions.Single(r => r.Recording.Folder == titleOnly.Folder) is
        { Title: "Weekagenda", IsCurrent: true } && list.VisibleSessions.Count == 5, "RenamePreservesSelection");

    var meetingFile = Path.Combine(folder, "notities.json");
    await File.WriteAllTextAsync(meetingFile, partialNote);
    await reopened.LoadAsync();
    reopened.Insert(0, "vervang");
    await reopened.FlushAsync();
    list.Search = "kostenraming";
    await WaitForSearch(list);
    Check(reopened.ReadOnly && await File.ReadAllTextAsync(meetingFile) == partialNote &&
        list.VisibleSessions.Single().Recording.Folder == folder, "UnreadableNotesKeepTranscriptSearchable");
    await LocalJson.WriteJsonAsync(meetingFile, saved with { Text = "Gewijzigde afspraak: maandag" });
    await reopened.RetryCommand.ExecuteAsync(null);
    Check(!reopened.ReadOnly && reopened.Text == "Gewijzigde afspraak: maandag", "MeetingNotesRetryRestoresEditing");
    reopened.Text = "";
    await reopened.FlushAsync();
    var cleared = new SessionNotesViewModel(folder, created);
    await cleared.LoadAsync();
    Check(cleared.Text == "" && !cleared.Unreadable && (await store.LoadTranscriptAsync(folder))?.Revision == recovered.Revision,
        "ClearedMeetingTextStaysCleared");

    var orphan = Directory.CreateDirectory(store.NewFolder()).FullName;
    var fragment = Path.Combine(orphan, "0001-microfoon.wav");
    await File.WriteAllBytesAsync(fragment, [1]);
    await store.SaveAsync(orphan, new("Onderbroken", "nl", created, false, [recorded]));
    var interrupted = new SessionNotesViewModel(orphan, created, title: "Onderbroken") { Text = "Apart" };
    await interrupted.FlushAsync();
    Check((await store.ListAsync(null)).Single(s => s.Folder == orphan) is { HasNotes: true, IsNote: false },
        "InterruptedMeetingKeepsRecoveryControls");
    store.RemoveTemporaryAudio(orphan);
    Check(!File.Exists(fragment) && (await store.ListAsync(null)).Single(s => s.Folder == orphan) is
        { IsNote: true, Title: "Onderbroken" } && (await SessionNote.ReadAsync(orphan))?.Text == "Apart",
        "AudioRemovalKeepsNotes");
    interrupted.CanSplit = true;
    interrupted.SelectPage(NotebookPage.Both);
    interrupted.Text = "Besluit blijft bewaard.";
    interrupted.DetachRecording();
    interrupted.SelectPage(NotebookPage.Transcript);
    interrupted.Title = "Overgebleven notitie";
    await interrupted.FlushAsync();
    Check(interrupted.IsStandalone && !interrupted.CanSplit && interrupted.NotesSelected &&
        (await SessionNote.ReadAsync(orphan)) == new SessionNote("Overgebleven notitie", "Besluit blijft bewaard.", created) &&
        (await store.ListAsync(null)).Single(s => s.Folder == orphan) is { IsNote: true, Title: "Overgebleven notitie" },
        "LastAudioRemovalKeepsPendingEditsInFullPageNote");
    separate.Text = "Laatste regel voor verwijderen";
    await separate.FlushAsync();
    store.DeleteSession(notes.Folder);
    await separate.FlushAsync();
    Check(!Directory.Exists(notes.Folder) && !(await store.ListAsync(null)).Any(s => s.Folder == notes.Folder),
        "DeletedNoteStaysDeleted");

    var insert = new SessionNotesViewModel(store.NewFolder(), created, standalone: true, newFolder: true);
    insert.Text = "📞einde";
    var next = insert.Insert(1, "bel");
    next = insert.Insert(next, "vrijdag");
    next = insert.Insert(next, ".");
    Check(next == "📞 bel vrijdag.".Length && insert.Text == "📞 bel vrijdag. einde", "DictationAtUnicodeCaret");
    insert.Text = "(eerste)\r\n";
    insert.Insert(1, "de");
    insert.Insert(int.MaxValue, "tweede");
    Check(insert.Text == "(de eerste)\r\ntweede", "DictationRespectsLineBreaks");
    insert.Text = "Voor, na.";
    next = insert.Insert(4, "en tijdens");
    Check(next == 15 && insert.Text == "Voor en tijdens, na.", "DictationBeforePunctuation");
    await insert.FlushAsync();
    meeting.SelectPage(NotebookPage.Notes);
    meeting.Dictating = true;
    meeting.SelectPage(NotebookPage.Transcript);
    Check(meeting.NotesSelected && meeting.ReadOnly, "KeepDictationTargetVisible");
    meeting.Dictating = false;
    meeting.SelectPage(NotebookPage.Transcript);
    Check(meeting.TranscriptSelected && !meeting.ReadOnly, "ReleaseEditorAfterDictation");

    var cache = Directory.CreateDirectory(Path.Combine(root, "Cache")).FullName;
    var microphone = new AudioEndpoint("test", "Headset");
    var audio = new TestAudio();
    var dictation = new NoteDictation(audio, cache);
    var seen = new List<TranscriptTrack>();
    var listening = false;
    var work = dictation.RunAsync(microphone, () => listening = true, track =>
    {
        if (!File.Exists(track.File)) throw new InvalidOperationException("MissingCaptureFile");
        seen.Add(track);
        return Task.CompletedTask;
    });
    Check(listening && audio.Sources is [{ IsSystemAudio: false, Device.Id: "test" }] &&
        Path.GetDirectoryName(audio.Folder) == cache, "MicrophoneOnlyDictation");
    dictation.Stop();
    dictation.Stop();
    var error = await work.WaitAsync(TimeSpan.FromSeconds(5));
    Check(error is null && seen is [{ Complete: true, Source: "Microfoon" }] &&
        seen[0].Offset == audio.Offset && audio.Stops == 1 && audio.Ended && audio.Disposed &&
        !Directory.Exists(audio.Folder), "DictationFlushesTailAndCleansUp");

    if (OperatingSystem.IsWindows())
    {
        audio = new TestAudio();
        dictation = new NoteDictation(audio, cache);
        work = dictation.RunAsync(microphone, () => { }, _ => Task.CompletedTask);
        var wav = Path.Combine(audio.Folder!, "0001-microfoon.wav");
        using (File.Open(wav, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            dictation.Stop();
            var locked = false;
            try { await work.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (NoteDictation.CleanupException) { locked = true; }
            Check(locked && File.Exists(Path.Combine(audio.Folder!, "dictaat.lock")) &&
                File.ReadAllBytes(wav).SequenceEqual(new byte[] { 1, 2 }), "LockedDictationRemainsMarkedForCleanup");
        }
        NoteDictation.RemoveAbandoned(cache);
        Check(!Directory.Exists(audio.Folder), "CleanupRetriesAfterFileUnlock");
    }
    else
    {
        skipped += 2;
        Console.WriteLine("SKIP: LockedDictationRemainsMarkedForCleanup, CleanupRetriesAfterFileUnlock (Windows file sharing)");
    }

    audio = new TestAudio();
    dictation = new NoteDictation(audio, cache);
    dictation.Stop();
    await dictation.RunAsync(microphone, () => throw new InvalidOperationException(), _ => throw new InvalidOperationException());
    Check(audio.Folder is null && !Directory.EnumerateFileSystemEntries(cache).Any(), "CancelBeforeMicrophoneDiscovery");

    audio = new TestAudio { Opening = new(TaskCreationOptions.RunContinuationsAsynchronously) };
    dictation = new NoteDictation(audio, cache);
    listening = false;
    work = dictation.RunAsync(microphone, () => listening = true, _ => throw new InvalidOperationException());
    dictation.Stop();
    var cancelled = await work.WaitAsync(TimeSpan.FromSeconds(5));
    Check(cancelled is null && !listening && audio.Stops == 1 && audio.Ended && audio.Disposed &&
        !Directory.Exists(audio.Folder), "StopDuringDeviceStart");

    audio = new TestAudio { Opening = new(TaskCreationOptions.RunContinuationsAsynchronously) };
    dictation = new NoteDictation(audio, cache);
    work = dictation.RunAsync(microphone, () => throw new InvalidOperationException(), _ => throw new InvalidOperationException());
    audio.Opening.SetResult(false);
    audio.Complete("Geen toegang tot microfoon");
    Check(await work.WaitAsync(TimeSpan.FromSeconds(5)) == "Geen toegang tot microfoon" && audio.Ended && audio.Disposed &&
        !Directory.Exists(audio.Folder), "DeviceStartFailureIsReported");

    audio = new TestAudio();
    dictation = new NoteDictation(audio, cache);
    seen.Clear();
    var decoding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    work = dictation.RunAsync(microphone, () => { }, async track =>
    {
        seen.Add(track);
        decoding.TrySetResult();
        await release.Task;
    });
    await decoding.Task.WaitAsync(TimeSpan.FromSeconds(10));
    dictation.Stop();
    await audio.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    Check(!work.IsCompleted && Directory.Exists(audio.Folder), "StopMicrophoneWhileDecoding");
    var abandoned = Directory.CreateDirectory(Path.Combine(cache, $"dictaat-{Guid.NewGuid():N}")).FullName;
    var unrelated = Directory.CreateDirectory(Path.Combine(cache, $"dictaat-{Guid.NewGuid():N}")).FullName;
    var other = Directory.CreateDirectory(Path.Combine(cache, "dictaat-bewaard")).FullName;
    foreach (var directory in new[] { abandoned, other, unrelated })
    {
        await File.WriteAllBytesAsync(Path.Combine(directory, "0001-microfoon.wav"), [3, 4]);
        if (directory != unrelated)
            await File.WriteAllTextAsync(Path.Combine(directory, "dictaat.lock"), "");
    }
    NoteDictation.RemoveAbandoned(cache);
    Check(!Directory.Exists(abandoned) && File.Exists(Path.Combine(audio.Folder!, "dictaat.lock")) &&
        File.ReadAllBytes(seen.Single().File).SequenceEqual(new byte[] { 1, 2 }), "CleanupKeepsActiveDictation");
    Check(File.Exists(Path.Combine(unrelated, "0001-microfoon.wav")) && File.Exists(Path.Combine(other, "0001-microfoon.wav")),
        "CleanupSkipsUnmarkedAndUnrelatedFolders");
    Directory.Delete(unrelated, true);
    Directory.Delete(other, true);
    release.SetResult();
    await work.WaitAsync(TimeSpan.FromSeconds(5));
    Check(seen is [{ Complete: false }, { Complete: true }] && seen[0].File == seen[1].File &&
        !Directory.Exists(audio.Folder), "IncrementalAndFinalRecognition");

    audio = new TestAudio();
    dictation = new NoteDictation(audio, cache);
    seen.Clear();
    work = dictation.RunAsync(microphone, () => { }, track => { seen.Add(track); return Task.CompletedTask; });
    audio.Complete("Apparaat losgekoppeld");
    Check(await work.WaitAsync(TimeSpan.FromSeconds(5)) == "Apparaat losgekoppeld" &&
        seen is [{ Complete: true }] && audio.Disposed && !Directory.Exists(audio.Folder), "DeviceLossKeepsTrailingSpeech");
    audio = new TestAudio();
    dictation = new NoteDictation(audio, cache);
    work = dictation.RunAsync(microphone, () => { }, _ => throw new InvalidDataException("model"));
    dictation.Stop();
    var failed = false;
    try { await work.WaitAsync(TimeSpan.FromSeconds(5)); }
    catch (InvalidDataException ex) when (ex.Message == "model") { failed = true; }
    Check(failed && audio.Ended && audio.Disposed && !Directory.EnumerateFileSystemEntries(cache).Any(),
        "RecognizerFailureRemovesTemporaryAudio");
}
finally { Directory.Delete(root, recursive: true); }

Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: {skipped}");

internal sealed class TestAudio : IAudioCapture, ICaptureInterval
{
    private readonly TaskCompletionSource<CaptureResult> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource<bool>? Opening { get; init; }
    public Task<bool> Started => Opening?.Task ?? Task.FromResult(true);
    public Task<CaptureResult> Completion => _done.Task;
    public TimeSpan Offset => TimeSpan.FromMilliseconds(53);
    public TimeSpan Elapsed => TimeSpan.FromSeconds(7);
    public int Stops { get; private set; }
    public bool Ended { get; private set; }
    public bool Disposed { get; private set; }
    public string? Folder { get; private set; }
    public RecordingSource[] Sources { get; private set; } = [];
    public Task<ICaptureInterval> StartAsync(RecordingSource[] sources, string? folder, int number, long sessionStart)
    {
        Folder = folder!;
        Sources = sources;
        File.WriteAllBytes(Path.Combine(Folder, sources.Single().TrackFile(number)), [1, 2]);
        return Task.FromResult<ICaptureInterval>(this);
    }
    public void Complete(string? error) => _done.TrySetResult(new(Offset, Elapsed, [], error));
    public Task<CaptureResult> StopAsync()
    {
        Stops++;
        Opening?.TrySetResult(false);
        Complete(null);
        return Completion;
    }
    public double GetLevel(int index) => 0;
    public void EndSession() => Ended = true;
    public void Dispose() => Disposed = true;
}

// Keep the test independent of MAUI, Windows shell integration and speech model downloads.
internal static class FileSystem
{
    public static string AppDataDirectory { get; } = Directory.CreateTempSubdirectory("transcrai-notes-").FullName;
}
public sealed record TranscriptDocument(string Title, string Language, Guid Revision, TranscriptSegment[] Segments);
public sealed record TranscriptTrack(string File, string Source, TimeSpan Offset, bool Complete);
public sealed record DocumentDraft(Guid Id, DateTimeOffset CreatedAt, string Content);
internal static class DocumentWorkflow
{
    public static bool Validate(string content) => throw new NotSupportedException();
}
namespace Windows.Storage
{
    internal static class StorageFolder
    {
        public static Task<string> GetFolderFromPathAsync(string folder) => throw new NotSupportedException();
    }
}
namespace Windows.System
{
    internal static class Launcher
    {
        public static Task<bool> LaunchFolderAsync(string folder) => throw new NotSupportedException();
    }
}
