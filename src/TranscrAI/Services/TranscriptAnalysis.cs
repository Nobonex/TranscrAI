namespace TranscrAI.Services;

public sealed class TranscriptAnalysis(LocalSpeechModel models)
{
    internal Task<TranscriptSegment[]> LabelAsync(TranscriptSegment[] sorted, IReadOnlyList<TranscriptTrack> tracks,
        CancellationToken token) => Task.Run(async () =>
    {
        foreach (var option in SpeakerDiarization.Models)
            if (!await models.CheckAsync(option, token))
                throw new InvalidOperationException("Download de modellen voor sprekerlabels opnieuw.");

        var result = sorted.ToArray();
        var speakerBase = 0;
        foreach (var group in tracks.GroupBy(t => t.Source))
        {
            var turns = new List<SpeakerTurn>();
            foreach (var track in group.OrderBy(t => t.Offset))
            {
                var previous = speakerBase;
                foreach (var turn in SpeakerDiarization.AnalyzeTrack(track.File, models, token))
                {
                    var id = previous + turn.Speaker;
                    turns.Add(new SpeakerTurn(track.Offset + turn.Start, track.Offset + turn.End, id));
                    speakerBase = Math.Max(speakerBase, id);
                }
            }
            TranscriptSpeakers.Annotate(result, group.Key, turns.OrderBy(t => t.Start).ToArray());
        }
        token.ThrowIfCancellationRequested();
        return result;
    }, token);

    internal static bool IsUnavailable(Exception ex) => ex is IOException or InvalidOperationException or
        UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or TypeInitializationException or
        BadImageFormatException or OutOfMemoryException or ArgumentException or FormatException or InvalidDataException or
        NotSupportedException or OverflowException;
}
