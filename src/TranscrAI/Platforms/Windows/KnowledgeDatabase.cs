using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace TranscrAI.Services;

// Persistent, disposable cache. Neither project membership nor access rights
// are cached. Every connection starts with an empty set of eligible fragments.
internal sealed class KnowledgeDatabase : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly SqliteCommand _allow;

    internal KnowledgeDatabase(string path, bool create)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Pooling = false,
            Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite
        }.ToString());
        try
        {
            _db.Open();
            using var setup = _db.CreateCommand();
            setup.CommandText = """
                PRAGMA secure_delete = ON;
                CREATE TABLE IF NOT EXISTS chunks (
                    id INTEGER PRIMARY KEY, digest TEXT NOT NULL UNIQUE, embedding BLOB NOT NULL
                );
                CREATE VIRTUAL TABLE IF NOT EXISTS terms USING fts5(body, content='', contentless_delete=1);
                INSERT INTO terms(terms, rank) VALUES('secure-delete', 1);
                CREATE TEMP TABLE scope (digest TEXT PRIMARY KEY) WITHOUT ROWID;
                """;
            setup.ExecuteNonQuery();
            _allow = _db.CreateCommand();
            _allow.CommandText = """
                INSERT OR IGNORE INTO scope VALUES ($digest);
                SELECT EXISTS(SELECT 1 FROM chunks WHERE digest=$digest);
                """;
            _allow.Parameters.Add("$digest", SqliteType.Text);
        }
        catch { _db.Dispose(); throw; }
    }

    internal bool Include(string digest)
    {
        _allow.Parameters[0].Value = digest;
        return (long)_allow.ExecuteScalar()! != 0;
    }

    internal void Insert(string digest, string body, float[] vector)
    {
        // Only the two short writes take the database write lock, never inference.
        using var transaction = _db.BeginTransaction();
        using var cmd = _db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT OR IGNORE INTO chunks(digest, embedding) VALUES ($digest, $embedding);
            INSERT INTO terms(rowid, body) SELECT last_insert_rowid(), $body WHERE changes() = 1;
            """;
        cmd.Parameters.AddWithValue("$digest", digest);
        cmd.Parameters.AddWithValue("$embedding", MemoryMarshal.AsBytes(vector.AsSpan()).ToArray());
        cmd.Parameters.AddWithValue("$body", body);
        cmd.ExecuteNonQuery();
        transaction.Commit();
    }

    // Only after a complete local scan. A filtered MCP query must never evict
    // other projects' data or use cache contents to discover new sources.
    internal void Prune()
    {
        using var transaction = _db.BeginTransaction();
        using var cmd = _db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            DELETE FROM terms WHERE rowid IN (SELECT id FROM chunks WHERE digest NOT IN scope);
            DELETE FROM chunks WHERE digest NOT IN scope;
            """;
        cmd.ExecuteNonQuery();
        transaction.Commit();
    }

    internal string[] Rank(string query, float[]? vector, bool lexical, int limit, CancellationToken token)
    {
        var scores = new Dictionary<string, double>();
        void Merge(string sql, string? expression = null)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$limit", Math.Max(40, limit * 3));
            if (expression is not null)
                cmd.Parameters.AddWithValue("$words", expression);
            using var reader = cmd.ExecuteReader();
            int rank = 0;
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                var key = reader.GetString(0);
                scores[key] = scores.GetValueOrDefault(key) + 1d / (60 + ++rank);
            }
        }

        if (vector is not null)
        {
            // Unit vectors, so a SIMD dot product is exact cosine similarity.
            _db.CreateFunction("similarity", (byte[] bytes) =>
            {
                token.ThrowIfCancellationRequested();
                if (bytes.Length != vector.Length * sizeof(float))
                    throw new InvalidDataException();
                return TensorPrimitives.Dot(vector, MemoryMarshal.Cast<byte, float>(bytes));
            });
            Merge("""
                SELECT digest FROM scope CROSS JOIN chunks USING(digest)
                ORDER BY similarity(embedding) DESC, digest LIMIT $limit
                """);
        }
        if (lexical)
        {
            var words = Regex.Matches(query.ToLowerInvariant(), @"[\p{L}\d]+")
                .Select(m => m.Value).Where(t => t is not ("de" or "het" or "en" or "een" or "van" or "is"
                    or "hoe" or "wat" or "waarom" or "wie" or "welke" or "the" or "and" or "what"))
                .Distinct().Take(32).Select(t => $"\"{t}\"").ToArray();
            if (words.Length > 0)
                Merge("""
                    SELECT chunks.digest FROM terms JOIN chunks ON chunks.id=terms.rowid JOIN scope USING(digest)
                    WHERE terms MATCH $words ORDER BY bm25(terms), chunks.digest LIMIT $limit
                    """, string.Join(" OR ", words));
        }
        token.ThrowIfCancellationRequested();
        return scores.OrderByDescending(s => s.Value).Take(limit).Select(s => s.Key).ToArray();
    }

    public void Dispose()
    {
        _allow.Dispose();
        _db.Dispose();
    }
}
