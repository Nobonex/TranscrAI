namespace TranscrAI.Services;

// Text stays searchable and compatible with existing sessions. The editor keeps
// its exact document (including blank paragraphs) and a portable Markdown view.
internal sealed record SessionNote(string Title, string Text, DateTimeOffset CreatedAt,
    string? Markdown = null, string? Document = null)
{
    internal const string FileName = "notities.json";

    internal static async Task<SessionNote?> ReadAsync(string folder)
    {
        var path = Path.Combine(folder, FileName);
        var note = await LocalJson.ReadJsonAsync<SessionNote>(path);
        if (note is null && !File.Exists(path))
            return null;
        if (note is not { Text: not null, Title: not null } || note.CreatedAt == default)
            throw new InvalidDataException("Onleesbare notities.");
        return note;
    }

    internal LocalRecording AsRecording(string folder) =>
        new(DisplayTitle(), CreatedAt, TimeSpan.Zero, "Notitie", folder) { HasNotes = true };

    internal string DisplayTitle()
    {
        if (!string.IsNullOrWhiteSpace(Title))
            return Title.Trim();
        var line = Text.AsSpan().TrimStart();
        var end = line.IndexOfAny('\r', '\n');
        if (end >= 0)
            line = line[..end].TrimEnd();
        if (line.IsEmpty)
            return "Naamloze notitie";
        if (line.Length <= 80)
            return line.ToString();
        return string.Concat(line[..(char.IsHighSurrogate(line[79]) ? 79 : 80)], "…");
    }
}
