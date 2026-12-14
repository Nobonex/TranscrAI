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

    [JsonIgnore]
    public string DisplaySource => Source +
        (MultipleSpeakers ? " · meerdere sprekers" : Speaker is { } id ? $" · Spreker {id}" : "") +
        (Overlap ? " · overlap" : "") + (CheckLanguage ? " · controleer taal" : "");
}
