using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TranscrAI.Services;

public sealed record VocabularyEntry(string Word, string? HeardAs = null)
{
    internal const int Limit = 96;

    internal static VocabularyEntry Create(string? word, string? heardAs)
    {
        static string Clean(string? input)
        {
            var value = input?.Trim() ?? "";
            if (value.Length is 0 or > Limit || !value.Any(char.IsLetterOrDigit) ||
                value.Any(char.IsControl) || value.Contains("<|") || value.Contains("|>"))
                throw new ArgumentException($"Gebruik een woord of naam van maximaal {Limit} tekens op één regel.");
            return Regex.Replace(value.Normalize(), @"\s+", " ");
        }

        var spelling = Clean(word);
        var variant = string.IsNullOrWhiteSpace(heardAs) ? null : Clean(heardAs);
        return new(spelling, spelling.Equals(variant, StringComparison.OrdinalIgnoreCase) ? null : variant);
    }
}

// Immutable per decoding pass: a dictionary edit can finish while audio is being processed.
internal sealed class Vocabulary
{
    internal static readonly Vocabulary Empty = new([]);
    private readonly Dictionary<string, string> _spellings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Regex? _terms;
    internal IReadOnlyList<VocabularyEntry> Entries { get; }
    internal string? WhisperPrompt { get; }

    internal Vocabulary(VocabularyEntry[] entries)
    {
        Entries = Array.AsReadOnly(entries);
        if (entries.Length == 0)
            return;

        var variants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (!variants.Add(entry.HeardAs ?? entry.Word))
                throw new ArgumentException("Deze schrijfwijze of herkenning staat al in het woordenboek.");
            Add(entry.Word, entry.Word);
            if (entry.HeardAs is not null)
                Add(entry.HeardAs, entry.Word);
        }

        // Match literal, whole terms once. Longer phrases win; a replacement cannot trigger another rule.
        const string boundary = @"[\p{L}\p{M}\p{N}_]";
        var alternatives = _spellings.Keys.OrderByDescending(key => key.Length)
            .Select(key => Regex.Escape(key).Replace(@"\ ", @"[ \t]+"));
        _terms = new Regex($@"(?<!{boundary})(?:{string.Join('|', alternatives)})(?!{boundary})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));

        // The newest spellings have priority. Leave room in Whisper's short token context.
        var prompt = new List<string>();
        var remaining = 180;
        foreach (var word in entries.Select(entry => entry.Word).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var cost = Encoding.UTF8.GetByteCount(word) + 2;
            if (cost > remaining)
                continue;
            prompt.Add(word);
            remaining -= cost;
            if (prompt.Count == 12)
                break;
        }
        WhisperPrompt = prompt.Count == 0 ? null : string.Join(", ", prompt);
    }

    private void Add(string key, string spelling)
    {
        if (!_spellings.TryAdd(key, spelling) && _spellings[key] != spelling)
            throw new ArgumentException($"‘{key}’ is al gekoppeld aan ‘{_spellings[key]}’. Bewerk die regel.");
    }

    internal string Apply(string text)
    {
        if (_terms is null)
            return text;
        try
        {
            var normalized = text.Normalize();
            var result = _terms.Replace(normalized, match =>
                _spellings.GetValueOrDefault(Regex.Replace(match.Value, @"[ \t]+", " "), match.Value));
            return result == normalized ? text : result;
        }
        catch (RegexMatchTimeoutException) { return text; }
    }

    internal IEnumerable<string> Matches(string text) =>
        _terms is null ? [] : _terms.Matches(text).Select(match => match.Value);

    // Project-specific meanings and Whisper hints take precedence. Drop a
    // conflicting global alias instead of chaining it through a project term.
    internal Vocabulary WithProject(Vocabulary project)
    {
        if (project.Entries.Count == 0)
            return this;
        if (Entries.Count == 0)
            return project;
        var terms = project._spellings;
        return new Vocabulary([.. project.Entries, .. Entries.Where(entry =>
            !terms.ContainsKey(entry.HeardAs ?? entry.Word) &&
            (!terms.TryGetValue(entry.Word, out var spelling) || spelling == entry.Word))]);
    }

    internal bool LooksLikeEcho(string text)
    {
        if (WhisperPrompt is null)
            return false;
        var value = text.Trim().TrimEnd('.', '!', '?', ',');
        return value.Length > 0 && (WhisperPrompt.Equals(value, StringComparison.OrdinalIgnoreCase) ||
            (value.Contains(',') && WhisperPrompt.Contains(value, StringComparison.OrdinalIgnoreCase)) ||
            (WhisperPrompt.Contains(',') && value.EndsWith(WhisperPrompt, StringComparison.OrdinalIgnoreCase)));
    }
}

public sealed class PersonalDictionary(string path)
{
    private readonly SemaphoreSlim _changes = new(1, 1);
    private volatile Vocabulary _current = Vocabulary.Empty;
    internal Vocabulary Current => _current;

    // Keep scoped words out of the global file, also when opening an older build.
    internal PersonalDictionary ForProject(Guid id) => id == Guid.Empty
        ? throw new ArgumentException("Kies een geldig project.")
        : new PersonalDictionary(Path.ChangeExtension(path, $"{id:N}.json"));

    internal async Task<Vocabulary> ForRecordingAsync(Guid? project)
    {
        if (project is null)
            return Current;
        var local = ForProject(project.Value);
        await local.LoadAsync();
        return Current.WithProject(local.Current);
    }

    internal async Task LoadAsync()
    {
        await _changes.WaitAsync();
        try { _current = new Vocabulary(await ReadAsync()); }
        finally { _changes.Release(); }
    }

    internal async Task UpdateAsync(VocabularyEntry? previous, VocabularyEntry? replacement)
    {
        await _changes.WaitAsync();
        try
        {
            var entries = (await ReadAsync()).ToList();
            if (previous is not null && !entries.Remove(previous))
                throw new InvalidOperationException("Dit woord is gewijzigd. Vernieuw het woordenboek.");
            if (replacement is not null)
                entries.Insert(0, VocabularyEntry.Create(replacement.Word, replacement.HeardAs));
            var next = new Vocabulary(entries.ToArray());
            await LocalJson.WriteJsonAsync(path, next.Entries);
            _current = next;
        }
        finally { _changes.Release(); }
    }

    private async Task<VocabularyEntry[]> ReadAsync()
    {
        var rows = await LocalJson.ReadJsonAsync<VocabularyEntry[]>(path);
        if (rows is null)
            return File.Exists(path) ? throw new JsonException() : [];
        return rows.Select(entry => VocabularyEntry.Create(entry?.Word, entry?.HeardAs)).ToArray();
    }
}
