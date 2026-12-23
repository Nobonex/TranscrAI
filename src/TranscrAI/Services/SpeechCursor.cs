using NAudio.Wave;

namespace TranscrAI.Services;

// One growing WAV per cursor. Buffer at most one passage and one read ahead;
// Position tracks bytes already read, _consumed tracks samples already committed.
internal sealed class SpeechCursor
{
    private const int Rate = SpeechWindow.SampleRate;
    private const int Frame = SpeechWindow.FrameSize;
    private readonly SpeechDetector.State _state = new();
    private readonly float[] _samples = new float[SpeechWindow.MaxSamples + Rate];
    private readonly float[] _scores = new float[(SpeechWindow.MaxSamples + Rate + Frame - 1) / Frame];
    private int _count;
    private int _measured;
    private long _consumed;
    private static long _nextTrack;
    internal long TrackId { get; } = Interlocked.Increment(ref _nextTrack);
    internal TimeSpan LastSpeechStart { get; private set; }
    internal TimeSpan LastSpeechEnd { get; private set; }
    internal long Position { get; private set; }

    internal async Task ReadAsync(WaveFileReader reader, bool complete, SpeechDetector detector,
        Func<TimeSpan, ReadOnlyMemory<float>, Task> recognize, CancellationToken token, bool conversation = false)
    {
        var format = reader.WaveFormat;
        var bytes = (long)format.SampleRate * format.BlockAlign;
        if (format.SampleRate <= 0 || format.BlockAlign <= 0 || bytes > 16 * 1024 * 1024 || reader.Length < Position ||
            (complete && reader.Length % format.BlockAlign != 0))
            throw new InvalidDataException("Ongeldig audiofragment voor transcriptie.");

        reader.Position = Position;
        byte[]? buffer = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var remaining = reader.Length - Position;
            var final = complete && remaining == 0;
            var frames = final ? (_count + Frame - 1) / Frame : _count / Frame;
            if (frames > _measured)
            {
                detector.Measure(_state, _samples.AsSpan(_measured * Frame, _count - _measured * Frame),
                    _scores.AsSpan(_measured, frames - _measured));
                _measured = frames;
            }

            var window = SpeechWindow.Select(_samples.AsSpan(0, _count), _scores.AsSpan(0, frames), final, conversation);
            if (window.Consumed != 0)
            {
                if (window.End > window.Start)
                {
                    var offset = TimeSpan.FromSeconds((double)(_consumed + window.Start) / Rate);
                    await recognize(offset, _samples.AsMemory(window.Start, window.End - window.Start));
                    LastSpeechStart = offset;
                    LastSpeechEnd = TimeSpan.FromSeconds((double)(_consumed + window.End) / Rate);
                }
                // Commit only after recognition succeeds. An interrupted read can be retried.
                _consumed += window.Consumed;
                _count -= window.Consumed;
                _measured = _count == 0 ? 0 : frames - window.Consumed / Frame;
                Array.Copy(_samples, window.Consumed, _samples, 0, _count);
                Array.Copy(_scores, window.Consumed / Frame, _scores, 0, _measured);
                continue;
            }

            // Whole seconds keep the resampling phase stable, including at 44.1 kHz.
            if (remaining == 0 || (!complete && remaining < bytes))
                return;
            buffer ??= new byte[bytes];
            var size = (int)Math.Min(remaining, bytes);
            reader.ReadExactly(buffer, 0, size);
            var mono = SpeechAudio.ToMono16k(buffer.AsSpan(0, size), format);
            mono.CopyTo(_samples, _count);
            _count += mono.Length;
            Position = reader.Position;
        }
    }
}
