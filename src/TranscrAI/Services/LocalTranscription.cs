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

                        var samples = ToMono16k(buffer.AsSpan(0, count), format);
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
                            await engine.RecognizeAsync(speech, language, (segmentStart, value) =>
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
