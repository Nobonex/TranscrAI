#!/usr/bin/env dotnet
#:property PublishAot=false
#:property AllowUnsafeBlocks=true
#:package NAudio.Core@2.4.0
#:package org.k2fsa.sherpa.onnx@2.0.4
#:package Microsoft.ML.OnnxRuntime.Managed@1.24.4
#:package Whisper.net@1.9.1
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Services/LocalSpeechModel.cs
#:include ../src/TranscrAI/Services/LocalSpeechEngine.cs
#:include ../src/TranscrAI/Services/LocalTranscription.cs
#:include ../src/TranscrAI/Services/SpeechWindow.cs
#:include ../src/TranscrAI/Services/SpeechAudio.cs
#:include ../src/TranscrAI/Services/SpeechDetector.cs
#:include ../src/TranscrAI/Services/SpeechCursor.cs
#:include ../src/TranscrAI/Services/ParakeetPassages.cs
#:include ../src/TranscrAI/Services/ParakeetRecognizer.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Services/PersonalDictionary.cs
#:include ../src/TranscrAI/Services/LocalJson.cs
#:include ../src/TranscrAI/Services/DutchTranscript.cs

using TranscrAI.Services;

if (args.Length != 2 && !(args.Length == 3 && args[2] == "--install"))
    throw new ArgumentException("Expected: data directory containing Models/, FLEURS nl_nl dev directory, optional --install.");
FileSystem.AppDataDirectory = Path.GetFullPath(args[0]);
using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
var models = new LocalSpeechModel(http);
var ultra = SpeechModelCatalog.ParakeetUltra;
if (args.Length == 3)
    await models.InstallAsync(ultra, new Progress<string>(), default);
using var speech = new LocalTranscription(models);
if (!await speech.PrepareAsync(ultra))
    throw new Exception("Parakeet Ultra is missing or corrupt.");
var tracks = new TranscriptTrack[]
{
    new(Path.Combine(args[1], "15285589950436800967.wav"), "Microfoon", TimeSpan.Zero, true),
    new(Path.Combine(args[1], "165998319534607478.wav"), "Systeemgeluid", TimeSpan.FromSeconds(15), true)
};
var segments = new List<TranscriptSegment>();
var positions = new Dictionary<string, SpeechCursor?>();
await speech.ReadAvailableAsync(ultra, "auto", tracks, positions, segments.Add);
if (!segments.Any(s => s.Source == "Microfoon" && s.Text.Contains("explosie", StringComparison.OrdinalIgnoreCase)) ||
    !segments.Any(s => s.Source == "Systeemgeluid" && s.Offset >= tracks[1].Offset &&
        s.Text.Contains("staten", StringComparison.OrdinalIgnoreCase)) ||
    segments.Any(s => s.End is null || s.Offset >= s.End))
    throw new Exception("Unexpected recognition: " + string.Join(" / ", segments.Select(s => s.Text)));
Console.WriteLine("OK: UltraDutchBothTracks");
var initial = segments.ToArray();
await speech.ReadAvailableAsync(ultra, "auto", tracks, positions, segments.Add);
if (!segments.SequenceEqual(initial))
    throw new Exception("Repeated a closed track.");
segments.Clear();
await speech.ReadAvailableAsync(ultra, "auto", tracks, [], segments.Add);
if (!segments.SequenceEqual(initial))
    throw new Exception("Re-transcription changed.");
Console.WriteLine("OK: UltraReprocessOnce");

internal static class FileSystem
{
    public static string AppDataDirectory { get; set; } = "";
    public static Task<Stream> OpenAppPackageFileAsync(string name) =>
        Task.FromResult<Stream>(File.OpenRead(Path.Combine("src/TranscrAI/Resources/Raw", name)));
}
