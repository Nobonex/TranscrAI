#!/usr/bin/env dotnet
#:property PublishAot=false
#:package NAudio.Core@2.4.0
#:include ../src/TranscrAI/Services/SpeechAudio.cs
#:include ../src/TranscrAI/Services/SpeechWindow.cs

using System.Runtime.InteropServices;
using NAudio.Wave;
using TranscrAI.Services;

static float[] Decode(byte[] wav)
{
    using var reader = new WaveFileReader(new MemoryStream(wav));
    var audio = new byte[reader.Length];
    reader.ReadExactly(audio);
    return SpeechAudio.ToMono16k(audio, reader.WaveFormat);
}

static void Check(string name, float[] actual, params float[] expected)
{
    if (!actual.SequenceEqual(expected))
        throw new InvalidOperationException($"{name}: {string.Join(", ", actual)}");
    Console.WriteLine($"OK: {name}");
}

// WASAPI stereo: three frames per 16 kHz sample. Exercise the same WAV round trip as capture.
var format = new WaveFormatExtensible(48_000, 32, 2);
float[] stereo = [.125f, 0, .125f, 0, .125f, 0, -.25f, -.5f, -.25f, -.5f, -.25f, -.5f];
var bytes = MemoryMarshal.AsBytes(stereo.AsSpan()).ToArray();
using var stream = new MemoryStream();
using (var writer = new WaveFileWriter(stream, format))
    writer.Write(bytes, 0, bytes.Length);
var wav = stream.ToArray();
Check("WASAPI float WAV", Decode(wav), .0625f, -.375f);
Check("Direct float format", SpeechAudio.ToMono16k(bytes, format), .0625f, -.375f);

// Identical 32-bit samples, but the subtype now specifies signed PCM.
var subtype = wav.AsSpan().IndexOf(format.SubFormat.ToByteArray());
wav[subtype] = 1;
Check("Extensible PCM32 WAV", Decode(wav), .2421875f, -.509765625f);
Check("Mono PCM16", SpeechAudio.ToMono16k([0, 64, 0, 128], new WaveFormat(16_000, 16, 1)), .5f, -1f);

wav[subtype] = 99;
try
{
    Decode(wav);
    throw new InvalidOperationException("Unknown subtype accepted as PCM");
}
catch (InvalidDataException)
{
    Console.WriteLine("OK: Unknown subtype rejected");
}
