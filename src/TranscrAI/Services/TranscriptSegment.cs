using System.Text.Json.Serialization;

namespace TranscrAI.Services;

public sealed record TranscriptSegment(TimeSpan Offset, string Source, string Text)
{
    // Older transcripts contain only the three constructor arguments.
    public TimeSpan? End { get; init; }
    public int? Speaker { get; init; }
    public bool Overlap { get; init; }
    public bool MultipleSpeakers { get; init; }
    public bool CheckLanguage { get; init; }
    // A second decoding of the mixed channel. Never included in document input unless accepted.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OverlapSuggestion { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReplacementSuggestion { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Recovered { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginalText { get; init; }

    internal TranscriptSegment Correct(string text) => text == Text ? this : this with
    {
        Text = text,
        OriginalText = text == OriginalText ? null : OriginalText ?? Text
    };

    [JsonIgnore]
    public string Label => $"{Offset:hh\\:mm\\:ss} / {DisplaySource}";

    [JsonIgnore]
    public string DisplaySource => Source +
        (MultipleSpeakers ? " · meerdere sprekers" : Speaker is { } id ? $" · Spreker {id}" : "") +
        (Overlap ? " · overlap" : "") + (CheckLanguage ? " · controleer taal" : "") +
        (Recovered ? " · herkende reactie" : "") + (ReplacementSuggestion is null ? "" : " · alternatief");
}
