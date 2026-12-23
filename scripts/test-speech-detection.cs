#!/usr/bin/env dotnet
#:property PublishAot=false
#:package NAudio.Core@2.4.0
#:package org.k2fsa.sherpa.onnx@2.0.4
#:package Microsoft.ML.OnnxRuntime.Managed@1.24.4
#:include ../src/TranscrAI/Services/SpeechDetector.cs
#:include ../src/TranscrAI/Services/SpeechWindow.cs
#:include ../src/TranscrAI/Services/SpeechAudio.cs

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using NAudio.Wave;
using TranscrAI.Services;

const int rate = SpeechWindow.SampleRate;
const int frame = SpeechWindow.FrameSize;
static string ScriptFolder([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
    Console.WriteLine($"OK: {scenario}");
}

var model = File.ReadAllBytes(Path.Combine(ScriptFolder(), "../src/TranscrAI/Resources/Raw/silero_vad.onnx"));
Check(Convert.ToHexString(SHA256.HashData(model)) == "F6F4407B41E05E277E7F5CFD9B9AE957B1DFE763C6076A934734C0B448E09B31",
    "Bundled Silero VAD v6.3");
using var detector = new SpeechDetector(model);
float[] Measure(float[] input)
{
    var scores = new float[(input.Length + frame - 1) / frame];
    detector.Measure(new(), input, scores);
    Check(scores.All(p => p is >= 0 and <= 1), "Finite speech probabilities");
    return scores;
}

void NoSpeech(float[] input, string scenario)
{
    var scores = Measure(input);
    var window = SpeechWindow.Select(input, scores, true);
    Check(window == new SpeechWindow(input.Length, 0, 0) &&
        SpeechWindow.Select(input, scores, true, conversation: true) == window, scenario);
}
var noise = new float[5 * rate + 37];
NoSpeech(noise, "Silence including a partial frame");
noise[rate] = .95f;
noise[3 * rate] = -.9f;
NoSpeech(noise, "Separate microphone clicks");
var rng = new Random(41);
for (var i = 0; i < noise.Length; i++)
    noise[i] = (rng.NextSingle() - .5f) * .05f;
NoSpeech(noise, "Sustained background noise");
var expected = Measure(noise);
Check(expected.Min() < expected.Max(), "Detector returns a varying signal on non-silent input");
var track = new SpeechDetector.State();
var split = new float[expected.Length];
detector.Measure(track, noise.AsSpan(0, 50 * frame), split.AsSpan(0, 50));
var tone = new float[3 * rate];
for (var i = 0; i < tone.Length; i++)
    tone[i] = .4f * MathF.Sin(2 * MathF.PI * 100 * i / rate);
NoSpeech(tone, "Steady tone on another track");
detector.Measure(track, noise.AsSpan(50 * frame), split.AsSpan(50));
Check(split.SequenceEqual(expected), "Interleaved sources keep independent detector state");

// Optional short WAV of clean speech. Never download or store a recording.
if (args.Length != 0)
{
    using var reader = new WaveFileReader(args.Single());
    if (reader.TotalTime > TimeSpan.FromSeconds(12))
        throw new ArgumentException("Supply at most 12 seconds of speech.");
    var data = new byte[reader.Length];
    reader.ReadExactly(data);
    var speech = SpeechAudio.ToMono16k(data, reader.WaveFormat);
    var input = new float[speech.Length + 4 * rate];
    foreach (var gain in new[] { 1f, .045f })
    {
        for (var i = 0; i < speech.Length; i++)
            input[2 * rate + i] = speech[i] * gain;
        var window = SpeechWindow.Select(input, Measure(input), true);
        Check(window.Start >= rate && window.Start < 3 * rate &&
            window.End > speech.Length + rate && window.End <= speech.Length + 3 * rate,
            gain == 1 ? "Speech with leading and trailing silence" : "Speech attenuated by 27 dB");
    }
}
