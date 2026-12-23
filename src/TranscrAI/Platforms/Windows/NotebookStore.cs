using System.Text.Json;
using System.Text.Json.Serialization;

namespace TranscrAI.Services;

internal enum NotebookAccess { Private, Read, Write }
internal sealed record NotebookProject(Guid Id, string Title, NotebookAccess Access = NotebookAccess.Private);
internal sealed class NotebookException(string message) : Exception(message);
internal sealed class NoteConflictException : IOException;

// A recording and its note share a folder ID, but have independent placements.
// Sharing a page must never grant access to the transcript next to it.
internal sealed class NotebookIndex
{
    [JsonRequired] public List<NotebookProject> Projects { get; init; } = [];
    [JsonRequired] public Dictionary<Guid, Guid> Parents { get; init; } = [];
    // Ranks are local to a parent. New and legacy pages sort by date above the arranged pages.
    public Dictionary<Guid, int> PageOrder { get; init; } = [];
    public Dictionary<Guid, Guid> RecordingProjects { get; init; } = [];
    internal const int MaxDepth = 32;

    internal NotebookProject? Project(Guid id) => Projects.Find(p => p.Id == id);
    internal Guid Parent(Guid page) => Parents.GetValueOrDefault(page);
    internal int Rank(Guid page) => PageOrder.GetValueOrDefault(page, -1);
    internal NotebookProject? RecordingProject(Guid recording) => Project(RecordingProjects.GetValueOrDefault(recording));
    internal NotebookProject? VocabularyProject(Guid recording, Guid? selected) =>
        RecordingProject(recording) ?? Project(selected.GetValueOrDefault());

    internal Guid ProjectId(Guid id)
    {
        for (var depth = 0; Parents.TryGetValue(id, out var parent); depth++)
        {
            if (depth >= MaxDepth)
                throw new NotebookException("Deze verplaatsing maakt een lus of meer dan 32 niveaus.");
            id = parent;
        }
        return Project(id)?.Id ?? Guid.Empty;
    }

    internal NotebookProject? SharedProject(Guid id) =>
        Project(ProjectId(id)) is { Access: not NotebookAccess.Private } shared ? shared : null;

    internal void CheckParent(Guid page, Guid parent)
    {
        var depth = 1;
        while (parent != Guid.Empty && Project(parent) is null)
        {
            if (parent == page || ++depth > MaxDepth)
                throw new NotebookException("Deze verplaatsing maakt een lus of meer dan 32 niveaus.");
            parent = Parent(parent);
        }
    }

    internal void Validate()
    {
        if (Projects is null || Parents is null || RecordingProjects is null || PageOrder is null ||
            Projects.Any(p => p is null || p.Id == Guid.Empty || string.IsNullOrWhiteSpace(p.Title) ||
                !Enum.IsDefined(p.Access) || Parents.ContainsKey(p.Id) || PageOrder.ContainsKey(p.Id)) ||
            PageOrder.Any(p => p.Key == Guid.Empty || p.Value < 0) ||
            Projects.Select(p => p.Id).Distinct().Count() != Projects.Count ||
            Parents.ContainsKey(Guid.Empty) || Parents.ContainsValue(Guid.Empty) ||
            RecordingProjects.Any(pair => pair.Key == Guid.Empty || Project(pair.Key) is not null || Project(pair.Value) is null))
            throw new InvalidDataException();
        foreach (var id in Parents.Keys)
            CheckParent(id, Parent(id));
    }

    internal NotebookProject SetProject(Guid? id, string name, NotebookAccess? access = null)
    {
        name = name.Trim();
        if (name.Length is 0 or > 120 || name.Any(char.IsControl))
            throw new NotebookException("Kies een projectnaam van 1 tot 120 tekens.");
        if (Projects.Any(p => p.Id != id && p.Title.Equals(name, StringComparison.OrdinalIgnoreCase)) ||
            name.Equals("Losse notities", StringComparison.OrdinalIgnoreCase))
            throw new NotebookException("Deze projectnaam is al in gebruik.");
        var old = id.HasValue ? Project(id.Value) ?? throw new NotebookException("Project niet gevonden.") : null;
        var project = new NotebookProject(id ?? Guid.NewGuid(), name, access ?? old?.Access ?? NotebookAccess.Private);
        if (old is null)
            Projects.Add(project);
        else
            Projects[Projects.IndexOf(old)] = project;
        return project;
    }

    internal void Remove(Guid id)
    {
        if (Projects.RemoveAll(p => p.Id == id) != 0)
            foreach (var recording in RecordingProjects.Where(pair => pair.Value == id).Select(pair => pair.Key).ToArray())
                RecordingProjects.Remove(recording);
        // Keep descendants together. Direct children become loose notes.
        Parents.Remove(id);
        PageOrder.Remove(id);
        foreach (var child in Parents.Where(pair => pair.Value == id).Select(pair => pair.Key).ToArray())
        {
            Parents.Remove(child);
            PageOrder.Remove(child);
        }
    }
}

internal sealed partial class NotebookStore(string appData)
{
    internal string AppData => appData;
    private readonly string _indexPath = Path.Combine(appData, "notitieprojecten.json");
    private readonly string _pages = Path.Combine(appData, "Opnames");
    internal string Folder(Guid page) => Path.Combine(_pages, page.ToString("N"));

    internal static NotebookStore ForFolder(string folder) =>
        new(Directory.GetParent(folder)!.Parent!.FullName);

    internal static Guid Id(string folder) => Guid.ParseExact(Path.GetFileName(folder), "N");

    // Both the window and every stdio server process take the same short lock.
    // Approval checks, revision checks and the following writes are one operation.
    internal async Task<T> ExclusiveAsync<T>(Func<Task<T>> operation)
    {
        Directory.CreateDirectory(appData);
        var path = Path.Combine(appData, "notities.lock");
        for (var attempt = 0; ; attempt++)
        {
            Microsoft.Win32.SafeHandles.SafeFileHandle handle;
            try { handle = File.OpenHandle(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 80)
            {
                await Task.Delay(25);
                continue;
            }
            using (handle)
                return await operation();
        }
    }

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    private static bool Exists(string path)
    {
        try
        {
            if (IsLink(path))
                throw new InvalidDataException("Een koppeling kan niet als notitiebestand worden gebruikt.");
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    internal bool HasPage(Guid page) =>
        page != Guid.Empty && Exists(_pages) && Exists(Folder(page)) && Exists(Path.Combine(Folder(page), SessionNote.FileName));

    private bool HasTranscript(Guid id) =>
        id != Guid.Empty && Exists(_pages) && Exists(Folder(id)) && Exists(Path.Combine(Folder(id), "transcript.json"));

    internal Task AssignRecordingAsync(Guid recording, NotebookProject? expected, NotebookProject? destination) =>
        ExclusiveAsync(async () =>
        {
            var index = await ReadIndexAsync();
            if (index.RecordingProject(recording) != expected ||
                (destination is not null && index.Project(destination.Id) != destination))
                throw new NotebookException("Het project is gewijzigd. Kies het project opnieuw.");
            if (destination is null)
                index.RecordingProjects.Remove(recording);
            else
            {
                if (!HasTranscript(recording) && (recording == Guid.Empty || !Exists(_pages) || !Exists(Folder(recording)) ||
                    !new DirectoryInfo(Folder(recording)).EnumerateFiles("*.wav").Any(file => !IsLink(file.FullName) && file.Length > 0)))
                    throw new NotebookException("De opname bestaat niet meer. Open Sessies opnieuw.");
                index.RecordingProjects[recording] = destination.Id;
            }
            await WriteIndexAsync(index);
            return true;
        });

    // A stale index entry alone cannot make an orphan part of a shared project.
    internal bool HasPageAndParents(NotebookIndex index, Guid page)
    {
        while (page != Guid.Empty && index.Project(page) is null)
        {
            if (!HasPage(page))
                return false;
            page = index.Parent(page);
        }
        return true;
    }

    internal IEnumerable<Guid> SessionIds()
    {
        if (!Exists(_pages))
            yield break;
        foreach (var folder in new DirectoryInfo(_pages).EnumerateDirectories())
        {
            if (Guid.TryParseExact(folder.Name, "N", out var id) && id != Guid.Empty && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                yield return id;
        }
    }

    internal IEnumerable<Guid> PageIds() => SessionIds().Where(id =>
    {
        var path = Path.Combine(Folder(id), SessionNote.FileName);
        return File.Exists(path) && !IsLink(path);
    });

    internal async Task<NotebookIndex> ReadIndexAsync()
    {
        if (!Exists(_indexPath))
            return new();
        var index = await LocalJson.ReadJsonAsync<NotebookIndex>(_indexPath) ?? throw new InvalidDataException();
        index.Validate();
        return index;
    }

    private Task WriteIndexAsync(NotebookIndex index)
    {
        index.Validate();
        return LocalJson.WriteJsonAsync(_indexPath, index);
    }

    internal Task<NotebookProject> SaveProjectAsync(Guid? id, string title, NotebookAccess? access = null) =>
        ExclusiveAsync(async () =>
        {
            var index = await ReadIndexAsync();
            var project = index.SetProject(id, title, access);
            await WriteIndexAsync(index);
            return project;
        });

    internal Task ChangeAccessAsync(NotebookProject project, NotebookAccess access) => ExclusiveAsync(async () =>
    {
        var index = await ReadIndexAsync();
        if (index.Project(project.Id) != project)
            throw new NotebookException("Dit project is gewijzigd. Vernieuw de lijst en probeer opnieuw.");
        index.SetProject(project.Id, project.Title, access);
        await WriteIndexAsync(index);
        return true;
    });

    internal Task DeleteProjectAsync(Guid id) => ExclusiveAsync(async () =>
    {
        var index = await ReadIndexAsync();
        if (index.Project(id) is null)
            throw new NotebookException("Project niet gevonden.");
        var terms = Path.Combine(AppData, $"woordenboek.{id:N}.json");
        var original = Exists(terms) ? await ReadIndexAsync() : null;
        index.Remove(id);
        await WriteIndexAsync(index);
        if (original is not null)
        {
            try { File.Delete(terms); }
            catch (Exception ex) when (IsStorageError(ex))
            {
                await WriteIndexAsync(original);
                throw;
            }
        }
        return true;
    });

    // Call inside ExclusiveAsync, including for the first save of a new child.
    internal async Task PlaceAsync(NotebookIndex index, Guid page, Guid parent,
        IReadOnlyList<(Guid Id, int PreviousRank)>? order = null)
    {
        if (order is not null)
        {
            // Check both directions: another window can append a page without
            // changing any of the ranks we saw when the drag began.
            var expected = order.Select(item => item.Id).ToHashSet();
            if (order.Any(item => index.Rank(item.Id) != item.PreviousRank ||
                    (item.Id != page && (index.Parent(item.Id) != parent || !HasPage(item.Id)))) ||
                index.PageOrder.Keys.Any(id => index.Parent(id) == parent && !expected.Contains(id) && HasPage(id)))
                throw new NotebookException("De volgorde is gewijzigd. Vernieuw de lijst en probeer opnieuw.");
        }
        if (index.Parent(page) != parent)
            index.PageOrder.Remove(page);
        if (parent == Guid.Empty)
            index.Parents.Remove(page);
        else
        {
            index.CheckParent(page, parent);
            if (!HasPageAndParents(index, parent))
                throw new NotebookException("De bovenliggende pagina of het project bestaat niet meer.");
            index.Parents[page] = parent;
        }
        if (order is not null)
            for (var i = 0; i < order.Count; i++)
                index.PageOrder[order[i].Id] = i;
        await WriteIndexAsync(index);
    }

    internal async Task CreateAsync(NotebookIndex index, Guid page, Guid parent, SessionNote note)
    {
        var folder = Folder(page);
        if (page == Guid.Empty || index.Project(page) is not null || HasPage(page))
            throw new NoteConflictException();
        // A crash between these atomic replacements can leave an unused ID.
        // Remove a stale placement before retrying a draft as a loose page.
        var placed = parent != Guid.Empty || index.Parents.ContainsKey(page);
        if (placed)
            await PlaceAsync(index, page, parent);
        try
        {
            Directory.CreateDirectory(folder);
            await LocalJson.WriteJsonAsync(Path.Combine(folder, SessionNote.FileName), note);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            if (placed)
            {
                index.Parents.Remove(page);
                await WriteIndexAsync(index);
            }
            throw;
        }
    }

    internal Task MoveAsync(Guid page, Guid parent, Guid expectedParent,
        NotebookProject? source, NotebookProject? destination,
        IReadOnlyList<(Guid Id, int PreviousRank)>? order = null) => ExclusiveAsync(async () =>
    {
        var index = await ReadIndexAsync();
        // A move within a shared project needs no sharing prompt. If another
        // window withdrew an ancestor in the meantime, that consent no longer applies.
        var currentParent = index.Parent(page);
        var currentSource = HasPageAndParents(index, currentParent) ? index.Project(index.ProjectId(currentParent)) : null;
        if (!HasPage(page) || currentParent != expectedParent ||
            currentSource != source || index.Project(index.ProjectId(parent)) != destination)
            throw new NotebookException("De pagina is gewijzigd. Vernieuw de lijst en probeer opnieuw.");
        await PlaceAsync(index, page, parent, order);
        return true;
    });

    internal Task SaveAsync(Guid page, SessionNote note, SessionNote? previous, bool createFolder, Guid parent,
        NotebookProject? sharedProject = null) =>
        ExclusiveAsync(async () =>
        {
            // A second app window can move the page (or a draft's parent) into
            // a shared project while this window is still editing a private note.
            var index = await ReadIndexAsync();
            var shared = index.SharedProject(createFolder ? parent : page);
            if (shared is not null && (shared.Id != sharedProject?.Id || shared.Access > sharedProject.Access))
            {
                if (createFolder)
                    throw new NotebookException("De MCP-toegang van de bestemming is gewijzigd.");
                throw new NoteConflictException();
            }
            if (createFolder)
            {
                await CreateAsync(index, page, parent, note);
                return true;
            }
            var folder = Folder(page);
            var current = HasPage(page) ? await SessionNote.ReadAsync(folder) : null;
            if (previous != current || !HasPageAndParents(index, index.Parent(page)))
                throw new NoteConflictException();
            await LocalJson.WriteJsonAsync(Path.Combine(folder, SessionNote.FileName), note);
            return true;
        });

    internal Task DeleteAsync(Guid page, SessionNote? previous, Action<string> delete, bool keepRecording = false) => ExclusiveAsync(async () =>
    {
        if (HasPage(page) ? previous is null || await SessionNote.ReadAsync(Folder(page)) != previous : previous is not null)
            throw new NoteConflictException();
        var index = await ReadIndexAsync();
        var affected = index.Parents.Where(p => p.Key == page || p.Value == page).ToArray();
        var ranks = index.PageOrder.Where(p => p.Key == page || index.Parent(p.Key) == page).ToArray();
        var project = index.RecordingProjects.GetValueOrDefault(page);
        var unlink = !keepRecording && index.RecordingProjects.Remove(page);
        if (affected.Length != 0 || ranks.Length != 0 || unlink)
        {
            index.Remove(page);
            await WriteIndexAsync(index);
        }
        try { delete(Folder(page)); }
        catch (Exception ex) when (IsStorageError(ex))
        {
            // If deletion failed before removing the page, keep its hierarchy.
            var restorePage = (affected.Length != 0 || ranks.Length != 0) && HasPage(page);
            if (restorePage || unlink)
            {
                if (restorePage)
                {
                    foreach (var (child, parent) in affected)
                        index.Parents[child] = parent;
                    foreach (var (id, rank) in ranks)
                        index.PageOrder[id] = rank;
                }
                if (unlink)
                    index.RecordingProjects[page] = project;
                await WriteIndexAsync(index);
            }
            throw;
        }
        return true;
    });

    internal Task DeletePageAsync(Guid page, SessionNote previous) => DeleteAsync(page, previous, folder =>
    {
        File.Delete(Path.Combine(folder, SessionNote.FileName));
        // Leave recording data, drafts and files placed here by the user alone.
        try { Directory.Delete(folder, recursive: false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }, keepRecording: true);

    internal static bool IsStorageError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException;
}
