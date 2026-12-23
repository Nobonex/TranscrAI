namespace TranscrAI.Services;

internal readonly record struct SpeakerTurn(TimeSpan Start, TimeSpan End, int Speaker);

internal static class TranscriptSpeakers
{
    // Allow a little timestamp jitter and leading/trailing silence.
    private static readonly TimeSpan Minimum = TimeSpan.FromMilliseconds(250);

    internal static TranscriptSegment[] Order(IEnumerable<TranscriptSegment> segments)
    {
        var sorted = segments.OrderBy(s => s.Offset).ToArray();
        for (var i = 0; i < sorted.Length; i++)
        {
            if (sorted[i].End is not { } end)
                continue;
            for (var j = i + 1; j < sorted.Length && sorted[j].Offset + Minimum <= end; j++)
            {
                if (sorted[j].Source == sorted[i].Source || sorted[j].End is not { } otherEnd ||
                    otherEnd - sorted[j].Offset < Minimum)
                    continue;
                sorted[i] = sorted[i] with { Overlap = true };
                sorted[j] = sorted[j] with { Overlap = true };
            }
        }
        return sorted;
    }

    // Only attach a speaker if the *words* can safely be attributed to one turn.
    // Preserve a mixed passage verbatim when two voices share a single audio track.
    internal static Dictionary<int, TimeSpan> Annotate(TranscriptSegment[] sorted, string source, SpeakerTurn[] turns)
    {
        var interruptions = new Dictionary<int, TimeSpan>();
        var first = 0;
        for (var i = 0; i < sorted.Length; i++)
        {
            var segment = sorted[i];
            if (segment.Source != source || segment.End is not { } end)
                continue;
            while (first < turns.Length && turns[first].End <= segment.Offset)
                first++;

            int? speaker = null;
            var multiple = false;
            var overlap = segment.Overlap;
            var covered = TimeSpan.Zero;
            var lastEnd = TimeSpan.Zero;
            var lastSpeaker = 0;
            for (var j = first; j < turns.Length && turns[j].Start < end; j++)
            {
                var turn = turns[j];
                var start = turn.Start > segment.Offset ? turn.Start : segment.Offset;
                var stop = turn.End < end ? turn.End : end;
                if (stop - start < Minimum)
                    continue;
                speaker ??= turn.Speaker;
                multiple |= speaker != turn.Speaker;
                if (lastSpeaker != turn.Speaker && lastEnd - start >= Minimum)
                {
                    overlap = true;
                    // A second decoding is useful only when the later voice has a
                    // distinct onset. Never guess its identity from the mixed text.
                    if (start - segment.Offset >= TimeSpan.FromMilliseconds(500))
                        interruptions.TryAdd(i, start);
                }
                if (stop > lastEnd)
                {
                    covered += stop - (start > lastEnd ? start : lastEnd);
                    lastEnd = stop;
                    lastSpeaker = turn.Speaker;
                }
            }

            sorted[i] = segment with
            {
                Speaker = !multiple && covered >= (end - segment.Offset) / 2 ? speaker : null,
                MultipleSpeakers = multiple,
                Overlap = overlap
            };
        }
        return interruptions;
    }

    internal static bool AddsWords(string original, string alternative, bool shortReply = false)
    {
        static string[] Words(string value) => value.ToLowerInvariant()
            .Split([' ', '\t', '\n', '\r', ',', '.', '!', '?', ':', ';'], StringSplitOptions.RemoveEmptyEntries);
        var candidate = Words(alternative);
        if (shortReply && candidate.Length is 1 or 2)
            return candidate.All(word => word.Any(char.IsLetterOrDigit)) &&
                !candidate.Intersect(Words(original)).Any();
        return candidate.Length >= 3 && candidate.Except(Words(original)).Count() >= Math.Max(2, candidate.Length / 3);
    }
}
