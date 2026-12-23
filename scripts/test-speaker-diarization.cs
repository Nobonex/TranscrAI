#!/usr/bin/env dotnet
#:property PublishAot=false
#:property AllowUnsafeBlocks=true
#:package NAudio.Core@2.4.0
#:package org.k2fsa.sherpa.onnx@2.0.4
#:include ../src/TranscrAI/Services/SpeakerDiarization.cs
#:include ../src/TranscrAI/Services/TranscriptSpeakers.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Services/SpeakerDiarizer.cs
#:include ../src/TranscrAI/Services/SpeakerEmbedding.cs
#:include ../src/TranscrAI/Services/SpeakerContinuity.cs
#:include ../src/TranscrAI/Services/SpeechAudio.cs
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Services/SpeechWindow.cs
#:include ../src/TranscrAI/Services/LocalSpeechModel.cs
#:include ../src/TranscrAI/Services/ParakeetRecognizer.cs

using TranscrAI.Services;
using NAudio.Wave;

// Optional arguments: app data directory (containing Models/) and a two-speaker WAV.
// The long test repeats a public test sample in a temporary WAV. No downloads.
using var http = new HttpClient();
var model = new LocalSpeechModel(http);
var memory = new SpeakerContinuity();
var first = memory.Assign(new() { [1] = [3, 0], [2] = [0, 9] });
var reordered = memory.Assign(new() { [1] = [0, 1], [2] = [2, .1f], [3] = null });
if (first[1] != 1 || first[2] != 2 || reordered[1] != 2 || reordered[2] != 1 || reordered[3] != 3)
    throw new Exception("Speaker identity depends on local cluster order.");
Console.WriteLine("OK: MatchAcrossReorderedBlocks");
var unsure = memory.Assign(new() { [1] = [1, 1], [2] = [1, 0], [3] = [1, .01f], [4] = [float.NaN, 0] });
if (unsure.Values.Any(id => id <= 3) || unsure.Values.Distinct().Count() != 4)
    throw new Exception("Ambiguous, competing or invalid voice was merged.");
Console.WriteLine("OK: KeepAmbiguousVoicesSeparate");
var mixed = new[] { new SpeakerTurn(TimeSpan.Zero, TimeSpan.FromSeconds(4), 1),
    new SpeakerTurn(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), 2) };
new SpeakerContinuity().Match(mixed, new float[64_000],
    _ => throw new Exception("Overlapping samples used as a voice reference."), default);
Console.WriteLine("OK: ExcludeMixedVoiceSamples");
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
if (args.Length == 3)
    return; // A sample made to test overlap need not contain any isolated speech.
var acrossPause = new SpeakerContinuity();
var beforePause = SpeakerDiarization.AnalyzeTrack(args[1], model, default, acrossPause, true).ToArray();
var afterPause = SpeakerDiarization.AnalyzeTrack(args[1], model, default, acrossPause, true).ToArray();
if (!beforePause.SequenceEqual(afterPause) || beforePause.Select(t => t.Speaker).Distinct().Count() != 2)
    throw new Exception("Expected two repeatable voices with at least 1.5 s of clean speech each.");
Console.WriteLine("OK: NativeSpeakersAcrossPause");
var temp = Directory.CreateTempSubdirectory("stemmen-");
try
{
    var file = Path.Combine(temp.FullName, "gesprek.wav");
    using var reader = new WaveFileReader(args[1]);
    var block = reader.WaveFormat.AverageBytesPerSecond * SpeakerDiarization.MaxSeconds;
    if (reader.Length > block)
        throw new ArgumentException("Expected a sample of at most five minutes.");
    using (var writer = new WaveFileWriter(file, reader.WaveFormat))
    {
        reader.CopyTo(writer);
        var zeros = new byte[reader.WaveFormat.AverageBytesPerSecond];
        for (var remaining = block - reader.Length; remaining > 0; remaining -= zeros.Length)
            writer.Write(zeros, 0, (int)Math.Min(remaining, zeros.Length));
        reader.Position = 0;
        reader.CopyTo(writer);
    }
    var longer = SpeakerDiarization.AnalyzeTrack(file, model, default, new SpeakerContinuity()).ToArray();
    var boundary = TimeSpan.FromSeconds(SpeakerDiarization.MaxSeconds);
    if (!longer.Where(t => t.Start < boundary).Select(t => t.Speaker).Distinct().SequenceEqual([1, 2]) ||
        !longer.Where(t => t.Start >= boundary).Select(t => t.Speaker).Distinct().SequenceEqual([1, 2]))
        throw new Exception("Lost the identities at the five-minute boundary.");
    Console.WriteLine("OK: NativeSpeakersAcrossFiveMinutes");
}
finally { temp.Delete(true); }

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
