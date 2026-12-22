namespace TranscrAI.Services;

// Persist references only. Deleting a recording also makes its queued data
// unavailable; a later edit must not be sent under an earlier authorization.
internal sealed class TransferOutbox(string path, string root)
{
    internal sealed record Item(Guid Session, Guid Revision, bool Audio, string Fingerprint);
    private readonly SemaphoreSlim _changes = new(1);

    internal async Task<Item[]> ReadAsync() => await LocalJson.ReadJsonAsync<Item[]>(path) ?? [];

    private async Task ChangeAsync(Func<Item[], Item[]> change)
    {
        await _changes.WaitAsync();
        try { await LocalJson.WriteJsonAsync(path, change(await ReadAsync())); }
        finally { _changes.Release(); }
    }

    internal Task QueueAsync(params Item[] selected)
    {
        var sessions = selected.Select(i => i.Session).ToHashSet();
        return ChangeAsync(items => [.. items.Where(old => !sessions.Contains(old.Session)), .. selected]);
    }

    // Both an acknowledgement and a failed validation concern the exact request
    // we read. A newer revision or a changed audio choice may already be queued.
    internal Task RemoveAsync(Item sent) => ChangeAsync(items => items.Where(old => old != sent).ToArray());

    internal async Task ClearAsync()
    {
        await _changes.WaitAsync();
        try { File.Delete(path); }
        finally { _changes.Release(); }
    }

    internal async Task<bool> DeliverAsync(Item item, TransferLink link, CancellationToken token)
    {
        if (link.Fingerprint != item.Fingerprint)
            throw new UnauthorizedAccessException();
        // The user may have changed the audio choice while Android was finding Wi-Fi.
        if (!(await ReadAsync()).Contains(item))
            return false;
        var folder = Path.Combine(root, item.Session.ToString("N"));
        var document = await LocalJson.ReadJsonAsync<TranscriptDocument>(Path.Combine(folder, "transcript.json"));
        if (document is null || item.Revision != document.Revision)
            throw new InvalidDataException("Sessie gewijzigd of verwijderd.");
        await link.SendAsync(folder, item.Revision, item.Audio, token);
        await RemoveAsync(item);
        return true;
    }
}
