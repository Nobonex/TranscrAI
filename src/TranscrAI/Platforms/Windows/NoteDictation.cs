using System.Diagnostics;

namespace TranscrAI.Services;

// Both the floating menu and the note editor use a single microphone, without
// a recording manifest or a saved transcript.
internal sealed class NoteDictation(IAudioCapture audio, string cacheDirectory)
{
    private const string Prefix = "dictaat-";
    private const string LockFile = "dictaat.lock";
    private readonly TaskCompletionSource _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ICaptureInterval? _current;

    internal double Level => _current?.GetLevel(0) ?? 0;
    internal TimeSpan Elapsed => _current?.Elapsed ?? TimeSpan.Zero;

    internal sealed class CleanupException(Exception cause) : IOException(
        "Tijdelijke dictaatopname niet verwijderd. Start TranscrAI opnieuw om het nogmaals te proberen.", cause);

    internal void Stop() => _stop.TrySetResult();

    // A forced process exit bypasses finally. Only remove our own microphone
    // file, and never touch another instance's capture or final recognition.
    internal static void RemoveAbandoned(string cacheDirectory)
    {
        try
        {
            foreach (var folder in new DirectoryInfo(cacheDirectory).EnumerateDirectories(Prefix + "*"))
            {
                if (!Guid.TryParseExact(folder.Name.AsSpan(Prefix.Length), "N", out _) ||
                    folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    continue;
                var marker = Path.Combine(folder.FullName, LockFile);
                try
                {
                    using (File.OpenHandle(marker, FileMode.Open, FileAccess.Read, FileShare.None))
                        File.Delete(Path.Combine(folder.FullName, "0001-microfoon.wav"));
                    File.Delete(marker);
                    folder.Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal async Task<string?> RunAsync(AudioEndpoint microphone, Action listening,
        Func<TranscriptTrack, Task> transcribe)
    {
        if (_stop.Task.IsCompleted)
            return null;

        var source = new RecordingSource(microphone, false);
        var folder = Path.Combine(cacheDirectory, $"{Prefix}{Guid.NewGuid():N}");
        var file = Path.Combine(folder, source.TrackFile(1));
        Directory.CreateDirectory(folder);
        try
        {
            using var marker = File.OpenHandle(Path.Combine(folder, LockFile), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var interval = await audio.StartAsync([source], folder, 1, Stopwatch.GetTimestamp());
            // Stop the device immediately, even during startup or while the
            // recognizer is still processing the preceding sentence.
            var finish = FinishAsync(interval);
            TranscriptTrack track;
            CaptureResult result;
            try
            {
                if (!await interval.Started)
                    return (await finish).Error ?? (_stop.Task.IsCompleted ? null :
                        "De microfoon kon niet starten. Controleer de audiobron.");
                track = new TranscriptTrack(file, source.Label, interval.Offset, false);
                _current = interval;
                if (!_stop.Task.IsCompleted && !finish.IsCompleted)
                    listening();
                while (!finish.IsCompleted && await Task.WhenAny(finish, Task.Delay(1000)) != finish)
                    await transcribe(track);
            }
            finally
            {
                _current = null;
                Stop();
                result = await finish;
            }
            await transcribe(track with { Complete = true });
            return result.Error;
        }
        finally
        {
            audio.EndSession();
            // Recursive deletion can remove the marker first, leaving the WAV
            // unrecognizable at startup if another process still has it open.
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new CleanupException(ex);
            }
            try
            {
                File.Delete(Path.Combine(folder, LockFile));
                Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task<CaptureResult> FinishAsync(ICaptureInterval interval)
    {
        await Task.WhenAny(_stop.Task, interval.Completion);
        return await (interval.Completion.IsCompleted ? interval.Completion : interval.StopAsync());
    }
}
