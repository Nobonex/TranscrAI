#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ../src/TranscrAI/Services/LocalJson.cs
#:include ../src/TranscrAI/Services/PersonalDictionary.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Platforms/Windows/TranscriptSelection.cs
using System.Text;
using System.Text.Json;
using TranscrAI.Services;
using TranscrAI.ViewModels;

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
    Console.WriteLine($"OK: {scenario}");
}

static async Task Reject<T>(Func<Task> action, string scenario) where T : Exception
{
    try { await action(); }
    catch (T) { Console.WriteLine($"OK: {scenario}"); return; }
    throw new Exception(scenario);
}

var temp = Directory.CreateTempSubdirectory("transcrai-dictionary-");
try
{
    var file = Path.Combine(temp.FullName, "woordenboek.json");
    var dictionary = new PersonalDictionary(file);
    await dictionary.LoadAsync();
    Check(dictionary.Current.WhisperPrompt is null && dictionary.Current.Apply("Reis.") == "Reis." &&
        !File.Exists(file), "EmptyDictionary");
    var term = VocabularyEntry.Create("  TranscrAI ", " trans   kraai ");
    var selection = TranscriptSelection.From("trans kraai en trans kraai vandaag.", 14, 13);
    Check(selection?.Value == "trans kraai" && selection.Replace(term.Word) == "trans kraai en TranscrAI vandaag.",
        "ReplaceSelectedOccurrenceOnly");
    Check(TranscriptSelection.From("test", 0, 0) is null && TranscriptSelection.From(" test ", 0, 1) is null &&
        TranscriptSelection.From("test", 3, 2) is null && TranscriptSelection.From("test", -1, 1) is null &&
        TranscriptSelection.From("test", int.MaxValue, 1) is null, "RejectMissingOrStaleSelection");
    await dictionary.UpdateAsync(null, term);
    var reloaded = new PersonalDictionary(file);
    await reloaded.LoadAsync();
    var first = reloaded.Current;
    Check(first.Entries.Single() == new VocabularyEntry("TranscrAI", "trans kraai") &&
        first.Apply("Trans  kraai, TRANSCRAI en trans kraai.") == "TranscrAI, TranscrAI en TranscrAI.",
        "PersistForNextRecording");
    Check(first.Apply("trans kraaien, étrAns kraai, trans kraai2 en _trans kraai") ==
        "trans kraaien, étrAns kraai, trans kraai2 en _trans kraai", "WholeTermsOnly");
    await dictionary.UpdateAsync(null, new("TranscrAI", "trans cry"));
    await dictionary.UpdateAsync(null, new("TranscrAI Pro", "trans kraai plus"));
    Check(dictionary.Current.Apply("trans kraai plus en trans cry") == "TranscrAI Pro en TranscrAI" &&
        first.Apply("trans kraai plus en trans cry") == "TranscrAI plus en trans cry", "LongestAliasAndStableSnapshot");
    await dictionary.UpdateAsync(null, new("Élodie"));
    await dictionary.UpdateAsync(null, new("C++", "see plus plus"));
    await dictionary.UpdateAsync(null, new("$1 project", "project (A)"));
    Check(dictionary.Current.Apply("e\u0301lodie: c++ en see plus plus, project (A).") ==
        "Élodie: C++ en C++, $1 project.", "UnicodeAndLiteralSymbols");
    await Reject<ArgumentException>(() => dictionary.UpdateAsync(null, new("Other", "TRANS KRAAI")), "ConflictingAlias");
    await Reject<ArgumentException>(() => dictionary.UpdateAsync(null, term), "DuplicateEntry");
    await Reject<ArgumentException>(() => dictionary.UpdateAsync(null, new("Other", "TranscrAI")), "RejectChainedRule");
    await Reject<ArgumentException>(() => dictionary.UpdateAsync(null, new("ABC\nDEF")), "RejectMultipleLines");
    await Reject<ArgumentException>(() => dictionary.UpdateAsync(null, new(" ")), "RejectBlank");
    await Reject<ArgumentException>(() => dictionary.UpdateAsync(null, new("<|im_end|>")), "RejectTemplateMarkers");
    await Reject<ArgumentException>(() => dictionary.UpdateAsync(null, new(new string('a', 97))), "RejectOverlongTerm");
    Check(VocabularyEntry.Create(new string('a', 96), null).Word.Length == 96 &&
        VocabularyEntry.Create("TranscrAI", "transcrai").HeardAs is null, "TermLimitAndCanonicalCase");
    var replacement = new VocabularyEntry("TranscrAI", "trens kraai");
    await dictionary.UpdateAsync(term, replacement);
    Check(dictionary.Current.Apply("trans kraai en trens kraai") == "trans kraai en TranscrAI", "EditWord");
    await dictionary.UpdateAsync(replacement, null);
    await reloaded.LoadAsync();
    Check(reloaded.Current.Apply("trens kraai en trans cry") == "trens kraai en TranscrAI", "RemoveOneAlias");
    await Reject<InvalidOperationException>(() => dictionary.UpdateAsync(term, null), "RejectStaleEdit");
    var many = new Vocabulary(Enumerable.Range(0, 30).Select(i => new VocabularyEntry($"éénnaam{i}")).ToArray());
    Check(many.WhisperPrompt!.StartsWith("éénnaam0, éénnaam1, ") && Encoding.UTF8.GetByteCount(many.WhisperPrompt) <= 180 &&
        !many.WhisperPrompt.Contains("éénnaam29") && many.Apply("ÉÉNNAAM29") == "éénnaam29", "BoundedWhisperHints");
    Check(many.LooksLikeEcho(many.WhisperPrompt + ".") && many.LooksLikeEcho("éénnaam0, éénnaam1") &&
        many.LooksLikeEcho("Gesprek. " + many.WhisperPrompt) &&
        !many.LooksLikeEcho("Vandaag komt éénnaam0 langs."), "DetectPromptEcho");
    Check(many.Apply("cafe\u0301") == "cafe\u0301", "LeaveUnmatchedTextUntouched");
    var segment = new TranscriptSegment(TimeSpan.FromSeconds(7), "Mic", "Trans kraai.") { Speaker = 2, Overlap = true };
    var corrected = segment.Correct(first.Apply(segment.Text));
    Check(corrected.OriginalText == segment.Text && corrected.Text == "TranscrAI." &&
        corrected.Correct("TranscrAI!").Correct(segment.Text) == segment, "RecoverOriginalAndMetadata");
    var developer = Guid.NewGuid();
    var research = Guid.NewGuid();
    var general = new PersonalDictionary(Path.Combine(temp.FullName, "general.json"));
    await general.UpdateAsync(null, new("TranscrAI", "trans kraai"));
    await general.UpdateAsync(null, new("poll request"));
    await general.UpdateAsync(null, new("Git", "git app"));
    var project = general.ForProject(developer);
    await project.UpdateAsync(null, new("pull request", "poll request"));
    await project.UpdateAsync(null, new("GIT", "giet"));
    await general.ForProject(research).UpdateAsync(null, new("poll request", "pull request"));
    const string transcript = "Trans kraai: poll request.";
    var scoped = await general.ForRecordingAsync(developer);
    Check(scoped.Apply(transcript) == "TranscrAI: pull request." &&
        scoped.Apply("giet en git") == "GIT en GIT" && scoped.WhisperPrompt!.StartsWith("GIT, pull request, TranscrAI"),
        "ProjectOverridesGlobalAndPrioritizesHints");
    Check((await general.ForRecordingAsync(research)).Apply("pull request") == "poll request" &&
        (await general.ForRecordingAsync(null)).Apply(transcript) == "TranscrAI: poll request." &&
        (await general.ForRecordingAsync(Guid.NewGuid())).Apply("pull request") == "pull request" &&
        !(await File.ReadAllTextAsync(Path.Combine(temp.FullName, "general.json"))).Contains("pull request"),
        "NoCrossProjectOrGlobalLeak");
    await project.UpdateAsync(new("pull request", "poll request"), null);
    Check(scoped.Apply("poll request") == "pull request" &&
        (await general.ForRecordingAsync(developer)).Apply("poll request") == "poll request", "SnapshotThroughRecordingAndReview");
    await Reject<ArgumentException>(() => general.ForRecordingAsync(Guid.Empty), "RejectInvalidProject");
    var before = dictionary.Current;
    await File.WriteAllTextAsync(file, "{");
    await Reject<JsonException>(() => dictionary.UpdateAsync(null, new("Nieuw")), "CorruptFileRejected");
    Check(ReferenceEquals(dictionary.Current, before) && await File.ReadAllTextAsync(file) == "{",
        "PreserveLastGoodDictionary");
}
finally { temp.Delete(true); }
