using Microsoft.ML.OnnxRuntime;
using NAudio.Wave;

namespace TranscrAI.Services;

public sealed record TranscriptDocument(string Title, string Language, Guid Revision, TranscriptSegment[] Segments)
{
    public string? SpeechModelId { get; init; }
}
public sealed record TranscriptTrack(string File, string Source, TimeSpan Offset, bool Complete);

public sealed class LocalTranscription(LocalSpeechModel model, PersonalDictionary? dictionary = null) : IDisposable
{
    private readonly SemaphoreSlim _processing = new(1, 1);
    private LocalSpeechEngine? _engine;
    private SpeechDetector? _detector;
    private SpeechModelOption? _loadedModel;
    internal const int SampleRate = SpeechWindow.SampleRate;
    private const int MaxOverlapSeconds = 9;

    public async Task<bool> PrepareAsync(SpeechModelOption option, IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var installed = await Task.Run(async () =>
        {
            await _processing.WaitAsync(cancellationToken);
            try
            {
                var available = await model.CheckAsync(option, cancellationToken);
                if (available)
                {
                    progress?.Report("Model laden…");
                    _detector ??= await LoadDetectorAsync(cancellationToken);
                    GetEngine(option, cancellationToken);
                }
                else
                    LocalSpeechEngine.CheckRuntime(option);
                return available;
            }
            finally { _processing.Release(); }
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return installed;
    }

    internal Task RemoveAsync(SpeechModelOption option) => Task.Run(() =>
    {
        if (!_processing.Wait(0))
            throw new IOException("Het transcriptiemodel is in gebruik.");
        try
        {
            if (_loadedModel == option)
                UnloadEngine();
            model.Remove(new[] { option });
        }
        finally { _processing.Release(); }
    });

    internal Task ReadAvailableAsync(SpeechModelOption option, string language, IReadOnlyList<TranscriptTrack> tracks,
        Dictionary<string, SpeechCursor?> positions, Action<TranscriptSegment> publish, CancellationToken cancellationToken = default,
        bool conversation = false, Vocabulary? words = null) =>
        Task.Run(async () =>
        {
            await _processing.WaitAsync(cancellationToken);
            try
            {
                var detector = _detector ??= await LoadDetectorAsync(cancellationToken);
                var engine = GetEngine(option, cancellationToken);
                var vocabulary = words ?? CurrentVocabulary;
                foreach (var track in tracks)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // Closed tracks need only a completion marker, not a retained audio buffer.
                    if (positions.TryGetValue(track.File, out var cursor) && cursor is null)
                        continue;
                    if (!File.Exists(track.File))
                    {
                        if (track.Complete)
                            throw new IOException("Een audiofragment ontbreekt.");
                        continue;
                    }

                    // The writer checkpoints the header once per second; its data length is
                    // the latest committed position, not the current physical file size.
                    using var stream = new FileStream(track.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (!track.Complete && stream.Length < 44)
                        continue;
                    using var reader = new WaveFileReader(stream);
                    cursor ??= positions[track.File] = new SpeechCursor();
                    await cursor.ReadAsync(reader, track.Complete, detector, async (start, speech) =>
                    {
                        var offset = track.Offset + start;
                        var duration = TimeSpan.FromSeconds((double)speech.Length / SampleRate);
                        var segments = new List<TranscriptSegment>();
                        await engine.RecognizeAsync(speech, language, vocabulary, (segmentStart, segmentEnd, value) =>
                        {
                            var text = value.Trim();
                            if (IsSpeech(text))
                            {
                                var startTime = TimeSpan.FromTicks(Math.Clamp(segmentStart.Ticks, 0, duration.Ticks));
                                var endTime = TimeSpan.FromTicks(Math.Clamp(segmentEnd.Ticks, startTime.Ticks, duration.Ticks));
                                var corrected = vocabulary.Apply(text);
                                segments.Add(new TranscriptSegment(offset + startTime, track.Source, text)
                                {
                                    End = offset + endTime,
                                    CheckLanguage = language == "nl" && DutchTranscript.LooksEnglish(corrected)
                                }.Correct(corrected));
                            }
                        }, cancellationToken, cursor.TrackId, conversation);
                        foreach (var segment in segments)
                            publish(segment);
                    }, cancellationToken, conversation);
                    if (track.Complete)
                    {
                        var tail = cursor.LastSpeechEnd == TimeSpan.Zero ? "" :
                            engine.FinishTrack(cursor.TrackId, cancellationToken).Trim();
                        if (IsSpeech(tail) && tail.Any(char.IsLetterOrDigit))
                        {
                            var end = track.Offset + cursor.LastSpeechEnd;
                            publish(new TranscriptSegment(track.Offset + cursor.LastSpeechStart, track.Source, tail) { End = end }
                                .Correct(vocabulary.Apply(tail)));
                        }
                        positions[track.File] = null;
                    }
                }
            }
            catch (OnnxRuntimeException ex)
            {
                throw new InvalidOperationException("Spraakdetectie is onderbroken. Probeer de opname opnieuw te transcriberen.", ex);
            }
            finally { _processing.Release(); }
        }, cancellationToken);

    private static async Task<SpeechDetector> LoadDetectorAsync(CancellationToken token)
    {
        // Check the Android ABI before the first ONNX call, even when using Whisper.
        ParakeetRecognizer.CheckOnnxArchitecture();
        using var stream = await FileSystem.OpenAppPackageFileAsync("silero_vad.onnx");
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, token);
        try { return new SpeechDetector(buffer.ToArray()); }
        catch (OnnxRuntimeException ex)
        {
            throw new InvalidOperationException("Lokale spraakdetectie kon niet worden geladen.", ex);
        }
    }

    internal Vocabulary CurrentVocabulary => dictionary?.Current ?? Vocabulary.Empty;

    internal async Task<string> ReadOverlapAsync(SpeechModelOption option, string language,
        TranscriptTrack track, TimeSpan start, TimeSpan end, CancellationToken token, Vocabulary? review = null)
    {
        await _processing.WaitAsync(token);
        try
        {
            if (review is null && end - start > TimeSpan.FromSeconds(MaxOverlapSeconds))
                end = start + TimeSpan.FromSeconds(MaxOverlapSeconds);
            var samples = SpeechAudio.ReadClip(track.File, start - track.Offset, end - track.Offset);
            if (samples.Length == 0 || (review is null && samples.Length < SampleRate / 2))
                return "";
            if (review is not null)
                SpeechAudio.PrepareReview(samples);
            var pieces = new List<string>();
            var vocabulary = review ?? CurrentVocabulary;
            await GetEngine(option, token).RecognizeAsync(samples, language, vocabulary, (_, _, text) =>
            {
                if (IsSpeech(text.Trim()))
                    pieces.Add(text.Trim());
            }, token);
            var text = string.Join(" ", pieces);
            if (!option.AutomaticOnly && vocabulary.LooksLikeEcho(text))
                return "";
            return review is null ? vocabulary.Apply(text) : text;
        }
        finally { _processing.Release(); }
    }

    private LocalSpeechEngine GetEngine(SpeechModelOption option, CancellationToken token)
    {
        if (_loadedModel == option && _engine is not null)
            return _engine;

        // Never hold the weights of two models in memory at the same time.
        UnloadEngine();
        LocalSpeechEngine.CheckRuntime(option);
        _engine = LocalSpeechEngine.Load(option, model.ModelFolder(option), token);
        _loadedModel = option;
        return _engine;
    }

    private void UnloadEngine()
    {
        _engine?.Dispose();
        _engine = null;
        _loadedModel = null;
    }

    public void Dispose()
    {
        UnloadEngine();
        _detector?.Dispose();
        _processing.Dispose();
    }

    private static bool IsSpeech(string text) => text.Length > 0 &&
        !(text[0] == '[' && text[^1] == ']' || text[0] == '*' && text[^1] == '*' ||
          text[0] == '(' && text[^1] == ')');
}
