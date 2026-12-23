namespace TranscrAI.Services;

public sealed class TranscriptAnalysis(LocalSpeechModel models, LocalTranscription speech)
{
    internal Task<TranscriptSegment[]> LabelAsync(TranscriptSegment[] sorted, IReadOnlyList<TranscriptTrack> tracks,
        SpeechModelOption speechModel, string language, CancellationToken token, Vocabulary? words = null) => Task.Run(async () =>
    {
        foreach (var option in SpeakerDiarization.Models)
            if (!await models.CheckAsync(option, token))
                throw new InvalidOperationException("Download de modellen voor sprekerlabels opnieuw.");

        var conversation = OperatingSystem.IsWindows();
        var vocabulary = words ?? speech.CurrentVocabulary;
        var reviewer = speechModel;
        // Only use a second model after live recognition has finished. The engine
        // unloads the first model before opening another one, including on CPU.
        if (conversation && speechModel != SpeechModelCatalog.ParakeetUltra)
        {
            try
            {
                if (await models.CheckAsync(SpeechModelCatalog.ParakeetUltra, token))
                    reviewer = SpeechModelCatalog.ParakeetUltra;
            }
            catch (Exception ex) when (IsUnavailable(ex)) { /* Keep the selected model. */ }
        }
        var reviewed = new List<TranscriptSegment>();
        var speakerBase = 0;
        foreach (var group in tracks.GroupBy(t => t.Source))
        {
            var turns = new List<SpeakerTurn>();
            var continuity = conversation ? new SpeakerContinuity() : null;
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
            var ordered = turns.OrderBy(t => t.Start).ToArray();
            var result = sorted.Where(s => s.Source == group.Key).Select(s => s with { Overlap = false }).ToArray();
            async Task<string> RecognizeAsync(TimeSpan start, TimeSpan end)
            {
                token.ThrowIfCancellationRequested();
                var middle = start + (end - start) / 2;
                var track = group.Where(t => t.Offset <= middle).MaxBy(t => t.Offset);
                if (track is null)
                    return "";
                try
                {
                    return await speech.ReadOverlapAsync(reviewer, "auto", track, start, end, token, vocabulary);
                }
                catch (Exception ex) when (IsUnavailable(ex))
                {
                    if (reviewer == speechModel)
                        return "";
                    reviewer = speechModel;
                    return await RecognizeAsync(start, end);
                }
            }
            if (conversation)
                result = await new ConversationReview(vocabulary, RecognizeAsync).ReviewAsync(group.Key, result, ordered, token);
            var interruptions = TranscriptSpeakers.Annotate(result, group.Key, ordered);
            foreach (var (index, onset) in interruptions)
            {
                token.ThrowIfCancellationRequested();
                var segment = result[index];
                var track = group.Where(t => t.Offset <= onset).MaxBy(t => t.Offset);
                if (track is null || segment.End is not { } end)
                    continue;
                // Isolate a short interruption instead of decoding the rest of the meeting turn.
                if (conversation)
                {
                    var replyEnd = ordered.FirstOrDefault(t => t.Start == onset).End;
                    if (replyEnd > onset && replyEnd < end)
                        end = replyEnd;
                }
                end += TimeSpan.FromMilliseconds(550);
                for (var j = index + 1; j < result.Length && result[j].Offset < end; j++)
                    if (result[j].Source == group.Key)
                        end = result[j].Offset;

                try
                {
                    var start = onset - TimeSpan.FromMilliseconds(200);
                    var text = conversation ? vocabulary.Apply(await RecognizeAsync(start, end))
                        : await speech.ReadOverlapAsync(speechModel, language, track, start, end, token);
                    if (segment.ReplacementSuggestion is null &&
                        TranscriptSpeakers.AddsWords(segment.Text, text, shortReply: conversation) &&
                        (conversation || language != "nl" || !DutchTranscript.LooksEnglish(text)))
                        result[index] = segment with { OverlapSuggestion = text };
                }
                catch (Exception ex) when (IsUnavailable(ex))
                {
                    // This optional pass must not invalidate previously recognized words or labels.
                }
            }
            reviewed.AddRange(result);
        }
        token.ThrowIfCancellationRequested();
        // Keep passages even if a manifest lacks a track for their source.
        reviewed.AddRange(sorted.Where(s => !tracks.Any(t => t.Source == s.Source)));
        var merged = reviewed.OrderBy(s => s.Offset).ToArray();
        if (conversation)
            merged = RecordingEcho.Remove(merged, tracks, token);
        token.ThrowIfCancellationRequested();
        return TranscriptSpeakers.Order(merged);
    }, token);

    internal static bool IsUnavailable(Exception ex) => ex is IOException or InvalidOperationException or
        UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or TypeInitializationException or
        BadImageFormatException or OutOfMemoryException or ArgumentException or FormatException or InvalidDataException or
        NotSupportedException or OverflowException or TimeoutException;
}
