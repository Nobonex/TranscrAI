#!/usr/bin/env dotnet
#:property PublishAot=false
#:package CommunityToolkit.Mvvm@8.4.2
#:include ../src/TranscrAI/Services/LocalJson.cs
#:include ../src/TranscrAI/Platforms/Windows/SessionNote.cs
#:include ../src/TranscrAI/Platforms/Windows/SessionNotesViewModel.cs
#:include ../src/TranscrAI/Platforms/Windows/NotebookStore.cs
#:include ../src/TranscrAI/Platforms/Windows/NotebookViewModel.cs

using System.Text.Json;
using TranscrAI.Services;
using TranscrAI.ViewModels;

var passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine($"OK: {name}");
    passed++;
}

static async Task<bool> Refused(Func<Task> action)
{
    try { await action(); }
    catch (NotebookException) { return true; }
    return false;
}

var root = Directory.CreateTempSubdirectory("transcrai-test-projects-").FullName;
try
{
    var store = new NotebookStore(root);
    var book = new NotebookViewModel(store);
    Check(await book.ReloadAsync(null) && book.IsEmpty && book.Rows is [{ Title: "Losse notities", Level: 0 }],
        "EmptyNotebook");
    await book.NewAsync(Guid.Empty);
    await book.NewAsync(Guid.Empty);
    Check(book.Rows.Count == 2 && book.Current!.IsNewNote && !store.PageIds().Any(), "DiscardUntouchedDraft");
    await book.SaveProjectAsync(null, " Onderzoek ");
    var project = book.Projects.Single();
    Check(project.Title == "Onderzoek" && project.Access == NotebookAccess.Private &&
        await Refused(() => book.SaveProjectAsync(null, "onderzoek")) &&
        await Refused(() => book.SaveProjectAsync(null, "Losse notities")) &&
        await Refused(() => book.SaveProjectAsync(null, "   ")) &&
        await Refused(() => book.SaveProjectAsync(null, new string('a', 121))), "UniquePrivateProject");
    await book.SaveProjectAsync(null, "Ontwerp");
    var other = book.Projects.Single(p => p.Title == "Ontwerp");
    await book.NewAsync(project.Id);
    var parent = book.Current!;
    parent.Title = "Bevindingen";
    await book.NewAsync(parent.Id);
    var child = book.Current!;
    child.Title = "Interviews";
    await book.NewAsync(child.Id);
    var nested = book.Current!;
    nested.Title = "Week 1";
    const string text = "Zes aanmeldingen";
    const string markdown = "**Zes** aanmeldingen";
    const string document = """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","marks":[{"type":"bold"}],"text":"Zes"},{"type":"text","text":" aanmeldingen"}]}]}""";
    nested.UpdateDocument(text, markdown, document);
    Check(await nested.FlushAsync() && !nested.IsDirty && book.Breadcrumb == "Notities / Onderzoek / Bevindingen / Interviews / Week 1",
        "NestedBreadcrumb");
    var reopened = new NotebookViewModel(new NotebookStore(root));
    Check(await reopened.ReloadAsync(null, nested.Id) && reopened.Rows.Single(r => r.IsCurrent) is
        { Title: "Week 1", Level: 3 } && reopened.CurrentParent == child.Id && reopened.ProjectOf(nested.Id) == project,
        "ProjectTreeSurvivesRestart");
    var copy = reopened.Current!;
    Check(copy.Snapshot.Text == text && copy.Snapshot.Markdown == markdown && copy.Snapshot.Document == document,
        "RichNoteRoundTrip");
    copy.UpdateDocument(text, text, document.Replace("\"bold\"", "\"italic\""));
    Check(copy.IsDirty && await copy.FlushAsync() && (await SessionNote.ReadAsync(copy.Folder))?.Document?.Contains("italic") == true,
        "FormattingOnlyEditIsSaved");
    reopened.Toggle(parent.Id);
    Check(reopened.Rows.All(r => r.Id != child.Id && r.Id != nested.Id) &&
        !reopened.Rows.Single(r => r.Id == parent.Id).Expanded, "CollapseBranch");
    reopened.Search = " AANMELDINGEN ";
    Check(reopened.Rows.Select(r => r.Title).SequenceEqual(["Onderzoek", "Bevindingen", "Interviews", "Week 1"]),
        "SearchKeepsAncestors");
    reopened.Toggle(child.Id);
    Check(reopened.Rows.Single(r => r.Id == child.Id) is { HasChildren: true, Expanded: false } &&
        reopened.Rows.All(r => r.Id != nested.Id), "CollapseWithinSearch");
    reopened.Search = "Week 1";
    Check(reopened.Rows.Single(r => r.Id == nested.Id).IsCurrent && reopened.Rows.Single(r => r.Id == child.Id).Expanded,
        "ChangedQueryRevealsHiddenHits");
    reopened.Search = "Onbekend";
    Check(reopened.NoResults && reopened.Rows.Count == 0, "EmptySearchResults");
    reopened.Search = null;
    Check(!reopened.NoResults && reopened.Rows.All(r => r.Id != child.Id), "SearchRestoresCollapse");
    Check(!reopened.Destinations(parent.Id).Any(r => r.Id == parent.Id || r.Id == child.Id || r.Id == nested.Id) &&
        await Refused(() => reopened.MoveAsync(parent.Id, nested.Id)) && await Refused(() => reopened.MoveAsync(parent.Id, parent.Id)) &&
        (await store.ReadIndexAsync()).ProjectId(nested.Id) == project.Id, "RejectDescendantAsParent");
    Check(await Refused(() => reopened.MoveAsync(parent.Id, Guid.NewGuid())), "RejectMissingParent");
    await reopened.MoveAsync(child.Id, other.Id);
    Check(reopened.Breadcrumb == "Notities / Ontwerp / Interviews / Week 1" &&
        reopened.Rows.Single(r => r.IsCurrent).Level == 2 && reopened.Current!.Snapshot.Document!.Contains("italic") &&
        (await store.ReadIndexAsync()).ProjectId(nested.Id) == other.Id, "MovePageWithChildren");
    Check(await Refused(() => book.MoveAsync(child.Id, Guid.Empty)) &&
        (await store.ReadIndexAsync()).Parent(child.Id) == other.Id, "StaleMoveIsRejected");
    await reopened.SaveProjectAsync(other.Id, "Toetsen");
    Check(reopened.Breadcrumb.Contains("Toetsen / Interviews") && reopened.Projects.Count == 2,
        "RenameProjectKeepsSelectedPage");
    await reopened.DeleteProjectAsync(other.Id);
    Check(reopened.Breadcrumb == "Notities / Losse notities / Interviews / Week 1" &&
        (await store.ReadIndexAsync()).Parent(child.Id) == Guid.Empty && reopened.CurrentParent == child.Id &&
        (await SessionNote.ReadAsync(copy.Folder))?.Text == text, "DeleteProjectKeepsNotes");
    await reopened.MoveAsync(child.Id, project.Id);
    await store.DeleteAsync(child.Id, child.LastSaved, f => Directory.Delete(f, true));
    Check(await reopened.ReloadAsync(null, nested.Id) && reopened.CurrentParent == Guid.Empty &&
        reopened.Current?.Text == text && !store.HasPage(child.Id), "DeletingParentPreservesChildren");

    await nested.LoadAsync();
    var remote = reopened.Current!;
    remote.Title = "Versie van een andere client";
    await remote.FlushAsync();
    nested.Title = "Lokale invoer";
    Check(!await nested.FlushAsync() && nested.Conflict && nested.IsDirty &&
        (await SessionNote.ReadAsync(nested.Folder))?.Title == "Versie van een andere client", "ConcurrentEditDoesNotOverwrite");
    await nested.SaveCopyCommand.ExecuteAsync(null);
    var saved = await Task.WhenAll(store.PageIds().Select(id => SessionNote.ReadAsync(store.Folder(id))));
    Check(!nested.IsDirty && !nested.Conflict && nested.Title == "Versie van een andere client" &&
        saved.Count(p => p?.Title == "Lokale invoer (kopie)" && p.Text == text && p.Document!.Contains("italic")) == 1,
        "ConcurrentEditPreservesBothVersions");
    var privateCopy = book.Rows.Single(r => r.Title == "Lokale invoer (kopie)");
    Check(privateCopy is { Parent: var location, Level: 1 } && location == Guid.Empty &&
        (await store.ReadIndexAsync()).ProjectId(privateCopy.Id) == Guid.Empty &&
        book.Rows.Single(r => r.IsCurrent).Title == "Versie van een andere client", "PrivateCopyAppearsImmediately");
    var meetings = Guid.NewGuid();
    var meetingFolder = Directory.CreateDirectory(store.Folder(meetings)).FullName;
    await File.WriteAllTextAsync(Path.Combine(meetingFolder, "notities.json"),
        """{"Title":"Bespreking","Text":"# Letterlijk","CreatedAt":"2026-12-01T10:00:00+01:00"}""");
    await File.WriteAllTextAsync(Path.Combine(meetingFolder, "transcript.json"), "Alleen transcript");
    Check(await book.ReloadAsync(null, meetings) && book.HasRecording && book.Current!.Text == "# Letterlijk" &&
        book.Current.Snapshot.Markdown is null && book.Rows.Single(r => r.Id == meetings).HasRecording, "LegacyAndMeetingNotes");
    await book.MoveAsync(meetings, project.Id);
    Check(await File.ReadAllTextAsync(Path.Combine(meetingFolder, "transcript.json")) == "Alleen transcript" &&
        (await store.ReadIndexAsync()).ProjectId(meetings) == project.Id, "PlaceMeetingWithoutTouchingTranscript");
    Check(await book.ReloadAsync(meetingFolder) && book.Rows.All(r => r.Id != meetings) && book.Current?.Id != meetings,
        "ExcludeLiveEditorFromNotebook");
    Check(await book.ReloadAsync(null, child.Id) && book.IsEmpty && book.HasError && book.Rows.Any(r => r.Id == meetings),
        "MissingSelectionDoesNotOpenUnrelatedPage");
    await book.OpenAsync(meetings);
    Check(!book.HasError && book.HasRecording && book.Current!.Id == meetings, "OpenAfterStaleSelection");

    await book.NewAsync(meetings);
    var draft = book.Current!;
    await store.ChangeAccessAsync(project, NotebookAccess.Read);
    draft.UpdateDocument(text, markdown, document);
    Check(!await draft.FlushAsync() && draft.Conflict && draft.CopyLabel == "Los bewaren" && !store.HasPage(draft.Id) &&
        !(await store.ReadIndexAsync()).Parents.ContainsKey(draft.Id), "AccessChangeBlocksDraftPublication");
    await draft.SaveCopyCommand.ExecuteAsync(null);
    Check(!draft.IsNewNote && !draft.IsDirty && !draft.Conflict && !draft.IsShared && book.CurrentParent == Guid.Empty &&
        book.Rows.Single(r => r.Id == draft.Id).Level == 1 && (await SessionNote.ReadAsync(draft.Folder))?.Document == document &&
        !(await store.ReadIndexAsync()).Parents.ContainsKey(draft.Id), "SaveDraftPrivatelyAfterAccessChange");
    Check(await Refused(() => book.MoveAsync(draft.Id, meetings)) &&
        !(await store.ReadIndexAsync()).Parents.ContainsKey(draft.Id), "StaleDestinationRightsBlockMove");
    Check(await Refused(() => store.ChangeAccessAsync(project, NotebookAccess.Write)) &&
        (await store.ReadIndexAsync()).Project(project.Id)!.Access == NotebookAccess.Read, "StaleSharingDialogCannotGrantWrite");
    await book.ReloadAsync(null, draft.Id);
    await book.MoveAsync(draft.Id, meetings);
    Check(draft.Id == book.Current!.Id && book.Current.IsShared && book.Current.SharingDescription!.Contains("Alleen lezen"),
        "MoveUpdatesVisibleSharingRights");
    var live = book.Current;
    await store.ChangeAccessAsync(live.SharedProject!, NotebookAccess.Write);
    live.Text = "Privé blijven";
    Check(!await live.FlushAsync() && live.Conflict && (await SessionNote.ReadAsync(live.Folder))?.Text == text,
        "ConcurrentGrantDoesNotPublishLocalChanges");
    await live.SaveCopyCommand.ExecuteAsync(null);
    Check(live.SharingDescription!.Contains("Lezen en bewerken") && live.Text == text &&
        book.Rows.Any(r => r.Parent == Guid.Empty && r.Title.EndsWith("(kopie)")), "ConflictReloadsSharingRights");

    // Both windows see a child in a shared project. One withdraws the whole
    // branch while the other still has a same-project move dialog open.
    await book.ReloadAsync(null, draft.Id);
    await reopened.ReloadAsync(null, meetings);
    await reopened.MoveAsync(meetings, Guid.Empty);
    Check(await Refused(() => book.MoveAsync(draft.Id, project.Id)) &&
        (await store.ReadIndexAsync()).Parent(draft.Id) == meetings &&
        (await store.ReadIndexAsync()).SharedProject(draft.Id) is null, "StaleMoveCannotReshareWithdrawnBranch");
    await reopened.MoveAsync(meetings, project.Id);

    await book.ReloadAsync(null, meetings);
    await book.NewAsync(meetings);
    var blocked = book.Current!;
    await File.WriteAllTextAsync(blocked.Folder, "bezet");
    blocked.Title = "Bewaar mij";
    Check(!await blocked.FlushAsync() && blocked.IsDirty && !blocked.Conflict &&
        !(await store.ReadIndexAsync()).Parents.ContainsKey(blocked.Id) &&
        await File.ReadAllTextAsync(blocked.Folder) == "bezet", "FailedCreateRollsBackPlacement");
    File.Delete(blocked.Folder);
    await blocked.RetryCommand.ExecuteAsync(null);
    Check(!blocked.IsDirty && !blocked.HasError && (await store.ReadIndexAsync()).Parent(blocked.Id) == meetings &&
        (await SessionNote.ReadAsync(blocked.Folder))?.Title == "Bewaar mij", "RetryCreateRestoresRequestedParent");
    var meetingNote = (await SessionNote.ReadAsync(meetingFolder))!;
    var separateProject = await store.SaveProjectAsync(null, "Opnames");
    Check(await Refused(() => store.AssignRecordingAsync(meetings, null, project)) &&
        await Refused(() => store.AssignRecordingAsync(blocked.Id, null, separateProject)),
        "RejectStaleProjectRightsAndNonRecordings");
    var localIndex = await store.ReadIndexAsync();
    Check(localIndex.VocabularyProject(meetings, separateProject.Id) == separateProject &&
        localIndex.RecordingProject(meetings) is null && localIndex.VocabularyProject(meetings, null) is null,
        "VocabularyDoesNotGrantRecordingAccess");
    await store.AssignRecordingAsync(meetings, null, separateProject);
    Check((await store.ReadIndexAsync()).VocabularyProject(meetings, project.Id) == separateProject,
        "UseLinkedProjectOnReprocessing");
    try
    {
        await store.DeleteAsync(meetings, meetingNote, _ => throw new IOException("Vergrendeld"));
        throw new InvalidOperationException("Delete unexpectedly succeeded");
    }
    catch (IOException ex) when (ex.Message == "Vergrendeld") { }
    var afterFailure = await store.ReadIndexAsync();
    Check(afterFailure.RecordingProject(meetings) == separateProject &&
        afterFailure.Parent(meetings) == project.Id && afterFailure.Parent(blocked.Id) == meetings &&
        afterFailure.Parent(draft.Id) == meetings && await SessionNote.ReadAsync(meetingFolder) == meetingNote,
        "FailedDeletionRestoresChildrenAndParent");
    await book.NewAsync(blocked.Id);
    var orphanDraft = book.Current!;
    await store.DeletePageAsync(blocked.Id, blocked.LastSaved!);
    orphanDraft.Title = "Zonder bestemming";
    Check(!await orphanDraft.FlushAsync() && orphanDraft.Conflict && !store.HasPage(orphanDraft.Id),
        "DeletedParentRejectsUnplacedDraft");
    await orphanDraft.SaveCopyCommand.ExecuteAsync(null);
    Check(!orphanDraft.IsDirty && book.CurrentParent == Guid.Empty &&
        (await SessionNote.ReadAsync(orphanDraft.Folder))?.Title == "Zonder bestemming", "RecoverDraftAfterParentDeletion");
    await book.ReloadAsync(null, meetings);
    await book.DeleteCurrentAsync(null);
    Check(!store.HasPage(meetings) && (await store.ReadIndexAsync()).Parent(draft.Id) == Guid.Empty &&
        (await store.ReadIndexAsync()).RecordingProject(meetings) == separateProject &&
        await File.ReadAllTextAsync(Path.Combine(meetingFolder, "transcript.json")) == "Alleen transcript",
        "DeleteMeetingPageKeepsTranscriptAndChildren");
    await store.AssignRecordingAsync(meetings, separateProject, null);
    Check((await store.ReadIndexAsync()).RecordingProject(meetings) is null, "DetachRecordingWithoutPage");
    await store.AssignRecordingAsync(meetings, null, separateProject);
    var termsPath = Path.Combine(root, $"woordenboek.{separateProject.Id:N}.json");
    var globalPath = Path.Combine(root, "woordenboek.json");
    await File.WriteAllTextAsync(termsPath, "[]");
    await File.WriteAllTextAsync(globalPath, "[]");
    if (OperatingSystem.IsWindows())
    {
        using var locked = File.Open(termsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            await store.DeleteProjectAsync(separateProject.Id);
            throw new Exception("Deleted a project while its vocabulary was locked.");
        }
        catch (IOException)
        {
            Check((await store.ReadIndexAsync()).RecordingProject(meetings) == separateProject && File.Exists(termsPath),
                "KeepProjectWhenVocabularyCannotBeDeleted");
        }
    }
    await store.DeleteProjectAsync(separateProject.Id);
    Check(!File.Exists(termsPath) && File.Exists(globalPath), "RemoveOnlyDeletedProjectVocabulary");
    Check((await store.ReadIndexAsync()).VocabularyProject(meetings, separateProject.Id) is null &&
        !(await store.ReadIndexAsync()).RecordingProjects.ContainsKey(meetings) &&
        File.Exists(Path.Combine(meetingFolder, "transcript.json")), "DeleteProjectKeepsRecording");

    await book.NewAsync(Guid.Empty);
    var editor = book.Current!;
    editor.ReadEditorAsync = () =>
    {
        editor.UpdateDocument(text, markdown, document);
        return Task.CompletedTask;
    };
    Check(await editor.FlushAsync() && (await SessionNote.ReadAsync(editor.Folder))?.Document == document,
        "FlushReadsEditorBeforeChangeNotification");
    editor.DocumentChanged();
    editor.ReadEditorAsync = () => throw new IOException("Geen schrijfvlak");
    Check(!await editor.FlushAsync() && editor.IsDirty && editor.HasError &&
        (await SessionNote.ReadAsync(editor.Folder))?.Document == document, "FailedSnapshotKeepsLastRichDocument");
    editor.ReadEditorAsync = () =>
    {
        editor.UpdateDocument("Hersteld", "**Hersteld**", document.Replace("Zes", "Hersteld"));
        return Task.CompletedTask;
    };
    await editor.RetryCommand.ExecuteAsync(null);
    Check(!editor.IsDirty && !editor.HasError && (await SessionNote.ReadAsync(editor.Folder))?.Markdown == "**Hersteld**",
        "RetryAfterEditorReconnect");
    editor.ReadEditorAsync = () => throw new IOException("Schrijfvlak tijdelijk onbereikbaar");
    Check(!await editor.FlushAsync() && editor.HasError && !editor.IsDirty, "SnapshotFailureBeforeNotification");
    editor.ReadEditorAsync = () => Task.CompletedTask;
    await editor.RetryCommand.ExecuteAsync(null);
    Check(!editor.HasError && !editor.IsDirty && (await SessionNote.ReadAsync(editor.Folder))?.Markdown == "**Hersteld**",
        "UnchangedSnapshotClearsReadError");
    // A later keystroke can reach the host before an older snapshot returns.
    var changed = false;
    editor.ReadEditorAsync = () =>
    {
        if (!changed)
        {
            changed = true;
            editor.DocumentChanged();
            editor.UpdateDocument("Eerst", "**Eerst**", document.Replace("Zes", "Eerst"));
        }
        else
            editor.UpdateDocument("Laatste", "**Laatste**", document.Replace("Zes", "Laatste"));
        return Task.CompletedTask;
    };
    Check(await editor.FlushAsync() && !editor.IsDirty &&
        (await SessionNote.ReadAsync(editor.Folder))?.Markdown == "**Laatste**", "NotificationDuringSnapshotKeepsLatestEdit");
    var max = new NotebookIndex();
    var ancestor = max.SetProject(null, new string('a', 120)).Id;
    var id = ancestor;
    for (var depth = 1; depth <= NotebookIndex.MaxDepth; depth++)
    {
        var next = Guid.NewGuid();
        max.Parents[next] = id;
        id = next;
    }
    Check(max.ProjectId(id) == ancestor, "Allow32Levels");
    max.Parents[Guid.NewGuid()] = id;
    Check(await Refused(() => { max.Validate(); return Task.CompletedTask; }), "Reject33rdLevel");
    var indexPath = Path.Combine(root, "notitieprojecten.json");
    foreach (var bad in new[] { "{", "null", "{}", """{"Projects":[],"Parents":null}""" })
    {
        await File.WriteAllTextAsync(indexPath, bad);
        try { await book.SaveProjectAsync(null, "Ongewenst"); throw new InvalidOperationException("Bad catalog accepted"); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException) { }
        if (await File.ReadAllTextAsync(indexPath) != bad)
            throw new InvalidOperationException("Broken catalog overwritten");
    }
    Check(!await book.ReloadAsync(null) && book.HasError && store.HasPage(editor.Id), "CorruptIndexIsNotReplaced");

    // Two conflict copies can legitimately have the same title and parent.
    // Moving a page must still offer two unambiguous destinations.
    var duplicates = new NotebookViewModel(new NotebookStore(Path.Combine(root, "duplicates")));
    await duplicates.SaveProjectAsync(null, "Onderzoek");
    var destination = duplicates.Projects.Single().Id;
    await duplicates.NewAsync(destination);
    var firstCopy = duplicates.Current!.Id;
    duplicates.Current.Title = "Verslag (kopie)";
    await duplicates.NewAsync(destination);
    var secondCopy = duplicates.Current!.Id;
    duplicates.Current.Title = "Verslag (kopie)";
    await duplicates.NewAsync(Guid.Empty);
    var extra = duplicates.Current!.Id;
    duplicates.Current.Title = "Aanvulling";
    await duplicates.Current.FlushAsync();
    var choices = duplicates.Destinations(extra).Where(r => !r.IsProject).ToArray();
    Check(choices.Length == 2 && choices.Select(r => r.Id).ToHashSet().SetEquals([firstCopy, secondCopy]) &&
        choices[0].Path != choices[1].Path &&
        choices.All(r => r.Path.Contains("Onderzoek / Verslag (kopie)") && r.Title == "Verslag (kopie)"),
        "DuplicateDestinationsAreDistinct");
    await duplicates.MoveAsync(extra, choices[1].Id);
    Check(await duplicates.ReloadAsync(null, extra) && duplicates.CurrentParent == choices[1].Id &&
        duplicates.Breadcrumb == "Notities / Onderzoek / Verslag (kopie) / Aanvulling" &&
        duplicates.Rows.Count(r => r.Path == "Onderzoek / Verslag (kopie)") == 2,
        "MoveToIdenticallyNamedPageUsesId");

    var treeStore = new NotebookStore(Path.Combine(root, "drag"));
    var tree = new NotebookViewModel(treeStore);
    var folder = await treeStore.SaveProjectAsync(null, "Gunnewiek");
    async Task<Guid> Page(string title, Guid under, int day)
    {
        var key = Guid.NewGuid();
        await treeStore.SaveAsync(key, new(title, "Inhoud", DateTimeOffset.UnixEpoch.AddDays(day)), null, true, under);
        return key;
    }
    var top = await Page("Overleg", folder.Id, 4);
    var sub = await Page("Naamloze notitie", top, 5);
    var leaf = await Page("Afspraken", sub, 6);
    var middle = await Page("Planning", folder.Id, 3);
    var bottom = await Page("Overig", folder.Id, 2);
    await tree.ReloadAsync(null, leaf);
    var selectedEditor = tree.Current;
    NotebookRow Row(Guid key) => tree.Rows.Single(r => r.Id == key);
    NotebookDrop? Target(Guid page, Guid onto, double y = .5) => tree.BranchForMove(page)?.DropTarget(Row(onto), y);
    Task Drop(Guid page, Guid onto, double y = .5) => tree.MoveAsync(page,
        Target(page, onto, y) ?? throw new InvalidOperationException("Unexpected rejected drop"));
    IEnumerable<Guid> Children(Guid key) => tree.Rows.Where(r => !r.IsProject && r.Parent == key).Select(r => r.Id);
    Check(Target(folder.Id, top) is null && Target(top, top, .2) is null && Target(top, leaf) is null &&
        Target(top, leaf, .9) is null && Target(sub, top) is null, "RejectProjectSelfCycleAndRedundantDrops");
    await Drop(sub, folder.Id);
    Check(Row(sub).Level == 1 && Row(leaf).Level == 2 && tree.Current == selectedEditor &&
        tree.Breadcrumb == "Notities / Gunnewiek / Naamloze notitie / Afspraken", "DropOnProjectRaisesSubtreeAndKeepsEditor");
    await Drop(sub, middle);
    Check(tree.CurrentParent == sub && Row(sub).Parent == middle && Row(leaf).Level == 3,
        "DropInMiddleNestsPageAndItsChildren");
    await Drop(sub, middle, .9);
    Check(Children(folder.Id).SequenceEqual([top, middle, sub, bottom]) && Row(leaf).Parent == sub,
        "DropAfterParentOutdentsOneLevel");
    var stale = new NotebookViewModel(treeStore);
    await stale.ReloadAsync(null, top);
    tree.Search = "Over";
    await Drop(bottom, top, .1);
    Check(tree.Search is null && Children(folder.Id).SequenceEqual([bottom, top, middle, sub]),
        "DropBeforeFilteredSiblingPreservesHiddenPages");
    Check(await Refused(() => stale.MoveAsync(top, new NotebookDrop(folder.Id, middle, true))) &&
        await tree.ReloadAsync(null, leaf) && Children(folder.Id).SequenceEqual([bottom, top, middle, sub]),
        "ConcurrentOrderCannotOverwriteNewerOrder");
    await Drop(top, Guid.Empty);
    await Drop(middle, top, .1);
    Check(await tree.ReloadAsync(null, leaf) && Children(Guid.Empty).SequenceEqual([middle, top]) &&
        Children(folder.Id).SequenceEqual([bottom, sub]), "OrderPersistsAcrossProjectsAndLooseNotes");
    try { await treeStore.DeleteAsync(top, await SessionNote.ReadAsync(treeStore.Folder(top)), _ => throw new IOException("Bezet")); }
    catch (IOException ex) when (ex.Message == "Bezet") { }
    Check(await tree.ReloadAsync(null, leaf) && Children(Guid.Empty).SequenceEqual([middle, top]),
        "FailedDeletionPreservesManualOrder");
    await treeStore.DeletePageAsync(top, (await SessionNote.ReadAsync(treeStore.Folder(top)))!);
    Check(!(await treeStore.ReadIndexAsync()).PageOrder.ContainsKey(top), "DeleteRemovesLoosePageRank");
    tree.Toggle(sub);
    await Drop(middle, sub);
    Check(Row(sub).Expanded && Row(middle).Parent == sub && (await treeStore.ReadIndexAsync()).Rank(middle) == -1,
        "DropOnFoldedPageRevealsTargetAndResetsOldPosition");
    await Drop(middle, leaf, .9);
    Check(await tree.ReloadAsync(null, middle) && Children(sub).SequenceEqual([leaf, middle]),
        "ReorderInsideNestedBranch");
    await tree.NewAsync(sub);
    var pending = tree.Current!;
    await Drop(pending.Id, folder.Id);
    pending.Text = "Mijn notities";
    Check(await pending.FlushAsync() && (await treeStore.ReadIndexAsync()).Parent(pending.Id) == folder.Id,
        "DropUnsavedPageUsesNewParentOnFirstSave");
    var sharedFolder = await treeStore.SaveProjectAsync(null, "Gedeeld");
    var sharedPage = await Page("Agenda", sharedFolder.Id, 1);
    await tree.ReloadAsync(null, leaf);
    await treeStore.ChangeAccessAsync(sharedFolder, NotebookAccess.Read);
    Check(await Refused(() => Drop(sub, sharedPage, .1)) && (await treeStore.ReadIndexAsync()).ProjectId(leaf) == folder.Id,
        "ReorderCannotSilentlyShareSubtreeWhenAccessChanged");
    await tree.ReloadAsync(null, leaf);
    await Drop(sub, sharedPage, .1);
    Check(tree.Current!.IsShared && tree.ProjectOf(leaf)?.Id == sharedFolder.Id &&
        Children(sharedFolder.Id).SequenceEqual([sub, sharedPage]) && Children(sub).SequenceEqual([leaf, middle]),
        "MoveBranchAppliesNewProjectRightsWithoutLosingChildOrder");
    await stale.ReloadAsync(null, leaf);
    await Drop(bottom, sharedPage, .9);
    Check(await Refused(() => stale.MoveAsync(pending.Id, new NotebookDrop(sharedFolder.Id, sharedPage, true))) &&
        (await treeStore.ReadIndexAsync()).ProjectId(pending.Id) == folder.Id,
        "ConcurrentAppendCannotGiveTwoPagesTheSamePosition");

    await tree.ReloadAsync(null, leaf);
    await tree.NewAsync(Guid.Empty);
    var blank = tree.Current!;
    await Drop(blank.Id, pending.Id, .9);
    Check(await tree.ReloadAsync(null, blank.Id) && tree.Current?.Title == "Naamloze notitie" &&
        Children(folder.Id).SequenceEqual([pending.Id, blank.Id]), "ExplicitPositionPersistsBlankPage");

    // Load the deep branch as one fixture, without rewriting the index 31 times.
    var deepIndex = await treeStore.ReadIndexAsync();
    var deep = folder.Id;
    for (var level = 1; level < NotebookIndex.MaxDepth; level++)
    {
        var key = Guid.NewGuid();
        deepIndex.Parents[key] = deep;
        var path = Directory.CreateDirectory(treeStore.Folder(key)).FullName;
        await LocalJson.WriteJsonAsync(Path.Combine(path, SessionNote.FileName),
            new SessionNote($"Niveau {level}", "", DateTimeOffset.UnixEpoch));
        deep = key;
    }
    await LocalJson.WriteJsonAsync(Path.Combine(root, "drag", "notitieprojecten.json"), deepIndex);
    await tree.ReloadAsync(null, deep);
    tree.Toggle(sub);
    Check(Target(sub, deep) is null && Target(sub, deep, .9) is not null &&
        Target(pending.Id, deep) is not null && !tree.Destinations(sub).Any(r => r.Id == deep),
        "DepthLimitIncludesFoldedChildrenInPreviewAndPicker");
}
finally { Directory.Delete(root, true); }
Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");

public sealed record LocalRecording(string Title, DateTimeOffset CreatedAt, TimeSpan Duration, string Status, string Folder)
{
    public bool HasNotes { get; init; }
}
