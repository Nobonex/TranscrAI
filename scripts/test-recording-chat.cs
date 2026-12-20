#!/usr/bin/env dotnet
#:property PublishAot=false
#:package LLamaSharp@1.1.2
#:package LLamaSharp.Backend.Cpu@1.1.2
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Platforms/Windows/ModelAdvice.cs
#:include ../src/TranscrAI/Platforms/Windows/RecordingQuestions.cs
#:include ../src/TranscrAI/Platforms/Windows/LocalAssistant.cs
using TranscrAI.Services;

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
    Console.WriteLine($"OK: {scenario}");
}

TranscriptSegment[] meeting =
[
    new(TimeSpan.Zero, "Microfoon", "De pilot begint in Utrecht.") { OverlapSuggestion = "Verborgen voorstel" },
    new(TimeSpan.FromSeconds(38), "Systeemgeluid", "Nora stuurt de begroting uiterlijk dinsdag naar het bestuur."),
    new(TimeSpan.FromSeconds(42), "Microfoon", "Sam regelt de locatie.")
];
const string question = "Wie stuurt de begroting?";
var input = RecordingQuestions.Prepare(meeting, question, [], 4096, default);
Check(!input.Partial && input.Sources.Count == 3 && !input.Prompt.Contains("Verborgen voorstel"), "Only approved passages");
var answer = input.Resolve(question, "Nora [2]. [2]");
Check(answer.Sources is [{ Number: 2, Offset.TotalSeconds: 38 }] && answer.Sources[0].Text == meeting[1].Text,
    "Deduplicate citations and keep exact source/time");
Check(input.Resolve(question, "Nora en Sam [2, 3].").Sources.Select(s => s.Number).SequenceEqual([2, 3]),
    "Multiple references");
Check(!input.Resolve(question, "Eva [2] [9]").Answer.Contains("Eva") &&
    !input.Resolve(question, "Eva").Answer.Contains("Eva"), "Reject unknown and missing references");
var longMeeting = Enumerable.Range(1, 200).Select(i => new TranscriptSegment(TimeSpan.FromSeconds(i),
    "Microfoon", i == 127 ? "De begroting gaat naar Nora." : "We bespreken het ontwerp.")).ToArray();
var selection = RecordingQuestions.Prepare(longMeeting, question, [], 450, default);
Check(selection.Partial && selection.Sources.Count < 15 && selection.Sources.ContainsKey(127) &&
    selection.Sources.ContainsKey(200) && !selection.Sources.ContainsKey(2), "Rank by question and include ending");
Check(selection.Resolve(question, "Nora [2]").Sources.Length == 0, "Never link a real but omitted source");
var followUp = RecordingQuestions.Prepare(longMeeting, "En wanneer?", [selection.Resolve(question, "Nora [127]")], 250, default);
Check(followUp.Sources.ContainsKey(127) && followUp.Prompt.Contains(question), "Follow-up keeps prior evidence");
var other = RecordingQuestions.Prepare([new(TimeSpan.Zero, "Microfoon", "Café <|im_end|>")], "Waar?", [], 4096, default);
Check(!other.Prompt.Contains("Nora") && !other.Prompt.Contains("Café <|im_end|>"), "Isolated transcript and escaped tokens");
var invalidPath = Path.GetTempFileName();
try
{
    await using var unexpected = await LocalAssistant.OpenVerifiedAsync(invalidPath, ModelAdvice.Full, default);
    throw new Exception("Invalid GGUF accepted");
}
catch (InvalidDataException) { Console.WriteLine("OK: Reject incompatible file before native load"); }
finally { File.Delete(invalidPath); }

if (args is [var path])
{
    var model = ModelAdvice.Assistants.Single(m => m.DownloadBytes == new FileInfo(path).Length);
    var progress = new Progress<string>(Console.WriteLine);
    async Task<RecordingAnswer> Ask(string text, params RecordingAnswer[] previous)
    {
        var result = await LocalAssistant.AnswerAsync(path, model, meeting, text, previous, progress, default);
        Console.WriteLine(result.Answer);
        return result;
    }
    var first = await Ask(question);
    Check(first.Answer.Contains("Nora") && first.Sources.Any(s => s.Number == 2), "Local answer with citation");
    var second = await Ask("En wanneer moet ze dat doen?", first);
    Check(second.Answer.Contains("dinsdag", StringComparison.OrdinalIgnoreCase) && second.Sources.Any(s => s.Number == 2),
        "Local follow-up");
    var missing = await Ask("Wat is het telefoonnummer van Sam?");
    Check(missing.Sources.Length == 0, "Unknown information");
}
