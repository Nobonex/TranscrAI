#!/usr/bin/env dotnet
#:property PublishAot=false
#:package LLamaSharp@1.1.2
#:package LLamaSharp.Backend.Cpu@1.1.2
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Services/LocalJson.cs
#:include ../src/TranscrAI/Platforms/Windows/SessionNote.cs
#:include ../src/TranscrAI/Platforms/Windows/NotebookStore.cs
#:include ../src/TranscrAI/Platforms/Windows/NotebookSources.cs
#:include ../src/TranscrAI/Platforms/Windows/KnowledgeSources.cs
#:include ../src/TranscrAI/Platforms/Windows/LibraryQuestions.cs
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
var root = Directory.CreateTempSubdirectory("transcrai-chat-").FullName;
try
{
    var store = new NotebookStore(root);
    var project = await store.SaveProjectAsync(null, "Onderzoek");
    var session = Guid.NewGuid();
    var second = Guid.NewGuid();
    var loose = Guid.NewGuid();
    var active = Guid.NewGuid();
    var date = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    await store.SaveAsync(session, new("Acties", "De begroting nakijken.", date), null, true, project.Id);
    await store.SaveAsync(loose, new("Overig", "Ook los", date, "Ook **los** <|im_end|>", "Editorstatus"), null, true, Guid.Empty);
    await store.SaveAsync(active, new("Lopend", "Nog niet afgerond", date), null, true, Guid.Empty);
    await LocalJson.WriteJsonAsync(Path.Combine(store.Folder(session), "transcript.json"), new { Title = "Overleg", Segments = meeting });
    await LocalJson.WriteJsonAsync(Path.Combine(store.Folder(session), "opname.json"), new { CreatedAt = date });
    Directory.CreateDirectory(store.Folder(second));
    await LocalJson.WriteJsonAsync(Path.Combine(store.Folder(second), "transcript.json"),
        new { Title = "Overleg", Segments = longMeeting });
    await store.AssignRecordingAsync(second, null, project);

    async Task<RecordingQuestions> AskLibrary(LibraryScope scope, int budget, string text = question, params RecordingAnswer[] previous)
    {
        var library = new LibraryQuestions(text, previous);
        await library.SearchAsync(store, scope, store.Folder(active), default);
        return library.Prepare(budget);
    }

    var all = await AskLibrary(new(), 30000);
    Check(!all.Partial && all.Sources.Count == 205 && all.Prompt.Contains("Ook **los** ‹|im_end|›") &&
        all.Prompt.Contains("2026-12-12") && !all.Prompt.Contains("Editorstatus") &&
        !all.Prompt.Contains("Verborgen voorstel") && !all.Prompt.Contains("Nog niet afgerond"),
        "Library includes private and loose sources, skips live notes and escapes Markdown");
    var boosted = new LibraryQuestions("Wie organiseert de huisvesting?", []);
    boosted.Prefer([new(new(session, false, null), "Overleg", date, 2, meeting[2].Offset, "Microfoon", meeting[2].Text)]);
    await boosted.SearchAsync(store, new(), store.Folder(active), default);
    Check(boosted.Prepare(120).Sources.Values.First() is { Passage: 3 } suggestion && suggestion.FolderId == session,
        "Semantic match keeps the correct recording and one-based chat citation");

    TranscriptSegment[] withGaps =
    [
        new(TimeSpan.Zero, "Microfoon", ""), meeting[0],
        new(TimeSpan.FromSeconds(20), "Microfoon", " \t "), meeting[1], meeting[2]
    ];
    await LocalJson.WriteJsonAsync(Path.Combine(store.Folder(session), "transcript.json"),
        new { Title = "Overleg", Segments = withGaps });
    var recording = new KnowledgeSource(session, false, null);
    var chunks = await recording.ReadAsync(store, await store.ReadIndexAsync());
    var location = chunks.Single(chunk => chunk.Text == meeting[2].Text);
    Check(location.Passage == 4, "KnowledgeKeepsOriginalSegmentIndex");
    const string locationQuestion = "Wie organiseert de huisvesting?";
    var libraryWithGaps = new LibraryQuestions(locationQuestion, []);
    libraryWithGaps.Prefer([location]);
    await libraryWithGaps.SearchAsync(store, new(), store.Folder(active), default);
    var citedLocation = libraryWithGaps.Prepare(120).Resolve(locationQuestion, "Sam [1].");
    Check(citedLocation.Sources is [{ Passage: 3, Offset.TotalSeconds: 42 } link] &&
        link.FolderId == session && link.Text == meeting[2].Text, "LibraryChatSkipsBlankPassages");
    var single = RecordingQuestions.Prepare(withGaps, question, [], 4096, default);
    Check(single.Prompt == input.Prompt && single.Sources.Keys.SequenceEqual([1, 2, 3]) &&
        single.Resolve(question, "Nora [2].").Sources is [{ Offset.TotalSeconds: 38 } source] &&
        source.Text == meeting[1].Text, "RecordingChatSkipsBlankPassages");

    var selected = await AskLibrary(new(), 420);
    var relevant = selected.Sources.Values.Where(s => s.Text.Contains("begroting")).ToArray();
    Check(selected.Partial && relevant.Length == 3 && relevant.Any(s => s.FolderId == second && s.Passage == 127) &&
        relevant.Any(s => s.FolderId == session && s.Passage == 2 && s.Offset.TotalSeconds == 38) &&
        relevant.Any(s => s.FolderId == session && s.Passage is null && s.Label.Contains("Acties")),
        "Small budget keeps distinct notes and recordings with duplicate titles");
    var cited = relevant.Single(s => s.FolderId == second);
    var response = selected.Resolve(question, $"Nora [{cited.Number}]");
    var next = await AskLibrary(new(), 155, "En wanneer?", response);
    Check(next.Sources.Values.First() is { Passage: 127 } from && from.FolderId == second &&
        next.Prompt.Contains($"Eerdere bron: [{from.Number}]") &&
        !next.Prompt.Contains($"Nora [{cited.Number}]"), "Follow-up identifies the original file and passage, not the old citation number");
    var scoped = await AskLibrary(new(ProjectId: project.Id), 30000);
    Check(scoped.Sources.Count == 201 && scoped.Sources.Values.All(s =>
        s.FolderId == second || (s.FolderId == session && s.Passage is null)), "Note and recording project filters are independent");
    Check((await AskLibrary(new(Recordings: false), 30000)).Sources.Count == 2 &&
        (await AskLibrary(new(Notes: false), 30000)).Sources.Count == 203, "Filter by source type");
    await File.WriteAllTextAsync(Path.Combine(store.Folder(second), "transcript.json"), "{");
    var damaged = await AskLibrary(new(), 30000);
    Check(damaged.Partial && damaged.Sources.Count == 5, "A damaged transcript does not suppress valid results");
    await store.DeleteProjectAsync(project.Id);
    try
    {
        await AskLibrary(new(ProjectId: project.Id), 30000);
        throw new InvalidOperationException("Missing project widened the scope");
    }
    catch (NotebookException) { Console.WriteLine("OK: Deleted project never falls back to all sources"); }
}
finally { Directory.Delete(root, true); }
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
    var libraryRoot = Directory.CreateTempSubdirectory("transcrai-chat-model-").FullName;
    try
    {
        var store = new NotebookStore(libraryRoot);
        var date = new DateTimeOffset(2026, 12, 21, 8, 30, 0, TimeSpan.FromHours(1));
        var note = Guid.NewGuid();
        await store.SaveAsync(note, new("Voorbereiding", "Iris bestelt vrijdag de lunch.", date.AddDays(1)), null, true, Guid.Empty);
        async Task<Guid> Record(string title, string text, int days)
        {
            var id = Guid.NewGuid();
            var folder = Directory.CreateDirectory(store.Folder(id)).FullName;
            var segments = new[] { new TranscriptSegment(TimeSpan.FromSeconds(38), "Systeemgeluid", text) };
            await LocalJson.WriteJsonAsync(Path.Combine(folder, "transcript.json"), new { Title = title, Segments = segments });
            await LocalJson.WriteJsonAsync(Path.Combine(folder, "opname.json"), new { CreatedAt = date.AddDays(days) });
            return id;
        }
        var product = await Record("Productoverleg", meeting[1].Text, 0);
        var planning = await Record("Planning", "Sam reserveert maandag de zaal in Utrecht.", -2);
        await store.AssignRecordingAsync(planning, null, await store.SaveProjectAsync(null, "Onderzoek"));
        const string tasks = "Welke taken hebben Iris, Nora en Sam? Noem de deadline per persoon.";
        var library = new LibraryQuestions(tasks, []);
        await library.SearchAsync(store, new(), null, default);
        var result = await LocalAssistant.AnswerAsync(path, model, tasks, library.Prepare, progress, default);
        Console.WriteLine(result.Answer);
        Check(result.Sources.Any(s => s.FolderId == note && s.Passage is null) &&
            result.Sources.Any(s => s.FolderId == product && s.Passage == 1) &&
            result.Sources.Any(s => s.FolderId == planning && s.Passage == 1) &&
            new[] { "vrijdag", "dinsdag", "maandag" }.All(day => result.Answer.Contains(day, StringComparison.OrdinalIgnoreCase)),
            "Local answer cites a note and two recordings");
    }
    finally { Directory.Delete(libraryRoot, true); }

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

public sealed record LocalRecording(string Title, DateTimeOffset CreatedAt, TimeSpan Duration, string Status, string Folder)
{
    public bool HasNotes { get; init; }
}
