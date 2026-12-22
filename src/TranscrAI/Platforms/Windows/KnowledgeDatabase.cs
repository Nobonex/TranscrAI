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

    internal E5Model Model { get; }

    internal static E5Model ReadModel(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Pooling = false, Mode = SqliteOpenMode.ReadOnly, DefaultTimeout = 1
        }.ToString());
        db.Open();
        return ReadModel(db);
    }

    private static E5Model ReadModel(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        var version = (long)cmd.ExecuteScalar()!;
        if (version == E5Model.Base.IndexVersion) return E5Model.Base;
        if (version == E5Model.Small.IndexVersion) return E5Model.Small;
        throw new InvalidDataException("Onbekende kennisbankversie.");
    }

    internal KnowledgeDatabase(string path, bool create, E5Model? newModel = null)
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
            if (newModel is not null)
            {
                setup.CommandText = $"PRAGMA user_version = {newModel.IndexVersion}";
                setup.ExecuteNonQuery();
            }
            Model = ReadModel(_db);
            // An older, still-running MCP process may have Base in memory.
            // Keep its INSERT OR IGNORE from adding Base vectors to a Small index.
            var sizeCheck = newModel is null ? "" : $"CHECK(length(embedding) = {newModel.Dimensions * sizeof(float)})";
            setup.CommandText = $"""
                PRAGMA secure_delete = ON;
                PRAGMA temp_store = MEMORY;
                CREATE TABLE IF NOT EXISTS chunks (
                    id INTEGER PRIMARY KEY, digest TEXT NOT NULL UNIQUE, tokens INTEGER NOT NULL, embedding BLOB NOT NULL {sizeCheck}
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

    internal void Insert(string digest, string body, int tokens, float[] vector)
    {
        // Only the two short writes take the database write lock, never inference.
        using var transaction = _db.BeginTransaction();
        using var cmd = _db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO chunks(digest, tokens, embedding) VALUES ($digest, $tokens, $embedding) ON CONFLICT(digest) DO NOTHING;
            INSERT INTO terms(rowid, body) SELECT last_insert_rowid(), $body WHERE changes() = 1;
            """;
        cmd.Parameters.AddWithValue("$digest", digest);
        cmd.Parameters.AddWithValue("$tokens", tokens);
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

    // Let FTS5 normalize query words with the same tokenizer as the persisted
    // index. Its built-in bm25() uses global statistics even after a scope join.
    private void PrepareKeywords(string words)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = """
            CREATE VIRTUAL TABLE IF NOT EXISTS temp.query_text USING fts5(body);
            INSERT OR REPLACE INTO query_text(rowid, body) VALUES(1, $words);
            CREATE VIRTUAL TABLE IF NOT EXISTS temp.keywords USING fts5vocab(temp, query_text, row);
            CREATE VIRTUAL TABLE IF NOT EXISTS temp.occurrences USING fts5vocab(main, terms, instance);
            """;
        cmd.Parameters.AddWithValue("$words", words);
        cmd.ExecuteNonQuery();
        _db.CreateFunction("bm25_term", (long tf, long df, long documents, long length, double average) =>
        {
            // BM25 with SQLite's k1 and b, using cached E5 token counts for length.
            var idf = Math.Max(1e-6, Math.Log((documents - df + 0.5) / (df + 0.5)));
            return idf * tf * 2.2 / (tf + 1.2 * (0.25 + 0.75 * length / average));
        }, isDeterministic: true);
    }

    // The window counts matching documents per term after grouping occurrences
    // in the allowed scope. Only then exclude hits larger than the total budget.
    private const string KeywordScores = """
        WITH corpus AS (
            SELECT count(*) AS documents, avg(max(1, tokens)) AS average
            FROM scope CROSS JOIN chunks USING(digest)
        ), hits AS (
            SELECT digest, tokens, count(*) AS tf, count(*) OVER (PARTITION BY o.term) AS df
            FROM keywords k CROSS JOIN occurrences o ON o.term = k.term
            JOIN chunks ON chunks.id = o.doc JOIN scope USING(digest)
            GROUP BY o.term, o.doc
        )
        SELECT digest, tokens, sum(bm25_term(tf, df, documents, max(1, tokens), average)) AS score
        FROM hits CROSS JOIN corpus WHERE tokens <= $budget GROUP BY digest
        """;

    private const string SemanticScores = """
        SELECT digest, tokens, similarity(embedding) AS score
        FROM scope CROSS JOIN chunks USING(digest) WHERE tokens <= $budget
        """;

    // Fuse complete rankings in SQLite. A fixed shortlist can run out of
    // candidates while a later match still fits the remaining text budget.
    private const string HybridScores = $"""
        WITH semantic AS ({SemanticScores}), lexical AS ({KeywordScores}), ranks AS (
            SELECT digest, tokens, row_number() OVER (ORDER BY score DESC, digest) AS position FROM semantic
            UNION ALL
            SELECT digest, tokens, row_number() OVER (ORDER BY score DESC, digest) AS position FROM lexical
        )
        SELECT digest, tokens, sum(1.0 / (60 + position)) AS score FROM ranks GROUP BY digest
        """;

    internal string[] Rank(string query, float[]? vector, bool lexical, int limit, int maxTokens, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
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
        }
        if (lexical)
        {
            var words = Regex.Matches(query.ToLowerInvariant(), @"[\p{L}\d]+")
                .Select(m => m.Value).Where(t => t is not ("de" or "het" or "en" or "een" or "van" or "is"
                    or "hoe" or "wat" or "waarom" or "wie" or "welke" or "the" or "and" or "what"))
                .Distinct().Take(32).ToArray();
            lexical = words.Length > 0;
            if (lexical)
                PrepareKeywords(string.Join(' ', words));
        }
        if (!lexical && vector is null)
            return [];

        // Budget before the final permission check, so a warm keyword lookup
        // never has to start E5 merely to count the returned text.
        var remaining = maxTokens > 0 ? maxTokens : int.MaxValue;
        using var cmd = _db.CreateCommand();
        var scores = vector is null ? KeywordScores : lexical ? HybridScores : SemanticScores;
        cmd.CommandText = scores + " ORDER BY score DESC, digest";
        cmd.Parameters.AddWithValue("$budget", remaining);
        using var reader = cmd.ExecuteReader();
        var selected = new List<string>();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            var tokens = reader.GetInt32(1);
            if (tokens > remaining)
                continue;
            remaining -= tokens;
            selected.Add(reader.GetString(0));
            if (selected.Count == limit || remaining == 0)
                break;
        }
        token.ThrowIfCancellationRequested();
        return selected.ToArray();
    }

    public void Dispose()
    {
        _allow.Dispose();
        _db.Dispose();
    }
}
