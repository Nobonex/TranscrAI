using System.Buffers.Binary;
using NAudio.Wave;
using Whisper.net;

namespace TranscrAI.Services;

public sealed record TranscriptSegment(TimeSpan Offset, string Source, string Text);
public sealed record TranscriptDocument(string Title, string Language, Guid Revision, TranscriptSegment[] Segments);
public sealed record TranscriptTrack(string File, string Source, TimeSpan Offset, bool Complete);

public sealed class LocalTranscription(LocalSpeechModel model) : IDisposable
{
    private readonly SemaphoreSlim _processing = new(1, 1);
    private WhisperFactory? _factory;
    private const int WindowSeconds = 6;

    public Task ReadAvailableAsync(string language, IReadOnlyList<TranscriptTrack> tracks,
        Dictionary<string, long> positions, Action<TranscriptSegment> publish, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            if (!model.IsReady)
                throw new InvalidOperationException("Installeer eerst het transcriptiemodel.");

            await _processing.WaitAsync(cancellationToken);
            try
            {
                _factory ??= WhisperFactory.FromPath(model.ModelPath);
                using var processor = _factory.CreateBuilder().WithLanguage(language)
                    .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 1, 8)).Build();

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
                    var window = format.AverageBytesPerSecond * WindowSeconds;
                    var buffer = new byte[window];
                    while (reader.Length - reader.Position >= window || (track.Complete && reader.Position < reader.Length))
                    {
                        var offset = track.Offset + TimeSpan.FromSeconds((double)reader.Position / format.AverageBytesPerSecond);
                        var count = reader.Read(buffer, 0, (int)Math.Min(window, reader.Length - reader.Position));
                        if (count == 0)
                            break;

                        var samples = ToMono16k(buffer.AsSpan(0, count), format);
                        if (samples.Length >= 1600 && samples.Any(sample => Math.Abs(sample) > .003f))
                        {
                            var segments = new List<TranscriptSegment>();
                            await foreach (var segment in processor.ProcessAsync(samples, cancellationToken))
                            {
                                var text = segment.Text.Trim();
                                if (text.Length > 0)
                                    segments.Add(new TranscriptSegment(offset + segment.Start, track.Source, text));
                            }
                            foreach (var segment in segments)
                                publish(segment);
                        }
                        positions[track.File] = reader.Position;
                    }
                }
            }
            finally { _processing.Release(); }
        }, cancellationToken);

    public void Dispose()
    {
        _factory?.Dispose();
        _processing.Dispose();
    }

    private static float[] ToMono16k(ReadOnlySpan<byte> audio, WaveFormat format)
    {
        var encoding = format is WaveFormatExtensible extended ? extended.ToStandardWaveFormat().Encoding : format.Encoding;
        var frames = audio.Length / format.BlockAlign;
        var output = new float[(int)((long)frames * 16000 / format.SampleRate)];
        var width = format.BitsPerSample / 8;
        for (var index = 0; index < output.Length; index++)
        {
            var start = index * (long)format.SampleRate / 16000;
            var end = Math.Max(start + 1, (index + 1L) * format.SampleRate / 16000);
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
