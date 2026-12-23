using System.Buffers.Binary;
using NAudio.Dmo;
using NAudio.Wave;

namespace TranscrAI.Services;

internal static class SpeechAudio
{
    private const int SampleRate = SpeechWindow.SampleRate;

    private static WaveFormatEncoding GetEncoding(WaveFormat format)
    {
        if (format.Encoding != WaveFormatEncoding.Extensible)
            return format.Encoding;

        // WaveFileReader returns WaveFormatExtraData for WASAPI WAVs. The subtype
        // follows the valid bit count (2 bytes) and channel mask (4 bytes).
        var subtype = format switch
        {
            WaveFormatExtensible extended => extended.SubFormat,
            WaveFormatExtraData { ExtraSize: >= 22 } extra => new Guid(extra.ExtraData.AsSpan(6, 16)),
            _ => Guid.Empty
        };
        if (subtype == AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT)
            return WaveFormatEncoding.IeeeFloat;
        if (subtype == AudioMediaSubtypes.MEDIASUBTYPE_PCM)
            return WaveFormatEncoding.Pcm;
        throw new InvalidDataException("Onbekend uitgebreid audioformaat.");
    }

    internal static float[] ToMono16k(ReadOnlySpan<byte> audio, WaveFormat format)
    {
        var encoding = GetEncoding(format);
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
                    var value = (encoding, width) switch
                    {
                        (WaveFormatEncoding.Pcm, 1) => (sample[0] - 128) / 128d,
                        (WaveFormatEncoding.Pcm, 2) => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768d,
                        (WaveFormatEncoding.Pcm, 3) => ((sample[0] | sample[1] << 8 | sample[2] << 16) << 8) / 2147483648d,
                        (WaveFormatEncoding.Pcm, 4) => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2147483648d,
                        (WaveFormatEncoding.IeeeFloat, 4) => BinaryPrimitives.ReadSingleLittleEndian(sample),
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

    // Review reads the original WAV rather than replaying the live VAD decisions.
    // Even a long turn or an invalid timestamp must never allocate a whole recording.
    internal static float[] ReadClip(string file, TimeSpan start, TimeSpan end)
    {
        using var reader = new WaveFileReader(file);
        var format = reader.WaveFormat;
        if (format.BlockAlign <= 0 || format.SampleRate <= 0 ||
            (long)format.BlockAlign * format.SampleRate > 16 * 1024 * 1024)
            throw new InvalidDataException("Ongeldig audioformaat.");
        var first = Math.Max(0, (long)(start.TotalSeconds * format.SampleRate));
        var last = Math.Min(reader.Length / format.BlockAlign, (long)(end.TotalSeconds * format.SampleRate));
        if (last - first < format.SampleRate / 5)
            return [];
        reader.Position = first * format.BlockAlign;
        var frames = Math.Min(last - first, SpeechWindow.MaxSamples * (long)format.SampleRate / SampleRate);
        var buffer = new byte[checked((int)(frames * format.BlockAlign))];
        reader.ReadExactly(buffer);
        return ToMono16k(buffer, format);
    }

    // Only the independent review pass sees this filtered copy. Attenuate rumble
    // below ~65 Hz and smooth the gain through quiet 20 ms frames, never hard-gate.
    internal static void PrepareReview(Span<float> samples)
    {
        const int frame = SampleRate / 50;
        if (samples.Length == 0)
            return;
        float low = 0, peak = 0;
        var levels = new float[(samples.Length + frame - 1) / frame];
        for (var i = 0; i < samples.Length; i++)
        {
            low += .025f * (samples[i] - low);
            samples[i] -= low;
            peak = Math.Max(peak, Math.Abs(samples[i]));
            levels[i / frame] += samples[i] * samples[i];
        }
        if (peak == 0)
            return;
        var sorted = levels.ToArray();
        Array.Sort(sorted);
        var floor = Math.Min(sorted[sorted.Length / 10], sorted[^1] / 100);
        var gain = Math.Clamp(.35f / peak, 1, 12);
        float envelope = 1;
        for (var i = 0; i < samples.Length; i++)
        {
            var target = levels[i / frame] <= 2 * floor ? .6f : 1f;
            envelope += (target - envelope) * (target > envelope ? .025f : .002f);
            samples[i] = Math.Clamp(samples[i] * gain * envelope, -1, 1);
        }
    }
}
