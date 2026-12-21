using CommunityToolkit.Mvvm.ComponentModel;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

internal sealed record NotebookDrop(Guid Parent, Guid? Sibling = null, bool After = false);

internal sealed class NotebookBranch(Guid id, Guid parent, int height, HashSet<Guid> pages)
{
    internal Guid Id => id;

    internal NotebookDrop? DropTarget(NotebookRow target, double relativeY = .5)
    {
        if (pages.Contains(target.Id) || relativeY is < 0 or > 1)
            return null;
        // The middle nests the branch; the edges insert it at the target's level.
        var beside = !target.IsProject && relativeY is < .25 or > .75;
        var parentLevel = beside ? target.Level - 1 : target.Level;
        if (parentLevel + height > NotebookIndex.MaxDepth || (!beside && target.Id == parent))
            return null;
        return beside ? new(target.Parent, target.Id, relativeY > .75) : new(target.Id);
    }
}

public sealed record NotebookRow(Guid Id, Guid Parent, string Title, string Path, int Level, bool IsProject,
    bool IsCurrent, bool Expanded, bool HasChildren, bool HasRecording, bool Shared)
{
    public bool CanManage => IsProject && Id != Guid.Empty;
    public string Chevron => Expanded ? "\uE70D" : "\uE76C";
    public string Icon => IsProject ? (Shared ? "\uE8C8" : "\uE8B7") : (HasRecording ? "\uE720" : "\uE8A5");
    public string ToggleLabel => (Expanded ? "Inklappen: " : "Uitklappen: ") + Title;
    public string AddLabel => (IsProject ? "Pagina toevoegen aan " : "Subpagina toevoegen aan ") + Title;
    public double Indent => 12 * Math.Min(Level, 6);
    public override string ToString() => Path;
}

public sealed partial class NotebookViewModel : ObservableObject
{
    private sealed record PageSummary(Guid Id, string Title, string Text, DateTimeOffset CreatedAt, bool HasRecording);
    private readonly NotebookStore _store;
    private NotebookIndex _index = new();
    private Dictionary<Guid, PageSummary> _pages = [];
    private readonly HashSet<Guid> _folded = [];
    private readonly HashSet<Guid> _searchFolded = [];
    private Guid? _lastPage;

    internal NotebookViewModel(NotebookStore store) => _store = store;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPage), nameof(IsEmpty), nameof(HasRecording), nameof(Breadcrumb))]
    public partial SessionNotesViewModel? Current { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoResults), nameof(Breadcrumb))]
    public partial IReadOnlyList<NotebookRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string? Search { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }

    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool HasPage => Current is not null;
    public bool IsEmpty => !HasPage;
    public bool NoResults => Rows.Count == 0 && !string.IsNullOrWhiteSpace(Search);
    public bool HasRecording => Current is { } note && _pages.GetValueOrDefault(note.Id)?.HasRecording == true;
    public string Breadcrumb => Current is not { } note ? "Notities" : $"Notities / {PathFor(note.Id)}";
    internal IReadOnlyList<NotebookProject> Projects => _index.Projects;
    internal Guid CurrentParent => Current is { } note ? ParentOf(note.Id) : Guid.Empty;
    internal IEnumerable<NotebookRow> Destinations(Guid page)
    {
        if (BranchForMove(page) is not { } branch)
            yield break;
        var choices = BuildRows(null, expandAll: true)
            .Where(row => branch.DropTarget(row) is not null)
            .OrderByDescending(row => row.IsProject).ToArray();
        // Distinguish identically named siblings in outline order, only in
        // the picker. Reserve existing names before numbering any duplicates.
        var names = choices.Select(row => row.Path).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var counts = new Dictionary<string, int>(names.Comparer);
        foreach (var row in choices)
        {
            if (counts.TryAdd(row.Path, 1))
            {
                yield return row;
                continue;
            }
            string label;
            do { label = $"{row.Path} · {++counts[row.Path]}"; } while (!names.Add(label));
            yield return row with { Path = label };
        }
    }

    private bool IsBelow(Guid id, Guid ancestor)
    {
        while (id != Guid.Empty)
        {
            if (id == ancestor)
                return true;
            id = ParentOf(id);
        }
        return false;
    }

    internal NotebookProject? ProjectOf(Guid id)
    {
        while (id != Guid.Empty)
        {
            if (_index.Project(id) is { } project)
                return project;
            id = ParentOf(id);
        }
        return null;
    }

    private Guid ParentOf(Guid id)
    {
        var parent = Current is { IsNewNote: true } draft && id == draft.Id ? draft.DraftParent : _index.Parent(id);
        return _pages.ContainsKey(parent) || _index.Project(parent) is not null ? parent : Guid.Empty;
    }

    private string PathFor(Guid id)
    {
        var names = new Stack<string>();
        while (id != Guid.Empty && _index.Project(id) is null)
        {
            if (_pages.TryGetValue(id, out var page))
                names.Push(page.Title);
            id = ParentOf(id);
        }
        names.Push(_index.Project(id)?.Title ?? "Losse notities");
        return string.Join(" / ", names);
    }

    partial void OnSearchChanged(string? value)
    {
        _searchFolded.Clear();
        RefreshRows();
    }

    private void RefreshRows() => Rows = BuildRows(Search?.Trim(), expandAll: false).ToArray();

    private IEnumerable<PageSummary> OrderedPages() => _pages.Values
        .OrderBy(p => _index.Rank(p.Id)).ThenByDescending(p => p.CreatedAt).ThenBy(p => p.Id);

    private IEnumerable<NotebookRow> BuildRows(string? query, bool expandAll)
    {
        var filter = !string.IsNullOrEmpty(query);
        var children = OrderedPages().ToLookup(p => ParentOf(p.Id));
        var hits = new HashSet<Guid>();
        bool Match(string value) => value.Contains(query!, StringComparison.CurrentCultureIgnoreCase);
        if (filter)
        {
            foreach (var page in _pages.Values.Where(p => Match(p.Title) || Match(p.Text)))
            {
                var id = page.Id;
                while (hits.Add(id) && id != Guid.Empty && _index.Project(id) is null)
                    id = ParentOf(id);
            }
        }

        IEnumerable<NotebookRow> Branch(Guid id, string name, int depth, bool recording, bool showAll)
        {
            if (!showAll && !hits.Contains(id))
                yield break;
            var expanded = expandAll || !(filter ? _searchFolded : _folded).Contains(id);
            var hasChildren = showAll ? children.Contains(id) : children[id].Any(p => hits.Contains(p.Id));
            yield return new(id, ParentOf(id), name, PathFor(id), depth, depth == 0,
                id == Current?.Id, expanded, hasChildren, recording,
                _index.Project(id) is { Access: not NotebookAccess.Private });
            if (expanded)
                foreach (var child in children[id])
                    foreach (var row in Branch(child.Id, child.Title, depth + 1, child.HasRecording, showAll))
                        yield return row;
        }

        foreach (var project in _index.Projects.OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)
                     .Append(new NotebookProject(Guid.Empty, "Losse notities")))
            foreach (var row in Branch(project.Id, project.Title, 0, false, !filter || Match(project.Title)))
                yield return row;
    }

    internal void Toggle(Guid id)
    {
        var folded = string.IsNullOrWhiteSpace(Search) ? _folded : _searchFolded;
        if (!folded.Remove(id))
            folded.Add(id);
        RefreshRows();
    }

    private void Reveal(Guid id)
    {
        while (id != Guid.Empty)
        {
            id = ParentOf(id);
            (string.IsNullOrWhiteSpace(Search) ? _folded : _searchFolded).Remove(id);
        }
        RefreshRows();
    }

    internal async Task<bool> ReloadAsync(string? activeFolder, Guid? selected = null, bool openPage = true)
    {
        if (Current is { } current && !await current.FlushAsync())
            return false;
        try
        {
            var index = await _store.ReadIndexAsync();
            var pages = await Task.Run(async () =>
            {
                var entries = new Dictionary<Guid, PageSummary>();
                foreach (var id in _store.PageIds())
                {
                    var folder = _store.Folder(id);
                    if (string.Equals(folder, activeFolder, StringComparison.OrdinalIgnoreCase))
                        continue;
                    try
                    {
                        if (await SessionNote.ReadAsync(folder) is not { } note)
                            continue;
                        var recorded = File.Exists(Path.Combine(folder, "transcript.json")) ||
                            new DirectoryInfo(folder).EnumerateFiles("*.wav").Any(file => file.Length > 0);
                        entries[id] = new(id, note.DisplayTitle(), note.Text, note.CreatedAt, recorded);
                    }
                    catch (Exception ex) when (NotebookStore.IsStorageError(ex))
                    {
                        entries[id] = new(id, "Onleesbare notitie", "", DateTimeOffset.MinValue, false);
                    }
                }
                return entries;
            });
            _index = index;
            _pages = pages;
            Error = null;
            if (!openPage)
                return true;
            if (selected is { } requested && !_pages.ContainsKey(requested))
            {
                Current = null;
                _lastPage = null;
                Error = "Deze pagina is niet meer beschikbaar. Kies een andere pagina.";
                RefreshRows();
                return true;
            }
            var target = selected ?? Current?.Id ?? _lastPage;
            if (target is null || !_pages.ContainsKey(target.Value))
                target = _pages.Values.MaxBy(p => p.CreatedAt)?.Id;
            if (target.HasValue)
                await OpenAsync(target.Value);
            else
            {
                Current = null;
                RefreshRows();
            }
            return true;
        }
        catch (Exception ex) when (NotebookStore.IsStorageError(ex) || ex is NotebookException)
        {
            Error = "Projecten niet geladen. Controleer de notitiebestanden en vernieuw de lijst.";
            return false;
        }
    }

    internal async Task OpenAsync(Guid id)
    {
        if (!_pages.TryGetValue(id, out var page) || (Current is { } previous && !await previous.FlushAsync()))
            return;
        if (id == Current?.Id && Current.IsNewNote)
            return;
        var note = new SessionNotesViewModel(_store.Folder(id), page.CreatedAt, standalone: true);
        await note.LoadAsync();
        Error = null;
        Current = note;
        _lastPage = id;
        if (note.LastSaved is { } snapshot)
            UpdateSummary(note, snapshot);
        Reveal(id);
    }

    internal async Task NewAsync(Guid parent)
    {
        if (Current is { } note)
        {
            if (!await note.FlushAsync())
                return;
            if (note.IsNewNote && parent == note.Id)
            {
                note.Title = "Naamloze notitie";
                if (!await note.FlushAsync())
                    return;
            }
        }
        if (parent != Guid.Empty && !_pages.ContainsKey(parent) && _index.Project(parent) is null)
            throw new NotebookException("De gekozen pagina bestaat niet meer. Vernieuw de lijst.");
        Search = null;
        Error = null;
        var draft = new SessionNotesViewModel(_store.Folder(Guid.NewGuid()), DateTimeOffset.Now,
            standalone: true, newFolder: true, parent: parent) { SharedProject = _index.SharedProject(parent) };
        _index.CheckParent(draft.Id, parent);
        Current = draft;
        UpdateSummary(draft, draft.Snapshot);
        Reveal(draft.Id);
    }

    partial void OnCurrentChanging(SessionNotesViewModel? oldValue, SessionNotesViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.Saved -= OnSaved;
            oldValue.CopySaved -= OnCopySaved;
            oldValue.Reloaded -= OnReloaded;
            if (oldValue.IsNewNote)
                _pages.Remove(oldValue.Id);
        }
        if (newValue is not null)
        {
            newValue.Saved += OnSaved;
            newValue.CopySaved += OnCopySaved;
            newValue.Reloaded += OnReloaded;
        }
    }

    private void OnReloaded()
    {
        if (Current?.LastSaved is { } saved)
            OnSaved(Current, saved);
    }

    private void OnCopySaved(Guid id, SessionNote copy)
    {
        _pages[id] = new(id, copy.DisplayTitle(), copy.Text, copy.CreatedAt, false);
        Search = null;
        Reveal(id);
    }

    private void OnSaved(SessionNotesViewModel note, SessionNote snapshot)
    {
        _lastPage = note.Id;
        if (note.DraftParent != Guid.Empty && !_index.Parents.ContainsKey(note.Id))
            _index.Parents[note.Id] = note.DraftParent;
        note.DraftParent = Guid.Empty;
        var oldTitle = _pages.GetValueOrDefault(note.Id)?.Title;
        UpdateSummary(note, snapshot);
        if (oldTitle != _pages[note.Id].Title || !string.IsNullOrWhiteSpace(Search) ||
            Rows.FirstOrDefault(row => row.Id == note.Id)?.Parent != ParentOf(note.Id))
            RefreshRows();
    }

    private void UpdateSummary(SessionNotesViewModel note, SessionNote snapshot)
    {
        var recorded = _pages.GetValueOrDefault(note.Id)?.HasRecording == true;
        _pages[note.Id] = new(note.Id, snapshot.DisplayTitle(), snapshot.Text, snapshot.CreatedAt, recorded);
    }

    internal async Task SaveProjectAsync(Guid? id, string title)
    {
        var saved = await _store.SaveProjectAsync(id, title);
        _index = await _store.ReadIndexAsync();
        if (Current?.SharedProject?.Id == saved.Id)
            Current.SharedProject = saved;
        _folded.Remove(saved.Id);
        Search = null;
        RefreshRows();
    }

    internal async Task DeleteProjectAsync(Guid id)
    {
        await _store.DeleteProjectAsync(id);
        _index = await _store.ReadIndexAsync();
        if (Current is { IsNewNote: true } draft && draft.DraftParent == id)
            draft.DraftParent = Guid.Empty;
        if (Current?.SharedProject?.Id == id)
            Current.SharedProject = null;
        Reveal(Current?.Id ?? Guid.Empty);
    }

    internal NotebookBranch? BranchForMove(Guid id)
    {
        if (!_pages.ContainsKey(id))
            return null;
        // Include hidden descendants once at drag start, not on each pointer move.
        var children = _pages.Keys.ToLookup(ParentOf);
        var pages = new HashSet<Guid>();
        int Height(Guid page)
        {
            pages.Add(page);
            return 1 + children[page].Select(Height).DefaultIfEmpty().Max();
        }
        return new(id, ParentOf(id), Height(id), pages);
    }

    internal Task MoveAsync(Guid id, Guid parent) => MoveAsync(id, new NotebookDrop(parent));

    internal async Task MoveAsync(Guid id, NotebookDrop drop)
    {
        var parent = drop.Parent;
        // A blank, unsaved page needs an identity on disk before it can have
        // children or take a persistent position among siblings.
        if (Current is { IsNewNote: true } blank && (blank.Id == parent || blank.Id == drop.Sibling ||
            (blank.Id == id && drop.Sibling.HasValue)))
        {
            blank.Title = blank.Snapshot.DisplayTitle();
            if (!await blank.FlushAsync())
                return;
        }
        if (Current is { IsNewNote: true } draft && draft.Id == id)
        {
            _index.CheckParent(id, parent);
            draft.DraftParent = parent;
        }
        else
        {
            (Guid Id, int PreviousRank)[]? order = null;
            if (drop.Sibling is { } sibling)
            {
                // Include filtered and collapsed siblings, not just the visible rows.
                var ids = OrderedPages().Where(p => p.Id != id && ParentOf(p.Id) == parent &&
                    !(Current is { IsNewNote: true } pending && p.Id == pending.Id)).Select(p => p.Id).ToList();
                var position = ids.IndexOf(sibling);
                if (position < 0)
                    throw new NotebookException("De bestemming is gewijzigd. Vernieuw de lijst en probeer opnieuw.");
                ids.Insert(position + (drop.After ? 1 : 0), id);
                order = ids.Select(page => (page, _index.Rank(page))).ToArray();
            }
            await _store.MoveAsync(id, parent, _index.Parent(id), ProjectOf(id), ProjectOf(parent), order);
            _index = await _store.ReadIndexAsync();
        }
        if (Current is { } current && IsBelow(current.Id, id))
            current.SharedProject = _index.SharedProject(parent);
        Search = null;
        Reveal(id);
    }

    internal async Task DeleteCurrentAsync(string? activeFolder)
    {
        if (Current is not { Unreadable: false } note || !await note.FlushAsync())
            return;
        var parent = ParentOf(note.Id);
        if (note.LastSaved is { } saved)
            await _store.DeletePageAsync(note.Id, saved);
        Current = null;
        _lastPage = null;
        await ReloadAsync(activeFolder, _pages.ContainsKey(parent) ? parent : null);
    }

    internal void Close() => Current = null;
}
