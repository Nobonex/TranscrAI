using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
using static TranscrAI.Services.LocalJson;

namespace TranscrAI.Services;

public sealed record RecordingManifest(
    string Title, string Language, DateTimeOffset CreatedAt, bool Finished, CaptureResult[] Intervals,
    bool KeepAudio = true, string? SpeechModelId = null);

public sealed record LocalRecording(string Title, DateTimeOffset CreatedAt, TimeSpan Duration, string Status, string Folder)
{
    public bool HasNotes { get; init; }
    public bool IsNote => Status == "Notitie";
}

public sealed class LocalRecordings
{
    private static string Root => Path.Combine(FileSystem.AppDataDirectory, "Opnames");

    public string NewFolder() => Path.Combine(Root, Guid.NewGuid().ToString("N"));

    public Task SaveAsync(string folder, RecordingManifest manifest) =>
        WriteJsonAsync(Path.Combine(folder, "opname.json"), manifest);

    public Task<TranscriptDocument?> LoadTranscriptAsync(string folder) =>
        ReadJsonAsync<TranscriptDocument>(Path.Combine(folder, "transcript.json"));

    public Task SaveTranscriptAsync(string folder, TranscriptDocument document) =>
        WriteJsonAsync(Path.Combine(folder, "transcript.json"), document);

    public Task<RecordingManifest?> LoadManifestAsync(string folder) =>
        ReadJsonAsync<RecordingManifest>(Path.Combine(folder, "opname.json"));

    public async Task<DocumentDraft[]> LoadDraftsAsync(string folder)
    {
        var directory = Path.Combine(folder, "Documenten");
        if (!Directory.Exists(directory))
            return [];
        var drafts = new List<DocumentDraft>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                var draft = await ReadJsonAsync<DocumentDraft>(path);
                if (draft?.Content is not null && DocumentWorkflow.Validate(draft.Content))
                    drafts.Add(draft);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return drafts.OrderByDescending(draft => draft.CreatedAt).ToArray();
    }

    public Task SaveDraftAsync(string folder, DocumentDraft draft)
    {
        var directory = Directory.CreateDirectory(Path.Combine(folder, "Documenten")).FullName;
        return WriteJsonAsync(Path.Combine(directory, $"{draft.Id:N}.json"), draft);
    }

    public void DeleteSession(string folder)
    {
        var info = new DirectoryInfo(folder);
        if (!string.Equals(info.Parent?.FullName, Path.GetFullPath(Root), StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(info.Name, "N", out _) || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Ongeldige sessiemap.");
        Directory.Delete(folder, recursive: true);
    }

    public void RemoveTemporaryAudio(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*.wav"))
            File.Delete(file);
    }

    public Task<LocalRecording[]> ListAsync(string? activeFolder) => Task.Run(async () =>
    {
        if (!Directory.Exists(Root))
            return Array.Empty<LocalRecording>();

        var sessions = new List<LocalRecording>();
        foreach (var directory in new DirectoryInfo(Root).EnumerateDirectories())
        {
            if (!Guid.TryParseExact(directory.Name, "N", out _) ||
                directory.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                string.Equals(directory.FullName, activeFolder, StringComparison.OrdinalIgnoreCase))
                continue;

            var recording = await ReadAsync(directory);
            if (recording is not null)
                sessions.Add(recording);
        }

        return sessions.OrderByDescending(session => session.CreatedAt).ToArray();
    });

#if ANDROID
    // The session directory is private app storage, not a document-provider folder.
    public Task<bool> OpenFolderAsync(string folder) => Task.FromResult(false);
#else
    public async Task<bool> OpenFolderAsync(string folder)
    {
        try
        {
            var item = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(folder);
            return await Windows.System.Launcher.LaunchFolderAsync(item);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            return false;
        }
    }
#endif

    internal static async Task<LocalRecording?> ReadAsync(DirectoryInfo folder)
    {
        try
        {
            var transcriptPath = Path.Combine(folder.FullName, "transcript.json");
            var hasTranscript = File.Exists(transcriptPath);
            var hasNotes = false;
#if WINDOWS
            hasNotes = File.Exists(Path.Combine(folder.FullName, SessionNote.FileName));
#endif
            if (!hasTranscript && !folder.EnumerateFiles("*.wav").Any(file => file.Length > 0))
            {
#if WINDOWS
                if (hasNotes)
                {
                    // This also keeps meeting notes reachable after a failed transcription
                    // when the user explicitly removes the last recovery fragment.
                    try
                    {
                        if (await SessionNote.ReadAsync(folder.FullName) is { } note)
                            return note.AsRecording(folder.FullName);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                    {
                        return new LocalRecording("Onleesbare notitie", new DateTimeOffset(folder.CreationTimeUtc),
                            TimeSpan.Zero, "Notitie", folder.FullName) { HasNotes = true };
                    }
                }
#endif
                return null;
            }

            var path = Path.Combine(folder.FullName, "opname.json");
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.Read | FileShare.Delete, bufferSize: 4096, useAsync: true);
                var manifest = await JsonSerializer.DeserializeAsync<RecordingManifest>(stream);
                if (manifest is not null && !string.IsNullOrWhiteSpace(manifest.Title) && manifest.Intervals is not null)
                {
                    var seconds = manifest.Intervals.Where(interval => interval is not null)
                        .Sum(interval => IntervalDuration(folder.FullName, interval).TotalSeconds);
                    var duration = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, TimeSpan.MaxValue.TotalSeconds - 1));
                    var incomplete = !manifest.Finished ||
                        manifest.Intervals.Any(interval => interval?.Error is not null) ||
                        !manifest.Intervals.Any(interval => interval?.Tracks?.Any(track => track is { AudioFrames: > 0 }) == true);
                    var hasDraft = hasTranscript && Directory.Exists(Path.Combine(folder.FullName, "Documenten"));
                    return new LocalRecording(manifest.Title, manifest.CreatedAt, duration,
                        hasDraft ? "Concept" : hasTranscript ? "Transcript" : incomplete ? "Audio controleren" : "Audio bewaard",
                        folder.FullName) { HasNotes = hasNotes };
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Crash recovery: WAV fragments may outlive their metadata.
            }

            var title = "Onvolledige opname";
            if (hasTranscript)
            {
                try { title = (await ReadJsonAsync<TranscriptDocument>(transcriptPath))?.Title ?? title; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    hasTranscript = false;
                }
            }
            return new LocalRecording(title, new DateTimeOffset(folder.CreationTimeUtc),
                TimeSpan.Zero, hasTranscript ? "Transcript" : "Audio controleren", folder.FullName) { HasNotes = hasNotes };
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static TimeSpan IntervalDuration(string folder, CaptureResult interval)
    {
        var duration = interval.Duration;
        if (interval.Tracks is null)
            return duration;

        foreach (var track in interval.Tracks)
        {
            // An interrupted active interval has filenames but no finalized frame counts.
            if (track is not { AudioFrames: 0, SampleRate: 0, File: { } file } || Path.GetFileName(file) != file)
                continue;

            try
            {
                using var wav = new WaveFileReader(Path.Combine(folder, file));
                if (wav.TotalTime > duration)
                    duration = wav.TotalTime;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
            {
                // Keep the manifest duration if a fragment is missing or unreadable.
            }
        }
        return duration;
    }
}
