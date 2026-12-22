using Microsoft.Data.Sqlite;
using Microsoft.ML.OnnxRuntime;

namespace TranscrAI.Services;

internal sealed record KnowledgeStatus(bool Enabled, int Indexed, int Total, int Skipped);

// The Windows app creates the cache after an explicit download. A stdio server
// can only open an existing cache and never needs the UI or a network client.
internal sealed class KnowledgeBase(NotebookStore store, Func<E5Model, CancellationToken, IEmbedding> load)
{
    private string Database => Path.Combine(store.AppData, "knowledge.db");
    private string Journal => Database + "-journal";
    private string Staging => Database + ".next";
    internal bool Enabled => File.Exists(Database);
    internal bool HasFiles => Enabled || File.Exists(Journal) || File.Exists(Staging) || File.Exists(Staging + "-journal");
    internal E5Model? ActiveModel => Enabled ? KnowledgeDatabase.ReadModel(Database) : null;

    internal static bool IsUnavailable(Exception ex) =>
        NotebookStore.IsStorageError(ex) || ex is SqliteException or OnnxRuntimeException or DllNotFoundException
        or BadImageFormatException or EntryPointNotFoundException or TypeInitializationException or InvalidOperationException
        or NotSupportedException or ArgumentException or OutOfMemoryException;

    internal void Remove()
    {
        File.Delete(Database);
        File.Delete(Journal);
        DeleteStaging();
    }

    // Cover installation through cleanup, including the model files. Queries
    // and ordinary incremental updates do not need this lock.
    internal FileStream LockInstallation()
    {
        Directory.CreateDirectory(store.AppData);
        return new(Database + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    private void DeleteStaging()
    {
        File.Delete(Staging);
        File.Delete(Staging + "-journal");
    }

    // Keep serving the old database until the entire replacement is ready.
    // On Windows an open SQLite connection prevents replacement during a query.
    internal async Task<KnowledgeStatus> RebuildAsync(E5Model profile, IProgress<string>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        DeleteStaging();
        try
        {
            KnowledgeStatus status;
            using (var db = new KnowledgeDatabase(Staging, create: true, profile))
            using (var encoder = load(profile, token))
                status = (await ScanAsync(db, new(SharedOnly: false), new Lazy<IEmbedding>(encoder), progress, token)).Status;
            token.ThrowIfCancellationRequested();
            if (!Enabled) File.Delete(Journal);
            else if (File.Exists(Journal))
                throw new IOException("De kennisbank is in gebruik.");
            File.Move(Staging, Database, overwrite: true);
            return status;
        }
        finally { DeleteStaging(); }
    }

    private sealed class Scan
    {
        internal readonly Dictionary<string, KnowledgeSource> Eligible = new();
        internal int Indexed;
        internal int Skipped;
        internal KnowledgeStatus Status => new(true, Indexed, Eligible.Count, Skipped);
    }

    private async Task<Scan> ScanAsync(KnowledgeDatabase db, KnowledgeScope scope, Lazy<IEmbedding>? model,
        IProgress<string>? progress, CancellationToken token)
    {
        var index = await store.ReadIndexAsync();
        var scan = new Scan();
        foreach (var source in scope.Sources(store, index))
        {
            token.ThrowIfCancellationRequested();
            IEnumerable<KnowledgeChunk> chunks;
            try { chunks = await source.ReadAsync(store, index); }
            catch (Exception ex) when (NotebookStore.IsStorageError(ex))
            {
                scan.Skipped++;
                continue;
            }

            foreach (var chunk in chunks)
            {
                token.ThrowIfCancellationRequested();
                var key = chunk.Digest;
                if (!scan.Eligible.TryAdd(key, source))
                    continue;
                if (!db.Include(key))
                {
                    if (model is null)
                        continue;
                    if (scan.Indexed % 10 == 0)
                        progress?.Report($"Indexeren… {scan.Indexed:N0} fragmenten");
                    var vector = model.Value.Encode(chunk.Body, query: false);
                    db.Insert(key, chunk.Body, model.Value.CountTokens(chunk.Text), vector);
                }
                scan.Indexed++;
            }
        }
        token.ThrowIfCancellationRequested();
        return scan;
    }

    internal async Task<KnowledgeStatus> StatusAsync(KnowledgeScope scope, CancellationToken token)
    {
        if (!Enabled)
            return new(false, 0, 0, 0);
        using var db = new KnowledgeDatabase(Database, create: false);
        return (await ScanAsync(db, scope, null, null, token)).Status;
    }

    internal async Task<KnowledgeStatus> RefreshAsync(bool create, IProgress<string>? progress, CancellationToken token)
    {
        using var db = new KnowledgeDatabase(Database, create);
        var model = new Lazy<IEmbedding>(() => load(db.Model, token));
        try
        {
            var scan = await ScanAsync(db, new(SharedOnly: false), model, progress, token);
            db.Prune();
            return scan.Status;
        }
        finally { if (model.IsValueCreated) model.Value.Dispose(); }
    }

    internal async Task<KnowledgeChunk[]> SearchAsync(string query, KnowledgeScope scope, int limit,
        string mode, int maxTokens, CancellationToken token)
    {
        using var db = new KnowledgeDatabase(Database, create: false);
        var model = new Lazy<IEmbedding>(() => load(db.Model, token));
        try
        {
            var scan = await ScanAsync(db, scope, model, null, token);
            if (scan.Eligible.Count == 0)
                return [];
            var vector = mode == "keyword" ? null : model.Value.Encode(query, query: true);
            var keys = db.Rank(query, vector, mode != "semantic", limit, maxTokens, token);

            // Never serve cached text. Recheck permissions AND contents after
            // potentially slow inference, under the same lock as MCP edits.
            return await store.ExclusiveAsync(async () =>
            {
                var current = await store.ReadIndexAsync();
                var allowed = scope.Sources(store, current).ToHashSet();
                var live = new Dictionary<string, KnowledgeChunk>();
                foreach (var group in keys.GroupBy(key => scan.Eligible[key]))
                {
                    token.ThrowIfCancellationRequested();
                    if (!allowed.Contains(group.Key))
                        continue;
                    var wanted = group.ToHashSet();
                    foreach (var chunk in await group.Key.ReadAsync(store, current))
                        if (wanted.Remove(chunk.Digest))
                            live.Add(chunk.Digest, chunk);
                }
                return keys.Where(live.ContainsKey).Select(key => live[key]).ToArray();
            });
        }
        finally { if (model.IsValueCreated) model.Value.Dispose(); }
    }
}
