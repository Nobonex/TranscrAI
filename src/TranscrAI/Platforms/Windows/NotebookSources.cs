namespace TranscrAI.Services;

// Read the saved text without opening a recording, audio device or speech model.
internal sealed record SavedTranscript(string Title, TranscriptSegment[] Segments)
{
    internal DateTimeOffset? CreatedAt { get; init; }
}

internal sealed partial class NotebookStore
{
    private sealed record RecordingDate(DateTimeOffset CreatedAt);

    internal async Task<SavedTranscript?> ReadTranscriptAsync(Guid id)
    {
        if (!HasTranscript(id))
            return null;
        var transcript = await LocalJson.ReadJsonAsync<SavedTranscript>(Path.Combine(Folder(id), "transcript.json"));
        if (transcript?.Segments is null || string.IsNullOrWhiteSpace(transcript.Title) ||
            transcript.Segments.Any(s => s?.Text is null))
            return null;

        // A recovered transcript can outlive a missing or damaged manifest.
        var path = Path.Combine(Folder(id), "opname.json");
        try
        {
            if (Exists(path) && await LocalJson.ReadJsonAsync<RecordingDate>(path) is { } date && date.CreatedAt != default)
                return transcript with { CreatedAt = date.CreatedAt };
        }
        catch (Exception ex) when (IsStorageError(ex)) { }
        return transcript;
    }
}
