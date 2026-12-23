namespace TranscrAI.Services;

public sealed class TranscriptAnalysis(LocalSpeechModel models, LocalTranscription speech)
{
    internal Task<TranscriptSegment[]> LabelAsync(TranscriptSegment[] sorted, IReadOnlyList<TranscriptTrack> tracks,
        SpeechModelOption speechModel, string language, CancellationToken token) => Task.Run(async () =>
    {
        foreach (var option in SpeakerDiarization.Models)
            if (!await models.CheckAsync(option, token))
                throw new InvalidOperationException("Download de modellen voor sprekerlabels opnieuw.");

        var result = sorted.ToArray();
        var speakerBase = 0;
        foreach (var group in tracks.GroupBy(t => t.Source))
        {
            var turns = new List<SpeakerTurn>();
            var continuity = OperatingSystem.IsWindows() ? new SpeakerContinuity() : null;
            var sourceBase = speakerBase;
            foreach (var track in group.OrderBy(t => t.Offset))
            {
                var previous = continuity is null ? speakerBase : sourceBase;
                foreach (var turn in SpeakerDiarization.AnalyzeTrack(track.File, models, token, continuity, group.Count() > 1))
                {
                    var id = previous + turn.Speaker;
                    turns.Add(new SpeakerTurn(track.Offset + turn.Start, track.Offset + turn.End, id));
                    speakerBase = Math.Max(speakerBase, id);
                }
            }
            var interruptions = TranscriptSpeakers.Annotate(result, group.Key, turns.OrderBy(t => t.Start).ToArray());
            foreach (var (index, onset) in interruptions)
            {
                token.ThrowIfCancellationRequested();
                var segment = result[index];
                var track = group.Where(t => t.Offset <= onset).MaxBy(t => t.Offset);
                if (track is null || segment.End is not { } end)
                    continue;
                // Include the end of the interrupted phrase, but stop before the next passage.
                end += TimeSpan.FromMilliseconds(550);
                for (var j = index + 1; j < result.Length && result[j].Offset < end; j++)
                    if (result[j].Source == group.Key)
                        end = result[j].Offset;

                try
                {
                    var text = await speech.ReadOverlapAsync(speechModel, language, track,
                        onset - TimeSpan.FromMilliseconds(200), end, token);
                    if (TranscriptSpeakers.AddsWords(segment.Text, text) &&
                        (language != "nl" || !DutchTranscript.LooksEnglish(text)))
                        result[index] = segment with { OverlapSuggestion = text };
                }
                catch (Exception ex) when (IsUnavailable(ex))
                {
                    // This optional pass must not invalidate previously recognized words or labels.
                }
            }
        }
        token.ThrowIfCancellationRequested();
        return result;
    }, token);

    internal static bool IsUnavailable(Exception ex) => ex is IOException or InvalidOperationException or
        UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or TypeInitializationException or
        BadImageFormatException or OutOfMemoryException or ArgumentException or FormatException or InvalidDataException or
        NotSupportedException or OverflowException;
}
