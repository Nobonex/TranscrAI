using System.Buffers.Binary;
using NAudio.Wave;

namespace TranscrAI.Services;

public sealed record TranscriptSegment(TimeSpan Offset, string Source, string Text);
public sealed record TranscriptDocument(string Title, string Language, Guid Revision, TranscriptSegment[] Segments);
public sealed record TranscriptTrack(string File, string Source, TimeSpan Offset, bool Complete);

public sealed class LocalTranscription(LocalSpeechModel model) : IDisposable
{
    private readonly SemaphoreSlim _processing = new(1, 1);
    private LocalSpeechEngine? _engine;
    private SpeechModelOption? _loadedModel;
    internal const int SampleRate = 16_000;
    private const int MinimumSeconds = 2;
    private const int TargetSeconds = 6;
    private const int MaximumSeconds = 7;
    private const float SilenceLevel = .003f;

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
                    var buffer = new byte[format.AverageBytesPerSecond * MaximumSeconds];
                    while (reader.Length - reader.Position >= minimum || (track.Complete && reader.Position < reader.Length))
                    {
                        var position = reader.Position;
                        var offset = track.Offset + TimeSpan.FromSeconds((double)reader.Position / format.AverageBytesPerSecond);
                        var count = reader.Read(buffer, 0, (int)Math.Min(buffer.Length, reader.Length - reader.Position));
                        if (count == 0)
                            break;

                        var samples = ToMono16k(buffer.AsSpan(0, count), format);
                        var cut = ChooseCut(samples, track.Complete && reader.Position == reader.Length);
                        if (cut == 0)
                            break;

                        var speechEnd = LastSpeechSample(samples.AsSpan(0, cut));
                        // Keep a short tail so quiet endings are decoded in context.
                        var speechLength = Math.Min(cut, speechEnd + SampleRate / 5);
                        if (speechEnd > 0 && speechLength >= SampleRate / 10)
                        {
                            var segments = new List<TranscriptSegment>();
                            await engine.RecognizeAsync(samples, speechLength, language, (segmentStart, value) =>
                            {
                                var text = value.Trim();
                                if (IsSpeech(text))
                                    segments.Add(new TranscriptSegment(offset + segmentStart, track.Source, text));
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

    private static int ChooseCut(ReadOnlySpan<float> samples, bool lastWindow)
    {
        if (lastWindow)
            return samples.Length;

        const int halfPause = SampleRate / 20;
        const int step = SampleRate / 50;
        const int target = TargetSeconds * SampleRate;
        const int maximumDistance = SampleRate * 3 / 2;
        if (samples.Length < target)
        {
            // An utterance followed by a pause can be published without waiting for a full window.
            return samples.Length - LastSpeechSample(samples) >= SampleRate ? samples.Length : 0;
        }
        for (var distance = 0; distance <= maximumDistance; distance += step)
        {
            if (IsQuietAt(samples, target - distance, halfPause))
                return target - distance;
            if (distance > 0 && IsQuietAt(samples, target + distance, halfPause))
                return target + distance;
        }

        // Prefer a natural pause. For continuous speech, cap how long live text waits.
        return samples.Length >= MaximumSeconds * SampleRate ? samples.Length : 0;
    }

    private static int LastSpeechSample(ReadOnlySpan<float> samples)
    {
        var end = samples.Length;
        while (end > 0 && Math.Abs(samples[end - 1]) <= SilenceLevel)
            end--;
        return end;
    }

    private static bool IsQuietAt(ReadOnlySpan<float> samples, int center, int halfPause)
    {
        if (center + halfPause > samples.Length)
            return false;
        foreach (var sample in samples[(center - halfPause)..(center + halfPause)])
            if (Math.Abs(sample) > SilenceLevel)
                return false;
        return true;
    }

    private static bool IsSpeech(string text) => text.Length > 0 &&
        !(text[0] == '[' && text[^1] == ']' || text[0] == '*' && text[^1] == '*' ||
          text[0] == '(' && text[^1] == ')');

    private static float[] ToMono16k(ReadOnlySpan<byte> audio, WaveFormat format)
    {
        var encoding = format is WaveFormatExtensible extended ? extended.ToStandardWaveFormat().Encoding : format.Encoding;
        var frames = audio.Length / format.BlockAlign;
        var output = new float[(int)((long)frames * SampleRate / format.SampleRate)];
        var width = format.BitsPerSample / 8;
        for (var index = 0; index < output.Length; index++)
        {
            var start = index * (long)format.SampleRate / SampleRate;
            var end = Math.Max(start + 1, (index + 1L) * format.SampleRate / SampleRate);
            double sum = 0;
            for (var frame = start; frame < end; frame++)
            {
                for (var channel = 0; channel < format.Channels; channel++)
                {
                    var sample = audio[((int)frame * format.BlockAlign + channel * width)..];
                    var value = width switch
                    {
                        1 => (sample[0] - 128) / 128d,
                        2 => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768d,
                        3 => ((sample[0] | sample[1] << 8 | sample[2] << 16) << 8) / 2147483648d,
                        4 when encoding == WaveFormatEncoding.IeeeFloat => BinaryPrimitives.ReadSingleLittleEndian(sample),
                        4 => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2147483648d,
                        _ => throw new InvalidDataException("Niet-ondersteund audioformaat.")
                    };
                    if (double.IsFinite(value))
                        sum += value;
                }
            }
            output[index] = (float)Math.Clamp(sum / ((end - start) * format.Channels), -1, 1);
        }
        return output;
    }
}
