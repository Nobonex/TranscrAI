using System.Runtime.InteropServices;
using System.Text.Json;

namespace TranscrAI.Services;

public sealed record RecordingManifest(
    string Title, string Language, DateTimeOffset CreatedAt, bool Finished, CaptureResult[] Intervals);

public sealed record LocalRecording(string Title, DateTimeOffset CreatedAt, TimeSpan Duration, string Status, string Folder);

public sealed class LocalRecordings
{
    private static string Root => Path.Combine(FileSystem.AppDataDirectory, "Opnames");

    public string NewFolder() => Path.Combine(Root, Guid.NewGuid().ToString("N"));

    public async Task SaveAsync(string folder, RecordingManifest manifest)
    {
        var path = Path.Combine(folder, "opname.json");
        var pending = path + ".tmp";
        await using (var stream = File.Create(pending))
            await JsonSerializer.SerializeAsync(stream, manifest);
        File.Move(pending, path, overwrite: true);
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

    private static async Task<LocalRecording?> ReadAsync(DirectoryInfo folder)
    {
        try
        {
            if (!folder.EnumerateFiles("*.wav").Any(file => file.Length > 0))
                return null;

            var path = Path.Combine(folder.FullName, "opname.json");
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.Read | FileShare.Delete, bufferSize: 4096, useAsync: true);
                var manifest = await JsonSerializer.DeserializeAsync<RecordingManifest>(stream);
                if (manifest is not null && !string.IsNullOrWhiteSpace(manifest.Title) && manifest.Intervals is not null)
                {
                    var seconds = manifest.Intervals.Where(interval => interval is not null)
                        .Sum(interval => interval.Duration.TotalSeconds);
                    var duration = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, TimeSpan.MaxValue.TotalSeconds - 1));
                    var incomplete = !manifest.Finished ||
                        manifest.Intervals.Any(interval => interval?.Error is not null) ||
                        !manifest.Intervals.Any(interval => interval?.Tracks?.Any(track => track is { AudioFrames: > 0 }) == true);
                    return new LocalRecording(manifest.Title, manifest.CreatedAt, duration,
                        incomplete ? "Audio controleren" : "Audio bewaard", folder.FullName);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Crash recovery: WAV fragments may outlive their metadata.
            }

            return new LocalRecording("Onvolledige opname", new DateTimeOffset(folder.CreationTimeUtc),
                TimeSpan.Zero, "Audio controleren", folder.FullName);
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
