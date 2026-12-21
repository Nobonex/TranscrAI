#!/usr/bin/env dotnet
#:property PublishAot=false
#:package Microsoft.Data.Sqlite@11.0.1
#:package org.k2fsa.sherpa.onnx@2.0.4
#:package Microsoft.ML.OnnxRuntime.Managed@1.24.4
#:package Tokenizers.HuggingFace@3.23.1
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Platforms/Windows/E5Embedding.cs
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

static void Check(bool success, string scenario)
{
    if (!success) throw new InvalidOperationException(scenario);
    Console.WriteLine($"OK: {scenario}");
}

var root = Directory.CreateTempSubdirectory("transcrai-knowledge-").FullName;
try
{
    var store = new NotebookStore(root);
    var project = await store.SaveProjectAsync(null, "Pilot", NotebookAccess.Read);
    var page = Guid.NewGuid();
    var date = DateTimeOffset.UtcNow;
    var note = new SessionNote("Logistiek", new string('a', 559) + " 🚌", date);
    await store.SaveAsync(page, note, null, true, project.Id, project);
    var encoder = new CountingEmbedding();
    var knowledge = new KnowledgeBase(store, _ => encoder);
    var status = await knowledge.RefreshAsync(true, null, default);
    Check(encoder.Calls == 2 && status is { Indexed: 2, Total: 2 }, "Surrogate-safe chunking");
    await knowledge.RefreshAsync(false, null, default);
    Check(encoder.Calls == 2, "Unchanged sources reuse persisted embeddings");
    var changed = note with { Text = new string('a', 559) + " 🚅" };
    await store.SaveAsync(page, changed, note, false, default, project);
    await knowledge.RefreshAsync(false, null, default);
    Check(encoder.Calls == 3, "Only changed fragment embedded");
    var lexical = new KnowledgeBase(store, _ => throw new InvalidOperationException("Unexpected model load"));
    var small = await lexical.SearchAsync("logistiek", new(), 1, "keyword", 64, default);
    Check(small is [{ Text: "🚅" }], "Keyword budget skips oversized matches without loading E5");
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
        using var cache = new E5Cache(folder);
        var real = new KnowledgeBase(store, cache.Rent);
        var clock = Stopwatch.StartNew();
        await real.RefreshAsync(true, null, default);
        Console.WriteLine($"Index: {clock.Elapsed.TotalSeconds:F2}s");
        clock.Restart();
        var result = await real.SearchAsync("Waarom loopt het project vertraging op?", new(project.Id), 1,
            "semantic", 500, default);
        Check(result.Single().Source.Id == answer, $"Dutch paraphrase with real E5 Base ({clock.Elapsed.TotalSeconds:F2}s)");
        var hybrid = await real.SearchAsync("Wie regelt het eten voor de deelnemers?", new(), 1, "hybrid", 500, default);
        Check(hybrid.Single().Title == "Catering", "Hybrid E5 Base and FTS5 with source title");
    }
}
finally { Directory.Delete(root, true); }

internal sealed class CountingEmbedding : IEmbedding
{
    internal int Calls { get; private set; }
    public float[] Encode(string text, bool query) { Calls++; return [1, 0]; }
    public int CountTokens(string text) => text.Length;
    public void Dispose() { }
}

public sealed record LocalRecording(string Title, DateTimeOffset CreatedAt, TimeSpan Duration, string Status, string Folder)
{
    public bool HasNotes { get; init; }
}
