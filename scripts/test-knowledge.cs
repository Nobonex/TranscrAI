#!/usr/bin/env dotnet
#:property PublishAot=false
#:package CommunityToolkit.Mvvm@8.4.2
#:package Microsoft.Data.Sqlite@11.0.1
#:package org.k2fsa.sherpa.onnx@2.0.4
#:package Microsoft.ML.OnnxRuntime.Managed@1.24.4
#:package Tokenizers.HuggingFace@3.23.1
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Services/LocalSpeechModel.cs
#:include ../src/TranscrAI/Platforms/Windows/E5Embedding.cs
#:include ../src/TranscrAI/Platforms/Windows/LocalKnowledgeViewModel.cs
#:include ../src/TranscrAI/Platforms/Windows/KnowledgeBase.cs
#:include ../src/TranscrAI/Platforms/Windows/KnowledgeSources.cs
#:include ../src/TranscrAI/Platforms/Windows/KnowledgeDatabase.cs
#:include ../src/TranscrAI/Services/LocalJson.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Platforms/Windows/SessionNote.cs
#:include ../src/TranscrAI/Platforms/Windows/NotebookStore.cs
#:include ../src/TranscrAI/Platforms/Windows/NotebookSources.cs

using System.Diagnostics;
using Microsoft.Data.Sqlite;
using TranscrAI.Services;
using TranscrAI.ViewModels;

var passed = 0;
void Check(bool success, string scenario)
{
    if (!success) throw new InvalidOperationException(scenario);
    passed++;
    Console.WriteLine($"OK: {scenario}");
}

var root = FileSystem.AppDataDirectory;
try
{
    var store = new NotebookStore(root);
    var project = await store.SaveProjectAsync(null, "Pilot", NotebookAccess.Read);
    var page = Guid.NewGuid();
    var date = DateTimeOffset.UtcNow;
    var note = new SessionNote("Logistiek", new string('a', 559) + " 🚌", date);
    await store.SaveAsync(page, note, null, true, project.Id, project);
    var encoder = new CountingEmbedding();
    var knowledge = new KnowledgeBase(store, (_, _) => encoder);
    var status = await knowledge.RefreshAsync(true, null, default);
    Check(encoder.Calls == 2 && status is { Indexed: 2, Total: 2 }, "Surrogate-safe chunking");
    await knowledge.RefreshAsync(false, null, default);
    Check(encoder.Calls == 2, "Unchanged sources reuse persisted embeddings");
    var changed = note with { Text = new string('a', 559) + " 🚅" };
    await store.SaveAsync(page, changed, note, false, default, project);
    await knowledge.RefreshAsync(false, null, default);
    Check(encoder.Calls == 3, "Only changed fragment embedded");
    var lexical = new KnowledgeBase(store, (_, _) => throw new InvalidOperationException("Unexpected model load"));
    var small = await lexical.SearchAsync("logistiek", new(), 1, "keyword", 64, default);
    Check(small is [{ Text: "🚅" }], "Keyword budget skips oversized matches without loading E5");

    Check(E5Model.Recommend(8, 12) == E5Model.Small && E5Model.Recommend(16, 7) == E5Model.Small &&
        E5Model.Recommend(0, 0) == E5Model.Small && E5Model.Recommend(16, 8) == E5Model.Base, "E5HardwareAdvice");
    using var http = new HttpClient();
    var files = new LocalSpeechModel(http);
    var legacy = new LocalKnowledgeViewModel(store, files, new());
    legacy.Recommend(8, 4);
    Check(knowledge.ActiveModel == E5Model.Base && legacy.ModelNames[legacy.ModelIndex].Contains("Base") &&
        legacy.Advice == "Advies: E5 Small" && legacy.ActionLabel == "Index bijwerken", "KeepLegacyBase");
    legacy.ModelIndex = 0;
    Check(legacy.ActionLabel == "Model wisselen" && knowledge.ActiveModel == E5Model.Base, "SelectionNeedsConfirmation");
    legacy.Close();

    var compact = new CountingEmbedding(384);
    var reader = new KnowledgeBase(store, (profile, _) => profile == E5Model.Small ? compact : encoder);
    using (var stop = new CancellationTokenSource())
    {
        var interrupted = new KnowledgeBase(store, (_, _) => new CountingEmbedding(384, stop.Cancel));
        try { await interrupted.RebuildAsync(E5Model.Small, null, stop.Token); throw new Exception("Expected cancellation"); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Check(knowledge.ActiveModel == E5Model.Base && !File.Exists(Path.Combine(root, "knowledge.db.next")) &&
            (await reader.SearchAsync("bus", new(), 1, "semantic", 64, default)).Single().Text == "🚅",
            "CancelKeepsOldIndex");
    }
    if (OperatingSystem.IsWindows())
    {
        using (File.OpenRead(Path.Combine(root, "knowledge.db")))
        {
            try { await reader.RebuildAsync(E5Model.Small, null, default); throw new Exception("Expected sharing violation"); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        }
        Check(knowledge.ActiveModel == E5Model.Base && !File.Exists(Path.Combine(root, "knowledge.db.next")) &&
            (await reader.SearchAsync("bus", new(), 1, "semantic", 64, default)).Single().Text == "🚅",
            "LockedSwitchKeepsOldIndex");
    }
    var before = compact.Calls;
    await reader.RebuildAsync(E5Model.Small, null, default);
    var existingReaderResult = await reader.SearchAsync("trein", new(), 1, "semantic", 64, default);
    Check(compact.Calls == before + 3 && existingReaderResult.Single().Text == "🚅" &&
        knowledge.ActiveModel == E5Model.Small, "SwitchReencodesAllFragments");
    using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(root, "knowledge.db"), Pooling = false }.ToString()))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO chunks(digest, tokens, embedding) VALUES ('old', 1, zeroblob(3072))";
        Check(cmd.ExecuteNonQuery() == 0, "SmallRejectsLegacyBaseWrites");
    }
    var restarted = new LocalKnowledgeViewModel(store, files, new());
    restarted.Recommend(32, 16);
    Check(restarted.ModelNames[restarted.ModelIndex].Contains("Small") && restarted.ActionLabel == "Index bijwerken" &&
        restarted.Advice == "Advies: E5 Base", "KeepInstalledSmall");
    restarted.Close();
    var previousBaseCalls = encoder.Calls;
    await knowledge.RebuildAsync(E5Model.Base, null, default);
    Check((await reader.SearchAsync("trein", new(), 1, "semantic", 64, default)).Single().Text == "🚅" &&
        encoder.Calls == previousBaseCalls + 3, "RunningReaderFollowsModelSwitch");
    await store.DeletePageAsync(page, changed);
    await knowledge.RefreshAsync(false, null, default);
    using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(root, "knowledge.db"), Pooling = false }.ToString()))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT (SELECT count(*) FROM chunks) + (SELECT count(*) FROM terms)";
        Check((long)cmd.ExecuteScalar()! == 0, "Deleted notes pruned from vector and lexical indexes");
    }
    knowledge.Remove();
    Check(!knowledge.Enabled && (await store.ReadIndexAsync()).Project(project.Id) == project,
        "Remove cache without removing projects");

    var fresh = new LocalKnowledgeViewModel(store, files, new());
    fresh.Recommend(16, 8);
    Check(fresh.ModelIndex == 1 && !fresh.Enabled && !fresh.HasFiles, "RecommendWithoutInstalling");
    fresh.ModelIndex = 0;
    fresh.Recommend(32, 16);
    Check(fresh.ModelIndex == 0 && !fresh.Enabled, "ManualSelectionOverridesAdvice");
    fresh.Close();
    var modelFolder = Directory.CreateDirectory(files.ModelFolder(E5Model.Base.Option)).FullName;
    var modelPath = Path.Combine(modelFolder, "model.onnx");
    var tokenizerPath = Path.Combine(modelFolder, "tokenizer.json");
    var unrelated = Path.Combine(modelFolder, "keep.txt");
    File.WriteAllText(unrelated, "keep");
    File.WriteAllBytes(tokenizerPath, [1]);
    if (OperatingSystem.IsWindows())
    {
        await knowledge.RefreshAsync(true, null, default);
        File.WriteAllBytes(modelPath, [2]);
        var installed = new LocalKnowledgeViewModel(store, files, new());
        using (File.OpenRead(Path.Combine(root, "knowledge.db")))
            await installed.RemoveCommand.ExecuteAsync(null);
        Check(installed.Enabled && installed.HasFiles && File.Exists(modelPath) && File.Exists(tokenizerPath),
            "LockedIndexKeepsModelAndRemovalAvailable");
        using (File.OpenRead(modelPath))
            await installed.RemoveCommand.ExecuteAsync(null);
        Check(!installed.Enabled && installed.HasFiles && !knowledge.Enabled && File.Exists(modelPath) &&
            File.Exists(tokenizerPath), "LockedModelKeepsRemovalAvailable");
        using (File.OpenRead(tokenizerPath))
            await installed.RemoveCommand.ExecuteAsync(null);
        Check(!installed.Enabled && installed.HasFiles && !knowledge.Enabled && !File.Exists(modelPath) &&
            File.Exists(tokenizerPath) && installed.Status.Contains("niet voltooid"), "LockedTokenizerLeavesIndexDisabled");
        installed.Close();
    }
    var reopened = new LocalKnowledgeViewModel(store, files, new());
    Check(!reopened.Enabled && reopened.HasFiles && reopened.Status.Contains("bestanden"), "DetectRemainingFilesOnRestart");
    var removalHidden = false;
    reopened.PropertyChanged += (_, e) =>
    {
        if (e.PropertyName == nameof(reopened.HasFiles) && !reopened.HasFiles)
            removalHidden = true;
    };
    await reopened.RemoveCommand.ExecuteAsync(null);
    Check(removalHidden && !reopened.HasFiles && !File.Exists(tokenizerPath) && !knowledge.Enabled &&
        File.ReadAllText(unrelated) == "keep" && (await store.ReadIndexAsync()).Project(project.Id) == project,
        "RetryRemovesOnlyKnowledgeFiles");
    reopened.Close();
    var journalPath = Path.Combine(root, "knowledge.db-journal");
    File.WriteAllBytes(journalPath, [1]);
    var leftover = new LocalKnowledgeViewModel(store, files, new());
    Check(!leftover.Enabled && leftover.HasFiles, "JournalAloneAllowsRemovalWithoutEnablingSearch");
    await leftover.RemoveCommand.ExecuteAsync(null);
    Check(!leftover.HasFiles && !File.Exists(journalPath), "RemoveOrphanedJournal");
    leftover.Close();
    var smallFolder = Directory.CreateDirectory(files.ModelFolder(E5Model.Small.Option)).FullName;
    var stale = Path.Combine(root, "knowledge.db.next");
    File.WriteAllBytes(stale, [1]);
    File.WriteAllBytes(Path.Combine(smallFolder, "model.onnx"), [1]);
    var partial = new LocalKnowledgeViewModel(store, files, new());
    await partial.RemoveCommand.ExecuteAsync(null);
    Check(!partial.Enabled && !partial.HasFiles && !File.Exists(stale) && !Directory.Exists(smallFolder),
        "RemoveInterruptedSmallInstall");
    partial.Close();

    // Both rankings put 40 longer matches ahead of the only 64-token match.
    using (var db = new KnowledgeDatabase(":memory:", create: true))
    {
        for (var i = 0; i < 40; i++)
        {
            var key = $"long-{i:D2}";
            db.Include(key);
            db.Insert(key, "metro metro metro", 65, [1, 0]);
        }
        db.Include("short");
        db.Insert("short", "metro", 64, [0, 1]);
        foreach (var mode in new[] { "keyword", "semantic", "hybrid" })
        {
            string[] Search(int topK, int budget) => db.Rank("metro", mode == "keyword" ? null : [1, 0],
                mode != "semantic", topK, budget, default);
            Check(Search(1, 64) is ["short"], $"SkipOversizedCandidates_{mode}");
            Check(Search(2, 129) is ["long-00", "short"], $"FillRemainingBudget_{mode}");
            Check(Search(2, 128) is ["long-00"] && Search(1, 130) is ["long-00"] &&
                Search(2, 0) is ["long-00", "long-01"], $"RespectBudgetAndTopK_{mode}");
        }
    }

    using (var db = new KnowledgeDatabase(":memory:", create: true))
    {
        // Opposite rankings: the second semantic hit is also second by term frequency.
        void Add(string key, string body, float[] vector)
        {
            db.Include(key);
            db.Insert(key, body, 32, vector);
        }
        Add("a", "café", [1, 0]);
        Add("b", "café café café", [0.8f, 0.6f]);
        Add("c", "café café", [0.6f, 0.8f]);
        Add("d", "café café café café", [0, 1]);
        Check(db.Rank("cafe", null, true, 1, 64, default) is ["d"] &&
            db.Rank("cafe", [1, 0], false, 1, 64, default) is ["a"] &&
            db.Rank("cafe", [1, 0], true, 1, 64, default) is ["b"], "FuseBothRankingsBeforeTopK");
        Check(db.Rank("de", null, true, 1, 64, default) is [] &&
            db.Rank("de", [1, 0], true, 1, 64, default) is ["a"], "StopWordsKeepOnlySemanticMatches");
    }

    if (args is [var folder])
    {
        var answer = Guid.NewGuid();
        await store.SaveAsync(answer, new("Overleg", "De leverancier krijgt de onderdelen niet op tijd binnen. " +
            "We schuiven de oplevering daarom door naar maart.", date), null, true, project.Id, project);
        await store.SaveAsync(Guid.NewGuid(), new("Catering", "Nora bestelt de lunch voor de deelnemers.", date),
            null, true, project.Id, project);
        await store.SaveAsync(Guid.NewGuid(), new("Kosten", "Het budget voor nieuwe laptops is goedgekeurd.", date),
            null, true, project.Id, project);
        var profile = new FileInfo(Path.Combine(folder, "model.onnx")).Length == E5Model.Small.Option.Files[0].Bytes
            ? E5Model.Small : E5Model.Base;
        var previous = profile == E5Model.Base ? E5Model.Small : E5Model.Base;
        await reader.RebuildAsync(previous, null, default);
        var previousFolder = Directory.CreateDirectory(files.ModelFolder(previous.Option)).FullName;
        var previousModel = Path.Combine(previousFolder, "model.onnx");
        File.WriteAllBytes(previousModel, [1]);
        var destination = Directory.CreateDirectory(files.ModelFolder(profile.Option)).FullName;
        foreach (var file in profile.Option.Files)
        {
            var source = Path.Combine(folder, file.Name);
            Check(await LocalSpeechModel.FileIsValidAsync(source, file, default), $"Verified_{file.Name}");
            File.Copy(source, Path.Combine(destination, file.Name));
        }
        var app = new LocalKnowledgeViewModel(store, files, new());
        app.ModelIndex = profile == E5Model.Small ? 0 : 1;
        var clock = Stopwatch.StartNew();
        await app.RefreshCommand.ExecuteAsync(null);
        Check(app.Index.ActiveModel == profile && app.ActionLabel == "Index bijwerken" &&
            app.Heading.Contains(profile.Option.Name) && !File.Exists(previousModel) &&
            (await store.ReadIndexAsync()).Project(project.Id) == project, "SwitchViaViewModel");
        Console.WriteLine($"{profile.Option.Name} switch: {clock.Elapsed.TotalSeconds:F2}s");
        clock.Restart();
        var result = await app.Index.SearchAsync("Waarom loopt het project vertraging op?", new(project.Id), 1,
            "semantic", 500, default);
        Check(result.Single().Source.Id == answer, "DutchParaphrase");
        Console.WriteLine($"Query: {clock.Elapsed.TotalSeconds:F2}s");
        var hybrid = await app.Index.SearchAsync("Wie regelt het eten voor de deelnemers?", new(), 1, "hybrid", 500, default);
        Check(hybrid.Single().Title == "Catering", "HybridWithSourceTitle");
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"Private memory: {process.PrivateMemorySize64 / 1048576} MiB; peak working set: {process.PeakWorkingSet64 / 1048576} MiB");
        app.Close();
    }
    Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
}
finally { Directory.Delete(root, true); }

internal sealed class CountingEmbedding(int dimensions = 768, Action? onEncode = null) : IEmbedding
{
    internal int Calls { get; private set; }
    public float[] Encode(string text, bool query)
    {
        Calls++;
        onEncode?.Invoke();
        var vector = new float[dimensions];
        vector[0] = 1;
        return vector;
    }
    public int CountTokens(string text) => text.Length;
    public void Dispose() { }
}

public sealed record LocalRecording(string Title, DateTimeOffset CreatedAt, TimeSpan Duration, string Status, string Folder)
{
    public bool HasNotes { get; init; }
}

internal static class FileSystem
{
    public static string AppDataDirectory { get; } = Directory.CreateTempSubdirectory("transcrai-knowledge-").FullName;
}

internal sealed class RecordingCaptureViewModel
{
    public bool IsRecordingOrFinishing => false;
}

internal static class MainThread
{
    public static void BeginInvokeOnMainThread(Action action) => action();
}

internal sealed class Application
{
    public static Application Current { get; } = new();
    public Application[] Windows => [this];
    public Application Page => this;
    public Task<bool> DisplayAlertAsync(string title, string message, string accept, string cancel) => Task.FromResult(true);
}
