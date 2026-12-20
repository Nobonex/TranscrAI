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
    private SpeechModelOption? _loadedModel;
    internal const int SampleRate = SpeechWindow.SampleRate;
    private const int MinimumSeconds = 2;

    public async Task<bool> PrepareAsync(SpeechModelOption option, IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var installed = await model.CheckAsync(option, cancellationToken);
        if (installed)
            progress?.Report("Model laden…");

        await Task.Run(async () =>
        {
            await _processing.WaitAsync(cancellationToken);
            try
            {
                if (installed)
                    GetEngine(option);
                else
                    LocalSpeechEngine.CheckRuntime(option);
            }
            finally { _processing.Release(); }
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return installed;
    }

    public Task ReadAvailableAsync(SpeechModelOption option, string language, IReadOnlyList<TranscriptTrack> tracks,
        Dictionary<string, long> positions, Action<TranscriptSegment> publish, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            await _processing.WaitAsync(cancellationToken);
            try
            {
                var engine = GetEngine(option);
                var vocabulary = dictionary?.Current ?? Vocabulary.Empty;
                foreach (var track in tracks)
                {
                    cancellationToken.ThrowIfCancellationRequested();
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
                    var format = reader.WaveFormat;
                    var start = positions.GetValueOrDefault(track.File);
                    reader.Position = start;
                    var minimum = format.AverageBytesPerSecond * MinimumSeconds;
                    if (start >= reader.Length)
                        continue;

                    var liveBytes = format.AverageBytesPerSecond * SpeechWindow.LiveSeconds;
                    var finalBytes = format.AverageBytesPerSecond * SpeechWindow.FinalSeconds;
                    var buffer = new byte[track.Complete ? finalBytes : liveBytes];
                    while (reader.Length - reader.Position >= minimum || (track.Complete && reader.Position < reader.Length))
                    {
                        var position = reader.Position;
                        var offset = track.Offset + TimeSpan.FromSeconds((double)reader.Position / format.AverageBytesPerSecond);
                        // Keep a short final remainder with its preceding speech when it fits.
                        var remaining = reader.Length - position;
                        var size = remaining <= buffer.Length ? (int)remaining : liveBytes;
                        var count = reader.Read(buffer, 0, size);
                        if (count == 0)
                            break;

                        var samples = SpeechAudio.ToMono16k(buffer.AsSpan(0, count), format);
                        var window = SpeechWindow.Select(samples, track.Complete && reader.Position == reader.Length);
                        var cut = window.Consumed;
                        if (cut == 0)
                            break;

                        var speechLength = window.End - window.Start;
                        if (speechLength >= SampleRate / 10)
                        {
                            offset += TimeSpan.FromSeconds((double)window.Start / SampleRate);
                            var speech = samples.AsMemory(window.Start, speechLength);
                            var segments = new List<TranscriptSegment>();
                            await engine.RecognizeAsync(speech, language, vocabulary, (segmentStart, segmentEnd, value) =>
                            {
                                var text = value.Trim();
                                if (IsSpeech(text))
                                {
                                    var duration = TimeSpan.FromSeconds((double)speechLength / SampleRate);
                                    var startTime = TimeSpan.FromTicks(Math.Clamp(segmentStart.Ticks, 0, duration.Ticks));
                                    var endTime = TimeSpan.FromTicks(Math.Clamp(segmentEnd.Ticks, startTime.Ticks, duration.Ticks));
                                    var corrected = vocabulary.Apply(text);
                                    segments.Add(new TranscriptSegment(offset + startTime, track.Source, text)
                                    {
                                        End = offset + endTime,
                                        CheckLanguage = language == "nl" && DutchTranscript.LooksEnglish(corrected)
                                    }.Correct(corrected));
                                }
                            }, cancellationToken);
                            foreach (var segment in segments)
                                publish(segment);
                        }
                        var consumed = cut == samples.Length ? count :
                            (int)((long)cut * format.SampleRate / SampleRate) * format.BlockAlign;
                        reader.Position = position + consumed;
                        positions[track.File] = reader.Position;
                    }
                }
            }
            finally { _processing.Release(); }
        }, cancellationToken);

    internal async Task<string> ReadOverlapAsync(SpeechModelOption option, string language,
        TranscriptTrack track, TimeSpan start, TimeSpan end, CancellationToken token)
    {
        await _processing.WaitAsync(token);
        try
        {
            using var reader = new WaveFileReader(track.File);
            var format = reader.WaveFormat;
            var first = Math.Max(0, (long)((start - track.Offset).TotalSeconds * format.SampleRate));
            var last = Math.Min(reader.Length / format.BlockAlign,
                (long)((end - track.Offset).TotalSeconds * format.SampleRate));
            if (last - first < format.SampleRate / 2)
                return "";
            reader.Position = first * format.BlockAlign;
            var frames = Math.Min(last - first, SpeechWindow.FinalSeconds * (long)format.SampleRate);
            var buffer = new byte[checked((int)(frames * format.BlockAlign))];
            reader.ReadExactly(buffer);
            var samples = SpeechAudio.ToMono16k(buffer, format);
            var pieces = new List<string>();
            var vocabulary = dictionary?.Current ?? Vocabulary.Empty;
            await GetEngine(option).RecognizeAsync(samples, language, vocabulary, (_, _, text) =>
            {
                if (IsSpeech(text.Trim()))
                    pieces.Add(text.Trim());
            }, token);
            return vocabulary.Apply(string.Join(" ", pieces));
        }
        finally { _processing.Release(); }
    }

    private LocalSpeechEngine GetEngine(SpeechModelOption option)
    {
        if (_loadedModel == option && _engine is not null)
            return _engine;

        // Never hold the weights of two models in memory at the same time.
        _engine?.Dispose();
        _engine = null;
        _loadedModel = null;
        LocalSpeechEngine.CheckRuntime(option);
        _engine = LocalSpeechEngine.Load(option, model.ModelFolder(option));
        _loadedModel = option;
        return _engine;
    }

    public void Dispose()
    {
        _engine?.Dispose();
        _processing.Dispose();
    }

    private static bool IsSpeech(string text) => text.Length > 0 &&
        !(text[0] == '[' && text[^1] == ']' || text[0] == '*' && text[^1] == '*' ||
          text[0] == '(' && text[^1] == ')');
}
