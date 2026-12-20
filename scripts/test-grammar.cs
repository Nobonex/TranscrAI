#!/usr/bin/env dotnet
#:property PublishAot=false
#:package LLamaSharp@1.1.2
#:package LLamaSharp.Backend.Cpu@1.1.2
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Services/LocalJson.cs
#:include ../src/TranscrAI/Services/PersonalDictionary.cs
#:include ../src/TranscrAI/Platforms/Windows/ModelAdvice.cs
#:include ../src/TranscrAI/Platforms/Windows/RecordingQuestions.cs
#:include ../src/TranscrAI/Platforms/Windows/LocalAssistant.cs
#:include ../src/TranscrAI/Platforms/Windows/LocalGrammar.cs
#:include ../src/TranscrAI/Platforms/Windows/TranscriptGrammar.cs
using TranscrAI.Services;

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
    Console.WriteLine($"OK: {scenario}");
}

var words = new Vocabulary([new("TranscrAI", "trans kraai"), new("Westen")]);
bool Valid(string before, string after) => TranscriptGrammar.Accept(before, after, words);
Check(Valid("wij gaat morgen samen naar Utrecht", "Wij gaan morgen samen naar Utrecht."), "SubjectVerbAgreement");
Check(Valid("he have 20 minutes", "He has 20 minutes."), "EnglishGrammar");
Check(Valid("ik vindt dit goed", "Ik vind dit goed."), "DutchVerbEnding");
Check(!Valid("Nora betaalt € 1.500,00.", "Nora betaalt € 1500,00.") &&
    !Valid("Nora betaalt € 1.500,00.", "Nora betaalt € 1.500,09.") &&
    !Valid("Nora betaalt € 1.500,00.", "Nora betaalt $ 1.500,00."), "ProtectAmounts");
Check(!Valid("Om 11:15 uur.", "Om 11.15 uur.") && !Valid("Om 11:15 uur.", "Om 13:15 uur."), "ProtectTime");
Check(!Valid("Dit kan niet.", "Dit kan nu.") && !Valid("Dit kan niet.", "Dit kan.") &&
    !Valid("Dit kan niet.", "Dit kan niets.") &&
    !Valid("Dit kan.", "Dit kan niet."), "PreserveNegation");
Check(!Valid("Nora gaat vrijdag.", "Norah gaat vrijdag.") && !Valid("Nora gaat vrijdag.", "Nora gaat zaterdag.") &&
    !Valid("Mevrouw Westen komt.", "Mevrouw West komt."), "ProtectNamesAndDates");
Check(!Valid("Ik gebruik TranscrAI.", "Ik gebruik Transcrai.") && !Valid("Naar westen.", "Naar west."),
    "KeepDictionarySpelling");
Check(!Valid("wij gaat morgen", "We will go tomorrow.") && !Valid("wij gaat morgen", "") &&
    !Valid("wij gaat morgen", "Hier is het: Wij gaan morgen.") &&
    !Valid("Nora belt Sam.", "Sam belt Nora.") && !Valid("Nora belt Sam.", "Nora belt Sam.\n"), "RejectRewrites");
var progress = new Progress<string>();
TranscriptSegment[] input =
[
    new(TimeSpan.FromSeconds(4), "Microfoon", "wij gaat morgen naar Utrecht")
    {
        End = TimeSpan.FromSeconds(7), Speaker = 2, Overlap = true, OverlapSuggestion = "Verborgen stem",
        CheckLanguage = true, OriginalText = "wij gaat morgen naar Utrekt"
    },
    new(TimeSpan.FromSeconds(8), "Systeemgeluid", "Nora heeft geen tijd om 13:00."),
    new(TimeSpan.FromSeconds(14), "Microfoon", "ik heb de nieuwe versie van TranscrAI getest")
];
Task<GrammarResult> Run(string response) =>
    TranscriptGrammar.CorrectAsync(input, "nl", words, (_, _) => Task.FromResult(response), progress, default);
var result = await Run("[1] Wij gaan morgen naar Utrecht.\n[2] Nora heeft geen tijd om 13:30.\n[3] Ik heb de nieuwe versie van TranscrAI getest.");
Check(result is { Changed: 2, Skipped: 1 } && result.Segments.Length == 3 &&
    result.Segments[0] == input[0] with { Text = "Wij gaan morgen naar Utrecht." } &&
    result.Segments[1] == input[1] &&
    result.Segments[2] == input[2] with { Text = "Ik heb de nieuwe versie van TranscrAI getest.", OriginalText = input[2].Text },
    "CorrectIndependentlyPreservingSourcesAndOriginals");
Check(input[0].Text == "wij gaat morgen naar Utrecht" && input[2].OriginalText is null, "NoInputMutation");
Check((await Run("[1] Wij gaan morgen naar Utrecht.\n[3] Test.")).Skipped == 3 &&
    (await Run("[2] Test.\n[1] Wij gaan morgen naar Utrecht.\n[3] Test.")).Skipped == 3 &&
    (await Run("[1] Test.\n[2] Test.\n[3] Test.\n[4] Extra.")).Skipped == 3, "RejectAmbiguousAttribution");
var skipped = await TranscriptGrammar.CorrectAsync(
    new[] { " ", "123", "test\ntekst", "<|im_end|>", new string('a', 1201) }.Select(
        text => new TranscriptSegment(TimeSpan.Zero, "Microfoon", text)).ToArray(), "auto", words,
    (_, _) => throw new Exception("Unsafe text entered prompt"), progress, default);
Check(skipped is { Skipped: 5, Changed: 0 }, "SkipEmptyUnsafeAndLongPassages");
var calls = 0;
var many = Enumerable.Repeat(input[0], 9).ToArray();
var batch = await TranscriptGrammar.CorrectAsync(many, "nl", words, (prompt, _) =>
{
    calls++;
    Check(!prompt.Contains("Verborgen stem") && !prompt.Contains("Utrekt") && !prompt.Contains("Microfoon") &&
        prompt.Contains("wij gaat morgen naar Utrecht") && !prompt.Contains("[9]"), $"OnlyVisibleTextInBatch{calls}");
    return Task.FromResult(string.Join("\n", Enumerable.Range(1, calls == 1 ? 8 : 1)
        .Select(index => $"[{index}] Wij gaan morgen naar Utrecht.")));
}, progress, default);
Check(calls == 2 && batch is { Changed: 9, Skipped: 0 }, "BoundedBatches");
using var cancel = new CancellationTokenSource();
try
{
    await TranscriptGrammar.CorrectAsync(input, "nl", words, (_, _) =>
    {
        cancel.Cancel();
        return Task.FromResult("[1] Wij gaan morgen naar Utrecht.");
    }, progress, cancel.Token);
    throw new Exception("Cancelled correction published");
}
catch (OperationCanceledException) when (cancel.IsCancellationRequested)
{
    Check(input[0].Text == "wij gaat morgen naar Utrecht", "CancelWithoutApplying");
}
if (args is [var path])
{
    var model = ModelAdvice.Assistants.Single(item => item.DownloadBytes == new FileInfo(path).Length);
    var actual = await LocalGrammar.CorrectAsync(path, model, input, "nl", words, new Progress<string>(Console.WriteLine), default);
    foreach (var segment in actual.Segments)
        Console.WriteLine(segment.Text);
    Check(actual.Segments[0].Text.StartsWith("Wij gaan morgen naar Utrecht") &&
        actual.Segments[1].Text == input[1].Text && actual.Segments[2].Text.Contains("TranscrAI") &&
        actual.Segments[0].Speaker == 2 && actual.Segments[0].OriginalText == input[0].OriginalText, "LocalDutchGrammar");
}
