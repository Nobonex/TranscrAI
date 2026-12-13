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
}
