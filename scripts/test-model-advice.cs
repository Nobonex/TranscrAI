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
Check(8, 4, true, "parakeet-tdt-0.6b-v3", "qwen35-2B", "Automatic language threshold");
Check(16, 3, true, "whisper-small", "qwen35-2B", "Limited processor");
Check(16, 7, false, "whisper-small", "qwen35-2B", "Compact fixed language");
Check(16, 8, false, "whisper-large-v3", "qwen35-4B", "Fixed language threshold");
Check(64, 32, true, "parakeet-tdt-0.6b-v3", "qwen35-4B", "Fast PC automatic language");
