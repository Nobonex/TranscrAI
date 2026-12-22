#!/usr/bin/env dotnet
#:property PublishAot=false
#:property AllowUnsafeBlocks=true
#:property DefineConstants=WINDOWS
#:package NAudio.Core@2.4.0
#:package org.k2fsa.sherpa.onnx@2.0.4
#:package Microsoft.ML.OnnxRuntime.Managed@1.24.4
#:package Whisper.net@1.9.1
#:package Whisper.net.Runtime@1.9.1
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
#:include ../src/TranscrAI/Platforms/Windows/VoxtralEngine.cs

using System.Diagnostics;
using NAudio.Wave;
using TranscrAI.Services;

// Use a built Windows app, a local GGUF and two Dutch FLEURS dev clips.
// The mock download and model removal use only a disposable test directory.
if (args.Length < 3)
    throw new ArgumentException("Expected: TranscrAI build directory, Voxtral GGUF file, FLEURS nl_nl dev directory.");
AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", Path.GetFullPath(args[0]) + Path.DirectorySeparatorChar);
var model = SpeechModelCatalog.Voxtral;
using var http = new HttpClient(new Download(args[1]));
var files = new LocalSpeechModel(http);
var folder = FileSystem.AppDataDirectory;
var tests = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine($"OK: {name}");
    tests++;
}

try
{
    var dictionary = new PersonalDictionary(Path.Combine(folder, "terms.json"));
    await dictionary.UpdateAsync(null, new VocabularyEntry("Knaleffect", "explosie"));
    using var speech = new LocalTranscription(files, dictionary);
    Check(!await speech.PrepareAsync(model), "MissingVoxtral");
    await files.InstallAsync(model, new Progress<string>(), default);
    Check(await speech.PrepareAsync(model), "VerifiedVoxtralLoad");

    TranscriptTrack MakeTrack(string file, string source, int offset, int repetitions = 1)
    {
        var path = Path.Combine(folder, file);
        using var sample = new WaveFileReader(Path.Combine(args[2], file));
        using var writer = new WaveFileWriter(path, sample.WaveFormat);
        var silence = new byte[3 * sample.WaveFormat.AverageBytesPerSecond];
        for (var i = 0; i < repetitions; i++)
        {
            sample.Position = 0;
            sample.CopyTo(writer);
            writer.Write(silence, 0, silence.Length);
        }
        return new(path, source, TimeSpan.FromSeconds(offset), false);
    }

    var mic = MakeTrack("15285589950436800967.wav", "Microfoon", 5);
    var system = MakeTrack("165998319534607478.wav", "Systeemgeluid", 25);
    var positions = new Dictionary<string, SpeechCursor?>();
    var segments = new List<TranscriptSegment>();
    Task Read(params TranscriptTrack[] tracks) =>
        speech.ReadAvailableAsync(model, "auto", tracks, positions, segments.Add);
    await Read(mic, system);
    Check(segments.Any(s => s.Source == mic.Source && s.Offset >= mic.Offset && s.End > s.Offset &&
        s.Text.Contains("Knaleffect") && s.OriginalText!.Contains("explosie")), "LiveVoxtralDictionaryAndTime");
    Check(segments.Any(s => s.Source == system.Source && s.Offset >= system.Offset && s.End > s.Offset &&
        s.Text.Contains("staten", StringComparison.OrdinalIgnoreCase)) &&
        segments.Where(s => s.Source == system.Source).All(s => !s.Text.Contains("Knaleffect")), "SeparateVoxtralTracks");
    // Same WAV prefix, now with another utterance after reading the other source.
    var before = segments.Count;
    MakeTrack(Path.GetFileName(mic.File), mic.Source, 5, repetitions: 2);
    await Read(mic, system);
    Check(segments.Skip(before).ToArray() is [var next] && next.Source == mic.Source &&
        next.Offset >= mic.Offset + TimeSpan.FromSeconds(7) &&
        next.Text.Split("Knaleffect").Length == 2 && !next.Text.Contains("staten", StringComparison.OrdinalIgnoreCase),
        "VoxtralPublishesOnlyNewSpeech");
    var complete = new[] { mic with { Complete = true }, system with { Complete = true } };
    await Read(complete);
    var count = segments.Count;
    await Read(complete);
    Check(segments.Count == count && positions.Values.All(c => c is null), "VoxtralFinishOnce");
    positions.Clear();
    segments.Clear();
    await Read(complete);
    Check(segments.Count == count && segments.Count(s => s.Text.Contains("Knaleffect")) == 2, "VoxtralRetranscription");
    var overlap = await speech.ReadOverlapAsync(model, "auto", mic, mic.Offset, mic.Offset.Add(TimeSpan.FromSeconds(5)), default);
    Check(overlap.Contains("Knaleffect"), "VoxtralIndependentOverlap");
    await speech.RemoveAsync(model);
    Check(!await files.CheckAsync(model, default) && !Directory.Exists(files.ModelFolder(model)), "UnloadAndRemoveVoxtral");

    if (args.Length > 4)
    {
        // Optional comparison with an existing Models directory and short WAVs.
        foreach (var option in new[] { model, SpeechModelCatalog.Parakeet, SpeechModelCatalog.Large })
        {
            var watch = Stopwatch.StartNew();
            using LocalSpeechEngine engine = option == model ? new VoxtralEngine(Path.GetFullPath(args[1]), default) :
                LocalSpeechEngine.Load(option, Path.Combine(args[3], option.Subfolder ?? ""), default);
            Console.WriteLine($"{option.Name} {(engine as VoxtralEngine)?.Backend}: load {watch.Elapsed.TotalSeconds:F2}s");
            foreach (var file in args.Skip(4))
            {
                using var wav = new WaveFileReader(file);
                var bytes = new byte[wav.Length];
                wav.ReadExactly(bytes);
                var samples = SpeechAudio.ToMono16k(bytes, wav.WaveFormat);
                var text = new List<string>();
                watch.Restart();
                await engine.RecognizeAsync(samples, option.AutomaticOnly ? "auto" : "nl", Vocabulary.Empty,
                    (_, _, value) => text.Add(value), default, 1);
                text.Add(engine.FinishTrack(1, default));
                Console.WriteLine($"{Path.GetFileName(file)} {watch.Elapsed.TotalSeconds:F3}s: {string.Join(" ", text).Trim()}");
            }
        }
    }
    Console.WriteLine($"Passed: {tests}, Failed: 0, Skipped: 0");
}
finally { Directory.Delete(folder, recursive: true); }

static class FileSystem
{
    public static string AppDataDirectory { get; } = Directory.CreateTempSubdirectory("Voxtral test ").FullName;
    public static Task<Stream> OpenAppPackageFileAsync(string path) =>
        Task.FromResult<Stream>(File.OpenRead(Path.Combine(AppContext.BaseDirectory, path)));
}

sealed class Download(string path) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var model = SpeechModelCatalog.Voxtral;
        if (request.RequestUri?.AbsoluteUri != model.Source + model.Files.Single().Name + "?download=true")
            throw new InvalidOperationException("Unexpected file");
        return Task.FromResult(new HttpResponseMessage { Content = new StreamContent(File.OpenRead(path)) });
    }
}
