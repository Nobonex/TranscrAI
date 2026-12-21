using System.Security.Cryptography;
using System.Text;

namespace TranscrAI.Services;

internal sealed record KnowledgeScope(Guid? ProjectId = null, bool Notes = true, bool Recordings = true,
    bool SharedOnly = true, string? ActiveFolder = null)
{
    internal IEnumerable<KnowledgeSource> Sources(NotebookStore store, NotebookIndex index)
    {
        if (ProjectId is { } project && (index.Project(project) is not { } found ||
            (SharedOnly && found.Access == NotebookAccess.Private)))
            throw new NotebookException("Project not shared or unavailable.");

        var ids = SharedOnly ? index.Parents.Keys.Union(index.RecordingProjects.Keys) : store.SessionIds();
        foreach (var id in ids)
        {
            if (string.Equals(store.Folder(id), ActiveFolder, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Notes && Select(index.Project(index.ProjectId(id))))
                yield return new(id, true, index.Project(index.ProjectId(id))?.Id);
            if (Recordings && Select(index.RecordingProject(id)))
                yield return new(id, false, index.RecordingProject(id)?.Id);
        }

        bool Select(NotebookProject? project) =>
            (!SharedOnly || project is { Access: not NotebookAccess.Private }) &&
            (!ProjectId.HasValue || ProjectId == project?.Id);
    }
}

internal sealed record KnowledgeSource(Guid Id, bool Note, Guid? ProjectId)
{
    internal async Task<IEnumerable<KnowledgeChunk>> ReadAsync(NotebookStore store, NotebookIndex index)
    {
        if (Note)
        {
            if (!store.HasPage(Id) || (ProjectId.HasValue && !store.HasPageAndParents(index, Id)) ||
                await SessionNote.ReadAsync(store.Folder(Id)) is not { } note)
                return [];
            var text = note.Markdown ?? note.Text;
            var title = note.DisplayTitle();
            return KnowledgeChunk.Fragments(string.IsNullOrWhiteSpace(text) ? title : text)
                .Select(part => new KnowledgeChunk(this, title, note.CreatedAt, null, null, null, part));
        }

        if (await store.ReadTranscriptAsync(Id) is not { } transcript)
            return [];
        return transcript.Segments.SelectMany((segment, i) => KnowledgeChunk.Fragments(segment.Text)
            .Select(part => new KnowledgeChunk(this, transcript.Title, transcript.CreatedAt, i,
                segment.Offset, segment.DisplaySource, part)));
    }
}

internal sealed record KnowledgeChunk(KnowledgeSource Source, string Title, DateTimeOffset? CreatedAt,
    int? Passage, TimeSpan? Timestamp, string? Speaker, string Text)
{
    internal string Body => $"{Title}\n{Speaker}\n{Text}";

    // Include the source kind: a recording and its note can share an ID but
    // have independent permissions. Moving a page doesn't require re-encoding.
    internal string Digest => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"e5-base-v1/{Source.Id:N}/{Source.Note}/{Body}")));

    internal static IEnumerable<string> Fragments(string text)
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
}
