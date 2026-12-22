#!/usr/bin/env dotnet
#:property PublishAot=false
#:package ModelContextProtocol.Core@2.5.0
#:package Microsoft.Data.Sqlite@11.0.1
#:package org.k2fsa.sherpa.onnx@2.0.4
#:package Microsoft.ML.OnnxRuntime.Managed@1.24.4
#:package Tokenizers.HuggingFace@3.23.1
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Platforms/Windows/E5Embedding.cs
#:include ../src/TranscrAI/Platforms/Windows/Knowledge*.cs
#:include ../src/TranscrAI/Services/LocalJson.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Platforms/Windows/SessionNote.cs
#:include ../src/TranscrAI/Platforms/Windows/NotebookStore.cs
#:include ../src/TranscrAI/Platforms/Windows/NotebookSources.cs
#:include ../src/TranscrAI/Platforms/Windows/NotebookMcp.cs

using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TranscrAI.Services;

if (args is ["--serve-e5", var modelRoot])
{
    using (var pid = new StreamWriter(File.Open(Path.Combine(modelRoot, "server.pid"), FileMode.CreateNew)))
        pid.Write(Environment.ProcessId);
    await NotebookMcp.RunAsync(new NotebookStore(modelRoot));
    return;
}
if (args is ["--serve-test", var directory])
{
    var host = new NotebookStore(directory);
    await NotebookMcp.RunAsync(host, knowledge: new KnowledgeBase(host, (_, _) => new TestEmbedding()));
    return;
}

var passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine($"OK: {name}");
    passed++;
}

var root = Directory.CreateTempSubdirectory("transcrai-test-mcp-").FullName;
try
{
    var executable = Path.Combine(root, "Lokale installatie", "TranscrAI.exe");
    var generic = JsonSerializer.Deserialize<JsonElement>(NotebookMcp.Configuration(executable, openCode: false))
        .GetProperty("mcpServers").GetProperty("transcrai");
    var settings = JsonSerializer.Deserialize<JsonElement>(NotebookMcp.Configuration(executable, openCode: true));
    var local = settings.GetProperty("mcp").GetProperty("servers").GetProperty("transcrai");
    Check(generic.GetProperty("command").GetString() == executable &&
        generic.GetProperty("args").EnumerateArray().Select(e => e.GetString()).SequenceEqual(["--mcp"]) &&
        local.GetProperty("type").GetString() == "local" &&
        local.GetProperty("command").EnumerateArray().Select(e => e.GetString()).SequenceEqual([executable, "--mcp"]),
        "ClientConfigurationPreservesPathsAndArguments");
    var store = new NotebookStore(root);
    var secret = await store.SaveProjectAsync(null, "Privéoverleg");
    var shared = await store.SaveProjectAsync(null, "Werk", NotebookAccess.Read);
    var second = await store.SaveProjectAsync(null, "Tweede", NotebookAccess.Write);
    var loose = Guid.NewGuid();
    var privateId = Guid.NewGuid();
    var meeting = Guid.NewGuid();
    var original = new SessionNote("Werkoverleg", "Beknopt verslag", DateTimeOffset.UtcNow);
    await store.SaveAsync(loose, original with { Text = "Losse inhoud" }, null, true, Guid.Empty);
    await store.SaveAsync(privateId, original with { Text = "Vertrouwelijk" }, null, true, secret.Id);
    await store.SaveAsync(meeting, original, null, true, shared.Id, shared);
    await File.WriteAllTextAsync(Path.Combine(store.Folder(meeting), "transcript.json"), "nooit delen");
    await File.WriteAllTextAsync(Path.Combine(store.Folder(meeting), "opname.json"), "geen audio");

    var runtime = new DirectoryInfo(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());
    var dotnet = runtime.Parent!.Parent!.Parent!.FullName;
    StdioClientTransport Transport() => new(new()
    {
        Command = "dotnet",
        Arguments = [typeof(NotebookMcp).Assembly.Location, args.Length == 2 ? "--serve-e5" : "--serve-test", root],
        EnvironmentVariables = new Dictionary<string, string?>
        {
            ["PATH"] = dotnet + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH")
        }
    });
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    await using var client = await McpClient.CreateAsync(Transport(), cancellationToken: timeout.Token);

    async Task<JsonElement> Call(string tool, object? input = null, string? error = null)
    {
        var result = await client.CallToolAsync(tool,
            JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(input ?? new { })),
            cancellationToken: timeout.Token);
        var text = string.Join("", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        if (error is not null)
        {
            if (result.IsError != true || !text.Contains(error, StringComparison.OrdinalIgnoreCase) ||
                text.Contains(root) || text.Contains("Vertrouwelijk"))
                throw new InvalidOperationException($"{tool}: expected error {error}, received {text}");
            return default;
        }
        if (result.IsError == true) throw new InvalidOperationException($"{tool}: {text}");
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
    Check(client.ServerInfo?.Name == "transcrai" && tools.Select(t => t.Name).Order().SequenceEqual(
        ["create_page", "get_context", "get_index_status", "get_page", "get_transcript", "list_pages", "list_projects", "list_transcripts", "move_page",
         "search_knowledge", "search_pages", "search_transcripts", "update_page"]),
        "StdioHandshakeAndDiscovery");
    var projects = await Call("list_projects");
    Check(projects.EnumerateArray().Select(p => (p.GetProperty("projectId").GetGuid(),
            p.GetProperty("title").GetString(), p.GetProperty("canWrite").GetBoolean()))
        .SequenceEqual([(shared.Id, "Werk", false), (second.Id, "Tweede", true)]),
        "OnlyExplicitlySharedProjects");
    foreach (var id in new[] { loose, privateId, secret.Id, Guid.NewGuid(), Guid.Empty })
    {
        await Call("get_page", new { pageId = id }, "not shared");
        await Call("update_page", new { pageId = id, revision = "oud", markdown = "Ongewenst" }, "not shared");
        await Call("move_page", new { pageId = id, revision = "oud", parentId = second.Id }, "not shared");
    }
    await Call("create_page", new { projectId = secret.Id, title = "Ongewenst" }, "not shared");
    await Call("list_pages", new { projectId = secret.Id }, "not shared");
    var hits = await Call("search_pages", new { query = "Vertrouwelijk" });
    Check(hits.GetProperty("pages").GetArrayLength() == 0 && !projects.ToString().Contains("Privéoverleg") &&
        (await SessionNote.ReadAsync(store.Folder(privateId)))?.Text == "Vertrouwelijk" &&
        (await SessionNote.ReadAsync(store.Folder(loose)))?.Text == "Losse inhoud",
        "PrivateNotesStayHidden");
    var knowledge = new KnowledgeBase(store, (_, _) => new TestEmbedding());
    Check(!(await Call("get_index_status")).GetProperty("enabled").GetBoolean(), "IndexIsOptIn");
    await Call("search_knowledge", new { query = "overleg" }, "disabled");
    if (args is [var baseFolder, var smallFolder])
    {
        // Keep a single stdio server alive as the app replaces the index.
        string Folder(E5Model profile) => Path.Combine(root, "Models", profile.Option.Subfolder!);
        using var cache = new E5Cache(Folder);
        var app = new KnowledgeBase(store, cache.Rent);
        using var server = Process.GetProcessById(int.Parse(File.ReadAllText(Path.Combine(root, "server.pid"))));
        using var appProcess = Process.GetCurrentProcess();
        foreach (var (profile, source) in new[] { (E5Model.Base, baseFolder), (E5Model.Small, smallFolder) })
        {
            Directory.CreateDirectory(Folder(profile));
            foreach (var file in profile.Option.Files)
                File.Copy(Path.Combine(source, file.Name), Path.Combine(Folder(profile), file.Name));
            await app.RebuildAsync(profile, null, timeout.Token);
            var matches = await Call("search_knowledge", new { query = "vergadering", mode = "semantic" });
            Check(matches.GetArrayLength() == 1 && matches[0].GetProperty("pageId").GetGuid() == meeting,
                $"LiveMcpSwitch_{profile.Option.Id}");
            appProcess.Refresh();
            server.Refresh();
            Console.WriteLine($"Private memory (MiB): app test {appProcess.PrivateMemorySize64 / 1048576}, MCP {server.PrivateMemorySize64 / 1048576}");
        }
        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
        return;
    }
    var built = await knowledge.RefreshAsync(true, null, default);
    Check(built.Indexed == 3 && (await Call("get_index_status")).GetProperty("indexed").GetInt32() == 1,
        "IndexStatusHidesPrivateAndLooseSources");
    await Call("get_index_status", new { projectId = secret.Id }, "not shared");
    await Call("search_knowledge", new { query = "overleg", projectId = secret.Id }, "not shared");
    await Call("get_context", new { query = " " }, "search term");
    await Call("search_knowledge", new { query = "test", topK = 900 }, "topK");
    await Call("search_knowledge", new { query = "test", sourceTypes = new[] { "audio" } }, "note");
    var semantic = await Call("search_knowledge", new { query = "Vertrouwelijk", mode = "semantic", topK = 1 });
    Check(semantic.GetArrayLength() == 1 && semantic[0].GetProperty("pageId").GetGuid() == meeting &&
        !semantic.ToString().Contains("Vertrouwelijk"), "PrivateNearestNeighboursExcludedBeforeTopK");
    Check((await Call("search_knowledge", new { query = "Vertrouwelijk", mode = "keyword" })).GetArrayLength() == 0 &&
        (await Call("search_knowledge", new { query = "verslag", mode = "keyword" }))[0].GetProperty("text").GetString() == original.Text,
        "KeywordMatchesOnlySharedContent");
    var page = await Call("get_page", new { pageId = meeting });
    var current = page.GetProperty("revision").GetString();
    Check(page.GetProperty("format").GetString() == "text" && page.GetProperty("content").GetString() == "Beknopt verslag" &&
        !page.ToString().Contains("nooit delen") && !page.ToString().Contains("geen audio") &&
        !page.ToString().Contains("Opnames"), "MeetingSharesOnlyNote");
    await Call("create_page", new { projectId = shared.Id, title = "Ongewenst" }, "read-only");
    await Call("update_page", new { pageId = meeting, revision = current, markdown = "Ongewenst" }, "read-only");
    await Call("move_page", new { pageId = meeting, revision = current, parentId = shared.Id }, "read-only");
    Check((await SessionNote.ReadAsync(store.Folder(meeting))) == original && store.PageIds().Count() == 3,
        "ReadOnlyBlocksWrites");
    shared = await store.SaveProjectAsync(shared.Id, shared.Title, NotebookAccess.Write);
    const string diagram = "# Stappen\n\n**Agenda**\n\n```mermaid\nflowchart LR\n  A --> B\n```";
    var child = await Call("create_page", new { projectId = shared.Id, parentId = meeting, title = "Plan", markdown = diagram });
    var childId = child.GetProperty("pageId").GetGuid();
    var stored = await Call("get_page", new { pageId = childId });
    Check(stored.GetProperty("parentId").GetGuid() == meeting && stored.GetProperty("content").GetString() == diagram &&
        stored.GetProperty("format").GetString() == "markdown" && (await SessionNote.ReadAsync(store.Folder(childId)))?.Markdown == diagram,
        "CreateAndReadNestedMarkdown");
    var search = await Call("search_pages", new { query = "aGENda", projectId = shared.Id });
    Check(search.GetProperty("pages").GetArrayLength() == 1 && search.GetProperty("pages")[0].GetProperty("pageId").GetGuid() == childId,
        "SearchByMarkdownBody");
    var rootPage = await Call("create_page", new { projectId = shared.Id, title = "Projectnotities" });
    var rootId = rootPage.GetProperty("pageId").GetGuid();
    Check(rootPage.GetProperty("parentId").GetGuid() == shared.Id, "OmittedParentUsesProjectRoot");
    await Call("create_page", new { projectId = shared.Id, parentId = privateId, title = "Verborgen" }, "same project");
    await Call("create_page", new { projectId = shared.Id, title = "  " }, "title");
    await Call("create_page", new { projectId = shared.Id, title = "Eerste\nTweede" }, "title");
    await Call("create_page", new { projectId = shared.Id, title = new string('x', 241) }, "title");
    await Call("create_page", new { projectId = shared.Id, title = "Nul", markdown = "A\0B" }, "null bytes");
    await Call("search_pages", new { query = " " }, "search term");
    await Call("search_pages", new { query = "Beknopt", projectId = secret.Id }, "not shared");
    await Call("list_pages", new { projectId = shared.Id, offset = -1 }, "offset");
    Check(store.PageIds().Count() == 5, "InvalidInputDoesNotCreatePages");

    var revision = stored.GetProperty("revision").GetString();
    await Call("move_page", new { pageId = meeting, revision = current, parentId = childId }, "lus");
    await Call("move_page", new { pageId = childId, revision, parentId = second.Id }, "same project");
    var moved = await Call("move_page", new { pageId = childId, revision, parentId = rootId });
    Check(moved.GetProperty("parentId").GetGuid() == rootId && moved.GetProperty("revision").GetString() != revision &&
        (await store.ReadIndexAsync()).Parent(childId) == rootId, "MoveWithinSharedProject");
    await Call("update_page", new { pageId = childId, revision, markdown = "Oud" }, "conflict");
    revision = moved.GetProperty("revision").GetString();
    var renamed = await Call("update_page", new { pageId = childId, revision, title = "Planning" });
    Check(renamed.GetProperty("title").GetString() == "Planning" &&
        (await SessionNote.ReadAsync(store.Folder(childId)))?.Markdown == diagram, "RenamePreservesDiagram");
    await Call("update_page", new { pageId = childId, revision, markdown = "" }, "conflict");
    Check((await SessionNote.ReadAsync(store.Folder(childId)))?.Text == diagram, "UpdateRejectsStaleRevision");
    revision = renamed.GetProperty("revision").GetString();
    await Call("update_page", new { pageId = childId, revision }, "title or");
    var emptied = await Call("update_page", new { pageId = childId, revision, markdown = "" });
    Check((await SessionNote.ReadAsync(store.Folder(childId))) is { Markdown: "", Title: "Planning", Text: "" },
        "ExplicitEmptyBodyClearsText");
    var expectedIds = new HashSet<Guid> { meeting, childId, rootId };
    for (var i = 0; i < 49; i++)
    {
        var id = Guid.NewGuid();
        await store.SaveAsync(id, original with { Text = "Extra pagina" }, null, true, shared.Id, shared);
        expectedIds.Add(id);
    }
    var first = await Call("list_pages", new { projectId = shared.Id });
    var last = await Call("list_pages", new { projectId = shared.Id, offset = first.GetProperty("nextOffset").GetInt32() });
    var ids = first.GetProperty("pages").EnumerateArray().Concat(last.GetProperty("pages").EnumerateArray())
        .Select(p => p.GetProperty("pageId").GetGuid()).ToHashSet();
    Check(first.GetProperty("pages").GetArrayLength() == 50 && last.GetProperty("pages").GetArrayLength() == 2 &&
        first.GetProperty("nextOffset").GetInt32() == 50 && ids.SetEquals(expectedIds) &&
        (!last.TryGetProperty("nextOffset", out var next) || next.ValueKind == JsonValueKind.Null), "PaginationIsStableAndScoped");
    var parent = Path.Combine(store.Folder(rootId), SessionNote.FileName);
    File.Move(parent, parent + ".saved");
    revision = emptied.GetProperty("revision").GetString();
    await Call("get_page", new { pageId = childId }, "not shared");
    await Call("update_page", new { pageId = childId, revision, title = "Verborgen" }, "not shared");
    await Call("move_page", new { pageId = childId, revision, parentId = shared.Id }, "not shared");
    await Call("create_page", new { projectId = shared.Id, parentId = childId, title = "Onzichtbare pagina" }, "same project");
    var withoutParent = await Call("list_pages", new { projectId = shared.Id });
    Check((await Call("search_pages", new { query = "Planning" })).GetProperty("pages").GetArrayLength() == 0 &&
        withoutParent.GetProperty("pages").GetArrayLength() == 50 &&
        withoutParent.GetProperty("pages").EnumerateArray().All(p => p.GetProperty("pageId").GetGuid() != childId) &&
        (await SessionNote.ReadAsync(store.Folder(childId)))?.Title == "Planning", "MissingParentHidesEntireBranch");
    File.Move(parent + ".saved", parent);
    var restored = await Call("get_page", new { pageId = childId });
    Check(restored.GetProperty("parentId").GetGuid() == rootId && restored.GetProperty("revision").GetString() == revision,
        "RestoredParentMakesChildReadable");

    // The local user can move the whole branch to another shared project.
    // The immediate parent and body of this child do not change in that move.
    await store.MoveAsync(rootId, second.Id, shared.Id, shared, second);
    var relocated = await Call("get_page", new { pageId = childId });
    await Call("update_page", new { pageId = childId, revision, markdown = "Voor het vorige project" }, "conflict");
    Check(relocated.GetProperty("projectId").GetGuid() == second.Id && relocated.GetProperty("parentId").GetGuid() == rootId &&
        relocated.GetProperty("revision").GetString() != revision && (await SessionNote.ReadAsync(store.Folder(childId)))?.Text == "",
        "MovedBranchInvalidatesChildRevision");
    await store.MoveAsync(rootId, shared.Id, second.Id, second, shared);
    revision = (await Call("get_page", new { pageId = childId })).GetProperty("revision").GetString();

    // Two independent stdio processes edit the same saved revision. Either
    // may win, but the other must receive a conflict and leave the winner intact.
    await using (var peer = await McpClient.CreateAsync(Transport(), cancellationToken: timeout.Token))
    {
        var baseline = (await Call("get_page", new { pageId = rootId })).GetProperty("revision").GetString();
        async Task<CallToolResult> Edit(McpClient writer, string body) => await writer.CallToolAsync("update_page",
            new Dictionary<string, object?> { ["pageId"] = rootId, ["revision"] = baseline, ["markdown"] = body },
            cancellationToken: timeout.Token);
        string[] proposals = ["**Eerste versie**", "_Tweede versie_"];
        var results = await Task.WhenAll(Edit(client, proposals[0]), Edit(peer, proposals[1]));
        var winner = Array.FindIndex(results, result => result.IsError != true);
        var storedResult = await Call("get_page", new { pageId = rootId });
        Check(winner >= 0 && results[1 - winner].IsError == true &&
            results[1 - winner].Content.OfType<TextContentBlock>().Any(b => b.Text.Contains("conflict", StringComparison.OrdinalIgnoreCase)) &&
            storedResult.GetProperty("content").GetString() == proposals[winner] &&
            storedResult.GetProperty("revision").GetString() != baseline &&
            (await SessionNote.ReadAsync(store.Folder(rootId)))?.Markdown == proposals[winner], "ConcurrentClientsCommitOneRevision");
    }

    await Call("update_page", new { pageId = childId, revision, title = "Mislukt", markdown = new string('a', 500001) }, "500000");
    Check((await Call("get_page", new { pageId = childId })).GetProperty("revision").GetString() == revision,
        "OversizeUpdateIsAtomic");
    var maxTitle = new string('x', 240);
    var maxBody = new string('b', 500000);
    var maximum = await Call("update_page", new { pageId = childId, revision, title = maxTitle, markdown = maxBody });
    Check(maximum.GetProperty("title").GetString() == maxTitle &&
        (await Call("get_page", new { pageId = childId })).GetProperty("content").GetString() == maxBody,
        "MaximumTitleAndContentRoundTrip");
    var rich = original with { Markdown = "**Beknopt** verslag", Document = """{"type":"doc","content":[]}""" };
    await store.SaveAsync(meeting, rich, original, false, default, shared);
    var richPage = await Call("get_page", new { pageId = meeting });
    Check(richPage.GetProperty("content").GetString() == rich.Markdown && !richPage.TryGetProperty("document", out _) &&
        richPage.GetProperty("revision").GetString() != current, "RichEditorVersionExportsOnlyMarkdown");
    await Call("update_page", new { pageId = meeting, revision = current, markdown = "Overschrijven" }, "conflict");
    var same = await Call("update_page", new { pageId = meeting, revision = richPage.GetProperty("revision"),
        title = "Jaarplan", markdown = rich.Markdown });
    Check((await SessionNote.ReadAsync(store.Folder(meeting))) == rich with { Title = "Jaarplan" },
        "UnchangedMarkdownRetainsEditorDocument");
    var replaced = await Call("update_page", new { pageId = meeting, revision = same.GetProperty("revision"), markdown = diagram });
    Check((await SessionNote.ReadAsync(store.Folder(meeting))) == new SessionNote("Jaarplan", diagram, original.CreatedAt, diagram) &&
        await File.ReadAllTextAsync(Path.Combine(store.Folder(meeting), "transcript.json")) == "nooit delen",
        "NewMarkdownReplacesOnlyNoteBody");
    current = replaced.GetProperty("revision").GetString();
    await store.ChangeAccessAsync(shared, NotebookAccess.Read);
    await Call("update_page", new { pageId = meeting, revision = current, markdown = "Na beperken" }, "read-only");
    Check((await Call("get_page", new { pageId = meeting })).GetProperty("content").GetString() == diagram, "DowngradeDuringSession");
    var recording = Guid.NewGuid();
    var demo = Enumerable.Range(0, 51).Select(i => new TranscriptSegment(TimeSpan.FromSeconds(i), "Microfoon",
        i == 50 ? "De begroting is goedgekeurd." : "Agendapunt") { Speaker = 2, OriginalText = "Oud bedrag",
            OverlapSuggestion = "Onbevestigde tekst" }).ToArray();
    foreach (var id in new[] { recording, privateId, meeting })
    {
        Directory.CreateDirectory(store.Folder(id));
        await LocalJson.WriteJsonAsync(Path.Combine(store.Folder(id), "transcript.json"),
            new { Title = id == recording ? "Bestuur" : "Verborgen", Segments = demo });
        await LocalJson.WriteJsonAsync(Path.Combine(store.Folder(id), "opname.json"),
            new { original.CreatedAt, Audio = "Geen audiopad delen" });
    }
    await store.AssignRecordingAsync(privateId, null, secret);
    await store.AssignRecordingAsync(recording, null, shared with { Access = NotebookAccess.Read });
    foreach (var id in new[] { meeting, privateId, Guid.NewGuid() })
        await Call("get_transcript", new { recordingId = id }, "not shared");
    await Call("get_page", new { pageId = recording }, "not shared");
    await Call("list_transcripts", new { projectId = secret.Id }, "not shared");
    await Call("search_transcripts", new { query = " " }, "search term");
    await Call("get_transcript", new { recordingId = recording, offset = -1 }, "offset");
    var transcripts = (await Call("list_transcripts")).GetProperty("transcripts");
    var found = (await Call("search_transcripts", new { query = "BEGROTING" })).GetProperty("transcripts");
    Check(transcripts.GetArrayLength() == 1 && found.GetArrayLength() == 1 &&
        found[0].GetProperty("recordingId").GetGuid() == recording && found[0].GetProperty("matchOffset").GetInt32() == 50 &&
        found[0].GetProperty("createdAt").GetDateTimeOffset() == original.CreatedAt &&
        (await Call("search_transcripts", new { query = "Begroting", projectId = second.Id })).GetProperty("transcripts").GetArrayLength() == 0,
        "TranscriptSearchRequiresSeparateRecordingPlacement");
    var start = await Call("get_transcript", new { recordingId = recording });
    var end = await Call("get_transcript", new { recordingId = recording, offset = start.GetProperty("nextOffset").GetInt32() });
    var passage = end.GetProperty("passages")[0];
    Check(start.GetProperty("passages").GetArrayLength() == 50 && end.GetProperty("passages").GetArrayLength() == 1 &&
        passage.GetProperty("timestamp").Deserialize<TimeSpan>().TotalSeconds == 50 && passage.GetProperty("source").GetString()!.Contains("Spreker 2") &&
        passage.GetProperty("text").GetString() == demo[50].Text && !end.ToString().Contains("Oud bedrag") &&
        !end.ToString().Contains("Onbevestigde") && !end.ToString().Contains("audiopad") && !end.ToString().Contains(root),
        "TranscriptPagesOnlyExposeSavedTextAndCitationMetadata");
    var context = await Call("get_context", new { query = "begroting", projectId = shared.Id, maxTokens = 64 });
    var top = context[0];
    Check(top.GetProperty("recordingId").GetGuid() == recording && top.GetProperty("matchOffset").GetInt32() == 50 &&
        top.GetProperty("timestamp").Deserialize<TimeSpan>().TotalSeconds == 50 &&
        context.EnumerateArray().Sum(hit => hit.GetProperty("text").GetString()!.Length) <= 64 &&
        !context.ToString().Contains("Verborgen") && !context.ToString().Contains("Oud bedrag") &&
        !context.ToString().Contains("Onbevestigde") && !context.ToString().Contains("audiopad"),
        "HybridContextCitesApprovedTextWithinBudget");
    var onlyNotes = await Call("search_knowledge", new { query = "begroting", sourceTypes = new[] { "note" } });
    Check(onlyNotes.EnumerateArray().All(hit => hit.GetProperty("sourceType").GetString() == "note") &&
        (await Call("search_knowledge", new { query = "Beknopt", mode = "keyword" })).GetArrayLength() == 0,
        "ChangedPagesAndIndependentTypeFilter");
    var revoke = new KnowledgeBase(store, (_, _) => new TestEmbedding(() =>
        store.SaveProjectAsync(shared.Id, shared.Title, NotebookAccess.Private).GetAwaiter().GetResult()));
    try
    {
        await revoke.SearchAsync("begroting", new(shared.Id), 3, "hybrid", 0, default);
        throw new InvalidOperationException("Revoked project remained visible");
    }
    catch (NotebookException) { Check(true, "RightsRecheckedAfterInference"); }
    Check((await Call("search_knowledge", new { query = "begroting", mode = "keyword" })).GetArrayLength() == 0,
        "RevokedVectorsIneligible");
    await Call("get_context", new { query = "begroting", projectId = shared.Id }, "not shared");
    await Call("get_transcript", new { recordingId = recording }, "not shared");
    Check((await Call("list_transcripts")).GetProperty("transcripts").GetArrayLength() == 0, "TranscriptRevocationIsImmediate");
    await Call("get_page", new { pageId = meeting }, "not shared");
    await Call("update_page", new { pageId = meeting, revision = current, markdown = "Na intrekken" }, "not shared");
    Check((await Call("list_projects")).GetArrayLength() == 1 &&
        (await Call("search_pages", new { query = "Jaarplan" })).GetProperty("pages").GetArrayLength() == 0 &&
        (await SessionNote.ReadAsync(store.Folder(meeting)))?.Markdown == diagram,
        "RevokeDuringSession");

    // Two equally frequent words. Duplicate whichever one ranks first in a
    // private note: only a search that includes that note may change order.
    var travel = Guid.NewGuid();
    Directory.CreateDirectory(store.Folder(travel));
    var vehicles = new[] { "", " \t ", "auto", "taxi", "bus", "metro", "trein", "fiets" };
    await LocalJson.WriteJsonAsync(Path.Combine(store.Folder(travel), "transcript.json"), new
    {
        Title = "Reis",
        Segments = vehicles.Select((word, i) => new TranscriptSegment(TimeSpan.FromSeconds(i), "Sam", word))
    });
    await store.AssignRecordingAsync(travel, null, second);
    async Task<string[]> TravelHits(Guid? projectId = null, string[]? sourceTypes = null) =>
        (await Call("search_knowledge", new { query = "auto taxi", mode = "keyword", projectId, sourceTypes }))
            .EnumerateArray().Select(hit => hit.GetProperty("text").GetString()!).ToArray();

    var order = await TravelHits();
    Check(order.Order().SequenceEqual(["auto", "taxi"]), "BothTravelTermsMatch");
    var car = (await Call("search_knowledge", new { query = "auto", mode = "keyword" }))[0];
    var offset = car.GetProperty("matchOffset").GetInt32();
    Check(car.GetProperty("recordingId").GetGuid() == travel && offset == 2 &&
        (await Call("get_transcript", new { recordingId = travel, offset }))
        .GetProperty("passages")[0].GetProperty("text").GetString() == "auto", "McpOffsetIncludesBlankPassages");
    await store.SaveAsync(Guid.NewGuid(), new("Reis", order[0], original.CreatedAt), null, true, secret.Id);
    await knowledge.RefreshAsync(false, null, default);
    Check((await TravelHits()).SequenceEqual(order), "PrivateTermsDoNotChangeSharedRanking");
    await store.ChangeAccessAsync(secret, NotebookAccess.Read);
    Check((await TravelHits()).SequenceEqual([order[1], order[0], order[0]]) &&
        (await TravelHits(second.Id)).SequenceEqual(order) &&
        (await TravelHits(sourceTypes: ["transcript"])).SequenceEqual(order), "RankingUsesOnlySelectedSources");
    await store.ChangeAccessAsync(secret with { Access = NotebookAccess.Read }, NotebookAccess.Private);
    Check((await TravelHits()).SequenceEqual(order), "RevokedTermsStopAffectingRanking");

    var indexPath = Path.Combine(root, "notitieprojecten.json");
    var pageCount = store.PageIds().Count();
    await File.WriteAllTextAsync(indexPath, "{");
    await Call("list_projects", error: "unavailable");
    await Call("search_knowledge", new { query = "begroting" }, "unavailable");
    await Call("create_page", new { projectId = second.Id, title = "Fout" }, "unavailable");
    Check(await File.ReadAllTextAsync(indexPath) == "{" && store.PageIds().Count() == pageCount, "UnreadableIndexFailsClosed");
}
finally { Directory.Delete(root, true); }
Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");

public sealed record LocalRecording(string Title, DateTimeOffset CreatedAt, TimeSpan Duration, string Status, string Folder)
{
    public bool HasNotes { get; init; }
}

// Deterministic two-dimensional fixtures for the stdio process. A literal
// private match outranks every shared vector if filtering happens too late.
internal sealed class TestEmbedding(Action? beforeQuery = null) : IEmbedding
{
    public float[] Encode(string text, bool query)
    {
        if (query) beforeQuery?.Invoke();
        return text.Contains("Vertrouwelijk") || text.Contains("begroting") ? [1, 0] : [0, 1];
    }
    public int CountTokens(string text) => text.Length;
    public void Dispose() { }
}
