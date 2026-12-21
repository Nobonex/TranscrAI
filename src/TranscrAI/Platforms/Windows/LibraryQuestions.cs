namespace TranscrAI.Services;

internal sealed record LibraryScope(bool Notes = true, bool Recordings = true, Guid? ProjectId = null);

// Keep a bounded set of candidates, not an in-memory copy of every transcript.
// The model can retry a smaller token budget without scanning the files again.
internal sealed class LibraryQuestions(string question, IReadOnlyList<RecordingAnswer> history)
{
    private sealed record Candidate(RecordingSourceLink Source, string Line, int Score, DateTimeOffset Date, int Order);
    private readonly string[] _terms = RecordingQuestions.Terms(question);
    private readonly PriorityQueue<Candidate, (int Score, DateTimeOffset Date, int Order)> _best = new();
    private readonly PriorityQueue<Candidate, (int Score, DateTimeOffset Date, int Order)> _perDocument = new();
    private int _total;
    private bool _skipped;

    internal bool HasContent => _total > 0;

    internal async Task SearchAsync(NotebookStore store, LibraryScope scope, string? activeFolder, CancellationToken token)
    {
        var index = await store.ReadIndexAsync();
        if (scope.ProjectId is { } project && index.Project(project) is null)
            throw new NotebookException("Dit project bestaat niet meer. Kies andere bronnen.");

        foreach (var id in store.SessionIds())
        {
            token.ThrowIfCancellationRequested();
            var folder = store.Folder(id);
            if (string.Equals(folder, activeFolder, StringComparison.OrdinalIgnoreCase))
                continue;
            if (scope.Notes && (scope.ProjectId is null || index.ProjectId(id) == scope.ProjectId))
            {
                try
                {
                    if (store.HasPage(id) && await SessionNote.ReadAsync(folder) is { } note)
                    {
                        var parent = store.HasPageAndParents(index, index.Parent(id)) ? index.Project(index.ProjectId(id)) : null;
                        if (scope.ProjectId is null || parent?.Id == scope.ProjectId)
                            AddDocument(id, note.DisplayTitle(), note.CreatedAt, parent, note.Markdown ?? note.Text, null, token);
                    }
                }
                catch (Exception ex) when (NotebookStore.IsStorageError(ex)) { _skipped = true; }
            }
            var assigned = index.RecordingProject(id);
            if (scope.Recordings && (scope.ProjectId is null || assigned?.Id == scope.ProjectId))
            {
                try
                {
                    if (await store.ReadTranscriptAsync(id) is { } transcript)
                        AddDocument(id, transcript.Title, transcript.CreatedAt, assigned, null, transcript.Segments, token);
                }
                catch (Exception ex) when (NotebookStore.IsStorageError(ex)) { _skipped = true; }
            }
        }
    }

    private void AddDocument(Guid id, string title, DateTimeOffset? date, NotebookProject? project,
        string? note, TranscriptSegment[]? segments, CancellationToken token)
    {
        var displayTitle = RecordingQuestions.Limit(title, 80);
        var heading = $"{(note is null ? "Opname" : "Notitie")} «{displayTitle}»";
        if (date.HasValue)
            heading += $" {date.Value.ToLocalTime():yyyy-MM-dd HH:mm}";
        if (project is not null)
            heading += $" (project: {project.Title})";
        var previous = history.LastOrDefault()?.Sources.Where(s => s.FolderId == id).ToArray() ?? [];
        Candidate? best = null;
        void Add(string text, int? passage, TimeSpan offset, string label)
        {
            foreach (var part in Fragments(text))
            {
                token.ThrowIfCancellationRequested();
                var line = $"{heading}{label}: {part}";
                var score = 2 * _terms.Count(term => line.Contains(term, StringComparison.OrdinalIgnoreCase));
                var source = new RecordingSourceLink(0, offset, part) { FolderId = id, Title = displayTitle, Passage = passage };
                if (previous.Any(source.SameFragment))
                    score++;
                var candidate = new Candidate(source, line, score, date ?? DateTimeOffset.MinValue, _total++);
                Keep(_best, candidate);
                if (best is null || score > best.Score)
                    best = candidate;
            }
        }
        if (note is not null)
            Add(string.IsNullOrWhiteSpace(note) ? title : note, null, default, "");
        else
        {
            var passage = 0;
            foreach (var segment in segments!)
            {
                if (!string.IsNullOrWhiteSpace(segment.Text))
                    Add(segment.Text, ++passage, segment.Offset,
                        $" {segment.Offset:hh\\:mm\\:ss} {RecordingQuestions.Limit(segment.DisplaySource, 80)}");
            }
        }
        if (best is not null)
            Keep(_perDocument, best);
    }

    private static IEnumerable<string> Fragments(string text)
    {
        const int size = 560;
        for (var start = 0; start < text.Length;)
        {
            var length = Math.Min(size, text.Length - start);
            if (start + length < text.Length)
            {
                var boundary = text.AsSpan(start, length).LastIndexOfAny(' ', '\n', '\t');
                if (boundary > size / 2)
                    length = boundary + 1;
                else if (char.IsHighSurrogate(text[start + length - 1]))
                    length--;
            }
            var part = text.Substring(start, length).Trim();
            if (part.Length > 0)
                yield return part;
            start += length;
        }
    }

    private static void Keep(PriorityQueue<Candidate, (int, DateTimeOffset, int)> queue, Candidate item)
    {
        queue.Enqueue(item, (item.Score, item.Date, -item.Order));
        if (queue.Count > 512)
            queue.Dequeue();
    }

    internal RecordingQuestions Prepare(int budget)
    {
        var ranked = _best.UnorderedItems.OrderByDescending(item => item.Priority).Select(item => item.Element);
        var distinct = _perDocument.UnorderedItems.OrderByDescending(item => item.Priority).Select(item => item.Element);
        // Take the strongest hit from different documents before filling up
        // with more passages from the same conversation.
        var candidates = distinct.Where(c => c.Score > 0).Take(12).Concat(ranked.Where(c => c.Score > 0))
            .Concat(distinct).Concat(ranked).DistinctBy(c => c.Order);
        var selected = new List<(RecordingSourceLink Source, string Line)>();
        foreach (var item in candidates)
        {
            var number = selected.Count + 1;
            var line = $"[{number}] {item.Line}";
            if (line.Length + 2 > budget)
                continue;
            selected.Add((item.Source with { Number = number }, line));
            budget -= line.Length + 2;
        }
        return RecordingQuestions.Build(question, history, selected, _skipped || selected.Count < _total, library: true);
    }
}
