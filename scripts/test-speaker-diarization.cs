#!/usr/bin/env dotnet
#:property PublishAot=false
#:property AllowUnsafeBlocks=true
#:package NAudio.Core@2.4.0
#:package org.k2fsa.sherpa.onnx@2.0.4
#:include ../src/TranscrAI/Services/SpeakerDiarization.cs
#:include ../src/TranscrAI/Services/TranscriptSpeakers.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Services/SpeakerDiarizer.cs
#:include ../src/TranscrAI/Services/SpeechAudio.cs
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Services/SpeechWindow.cs
#:include ../src/TranscrAI/Services/LocalSpeechModel.cs
#:include ../src/TranscrAI/Services/ParakeetRecognizer.cs

using TranscrAI.Services;

// Optional arguments: app data directory (containing Models/) and a two-speaker WAV.
// The integration test never downloads models or copies recordings.
using var http = new HttpClient();
var model = new LocalSpeechModel(http);
var cancelled = new CancellationToken(canceled: true);
try
{
    _ = SpeakerDiarization.AnalyzeTrack("missing.wav", model, cancelled).ToArray();
    throw new Exception("Cancelled speaker analysis opened a file.");
}
catch (OperationCanceledException) { }
try
{
    _ = SpeakerDiarization.Analyze(new float[SpeakerDiarization.MaxSeconds * 16_000 + 1], model, default);
    throw new Exception("Oversized input accepted.");
}
catch (ArgumentOutOfRangeException) { }

if (args.Length == 0)
{
    Console.WriteLine("OK: cancellation and bounded input. Supply app data directory and two-speaker WAV to run native test.");
    return;
}

if (args.Length is not 2 and not 3 || args.Length == 3 && args[2] != "--overlap")
    throw new ArgumentException("Expected app data directory, two-speaker WAV and optional --overlap.");
FileSystem.AppDataDirectory = args[0];
foreach (var option in SpeakerDiarization.Models)
    if (!await model.CheckAsync(option, default))
        throw new Exception($"Missing or invalid model: {option.Name}.");

if (SpeakerDiarization.Analyze(new float[16_000 * 3], model, default).Length != 0)
    throw new Exception("Speech detected in silence.");
PaddedToneHasNoSpeaker(model);
var turns = SpeakerDiarization.AnalyzeTrack(args[1], model, default).ToArray();
if (!turns.Select(t => t.Speaker).Distinct().SequenceEqual([1, 2]) ||
    turns.Any(t => t.Start < TimeSpan.Zero || t.End <= t.Start) ||
    !turns.SequenceEqual(turns.OrderBy(t => t.Start)))
    throw new Exception("Expected ordered turns for two speakers in a short recording.");
if (args.Length == 3 && !turns.Any(t => turns.Any(other =>
    other.Speaker != t.Speaker && t.Start < other.End && other.Start < t.End)))
    throw new Exception("Expected overlapping turns.");
Console.WriteLine($"OK: {turns.Length} turns for two speakers.");

static void PaddedToneHasNoSpeaker(LocalSpeechModel model)
{
    // At 12.6 s the last pyannote window is padded. sherpa-onnx 2.0.3
    // terminated the process when a speaker was detected only in that padding.
    var tone = new float[201_600];
    for (var i = 0; i < tone.Length; i++)
        tone[i] = .8f * (float)Math.Sin(2 * Math.PI * 100 * i / SpeechWindow.SampleRate);
    if (SpeakerDiarization.Analyze(tone, model, default).Length != 0)
        throw new Exception("A 100 Hz tone was labelled as speech.");
    Console.WriteLine("OK: PaddedToneHasNoSpeaker");
}

internal static class FileSystem
{
    internal static string AppDataDirectory { get; set; } = "";
}

namespace TranscrAI.Services
{
    internal static class LocalTranscription
    {
        internal const int SampleRate = SpeechWindow.SampleRate;
    }
}
