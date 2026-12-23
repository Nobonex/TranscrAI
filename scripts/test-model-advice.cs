#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ../src/TranscrAI/Platforms/Windows/ModelAdvice.cs
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
using TranscrAI.Services;

static void Check(int gb, int threads, bool automatic, string speech, string assistant, string scenario)
{
    var advice = ModelAdvice.For(gb, threads, automatic);
    if (advice.Speech.Id != speech || advice.Assistant.Id != assistant)
        throw new InvalidOperationException(scenario);
    Console.WriteLine(scenario);
}
Check(0, 8, true, "whisper-small", "qwen35-2B", "Unknown hardware");
Check(7, 8, true, "whisper-small", "qwen35-2B", "Low memory");
Check(8, 4, true, "parakeet-ultra", "qwen35-2B", "Automatic language threshold");
Check(16, 3, true, "whisper-small", "qwen35-2B", "Limited processor");
Check(16, 7, false, "whisper-small", "qwen35-2B", "Compact fixed language");
Check(16, 8, false, "whisper-large-v3", "qwen35-4B", "Fixed language threshold");
Check(64, 32, true, "parakeet-ultra", "qwen35-4B", "Fast PC automatic language");

static void Require(bool passed, string name)
{
    if (!passed)
        throw new InvalidOperationException(name);
    Console.WriteLine($"OK: {name}");
}

var speech = SpeechModelCatalog.Options;
Require(speech.Select(s => s.Id).SequenceEqual(["whisper-tiny", "whisper-base", "whisper-small",
    "whisper-medium", "whisper-large-v3-turbo", "whisper-large-v3", "parakeet-tdt-0.6b-v3",
    "parakeet-ultra", "voxtral-mini-4b-realtime-2602"]) &&
    speech.Select(s => s.DownloadBytes).SequenceEqual([32_152_673L, 59_707_625, 190_085_487, 539_212_467,
        574_041_195, 1_081_140_203, 670_576_784, 670_576_835, 2_830_493_984]), "SpeechCatalogue");
var ultra = SpeechModelCatalog.ParakeetUltra;
Require(ultra.IsParakeet && ultra.AutomaticOnly && ultra.Subfolder == "parakeet-ultra-int8" &&
    ultra.Subfolder != SpeechModelCatalog.Parakeet.Subfolder &&
    ultra.Files.Select(f => f.Name).SequenceEqual(["encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"]) &&
    ultra.Files.Take(3).All(f => !SpeechModelCatalog.Parakeet.Files.Contains(f)), "SeparateUltraWeights");
Require(ModelAdvice.Assistants.Select(m => m.Id).SequenceEqual(["qwen35-0.8B", "qwen35-2B", "qwen35-4B", "qwen35-9B"]) &&
    ModelAdvice.Assistants.Select(m => m.DownloadBytes).SequenceEqual([579_615_840L, 1_396_198_496, 3_013_027_808, 6_169_341_984]),
    "AssistantCatalogue");
Require(speech.Concat(ModelAdvice.Assistants).All(m => m.Source.StartsWith("https://huggingface.co/") &&
    m.Source.Split('/')[^2].Length == 40 && m.Files.All(f => f.Sha256.Length == 64 &&
        Convert.ToHexString(Convert.FromHexString(f.Sha256)) == f.Sha256 && Path.GetFileName(f.Name) == f.Name)), "PinnedDownloads");
var options = SpeechModelCatalog.RecoveryOptions;
Require(options.Length == 21 && options.Distinct().Count() == 21 &&
    speech.All(m => options.Where(c => c.Model == m).Select(c => c.Language)
        .SequenceEqual(m.Id.StartsWith("whisper-") ? ["nl", "en", "auto"] : ["auto"])) &&
    options.All(c => options[SpeechModelCatalog.RecoveryIndex(c.Model.Id, c.Language)] == c),
    "RecoveryMatchesModelAndLanguage");
Require(options[SpeechModelCatalog.RecoveryIndex(SpeechModelCatalog.Voxtral.Id, "nl")] ==
    (SpeechModelCatalog.Voxtral, "auto"), "VoxtralRecoveryRequiresAutomatic");
Require(options[SpeechModelCatalog.RecoveryIndex(null, "auto")] == (SpeechModelCatalog.Parakeet, "auto") &&
    options[SpeechModelCatalog.RecoveryIndex(null, null)] == (SpeechModelCatalog.Small, "nl") &&
    options[SpeechModelCatalog.RecoveryIndex("unknown", "en")] == (SpeechModelCatalog.Small, "en") &&
    options[SpeechModelCatalog.RecoveryIndex(SpeechModelCatalog.Parakeet.Id, "nl")] == (SpeechModelCatalog.Parakeet, "auto"),
    "LegacyRecovery");
