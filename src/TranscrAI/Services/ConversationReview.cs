using System.Text.RegularExpressions;

namespace TranscrAI.Services;

// Work on one source at a time. Never infer a word boundary by distributing
// text over the duration of a segment: the first speaker can be much faster.
internal sealed class ConversationReview(Vocabulary vocabulary, Func<TimeSpan, TimeSpan, Task<string>> recognize)
{
    private static readonly Regex Words = new(@"[\p{L}\p{M}\p{N}]+", RegexOptions.CultureInvariant);
    // Punctuation in versions, amounts and technical names can change meaning.
    private static readonly Regex Content = new(@"\p{N}+(?:[.,:/-]\p{N}+)*|[\p{L}\p{M}\p{N}]+|[^\s.,:;!?…]",
        RegexOptions.CultureInvariant);
    private static readonly TimeSpan Padding = TimeSpan.FromMilliseconds(240);
    private static readonly TimeSpan Minimum = TimeSpan.FromMilliseconds(220);
    private static readonly TimeSpan Maximum = TimeSpan.FromSeconds(16);

    internal async Task<TranscriptSegment[]> ReviewAsync(string source, TranscriptSegment[] input,
        SpeakerTurn[] turns, CancellationToken token)
    {
        var result = new List<TranscriptSegment>();
        var first = 0;
        foreach (var segment in input)
        {
            token.ThrowIfCancellationRequested();
            if (segment.End is not { } end || end <= segment.Offset)
            {
                result.Add(segment);
                continue;
            }
            while (first < turns.Length && turns[first].End <= segment.Offset)
                first++;
            var parts = Parts(turns, first, segment.Offset, end);
            if (parts.Count > 1)
            {
                var split = await SplitAsync(segment, parts, token);
                if (split is not null)
                {
                    result.AddRange(split);
                    continue;
                }
            }
            if (parts.Count == 1 && (segment.CheckLanguage || DutchTranscript.HasLanguageSwitch(segment.Text) ||
                vocabulary.Matches(segment.Text).Any() ||
                (end - segment.Offset).TotalSeconds > Math.Max(3, Words.Count(segment.Text) * 1.6)))
            {
                var room = Maximum - (end - segment.Offset);
                var pad = room < 2 * Padding ? room / 2 : Padding;
                var raw = pad < TimeSpan.Zero ? "" : await ReadAsync(segment.Offset - pad, end + pad);
                var text = vocabulary.Apply(raw);
                if (Same(text, segment.Text))
                {
                    result.Add(segment with { CheckLanguage = false });
                    continue;
                }
                if (Plausible(text, end - segment.Offset))
                {
                    result.Add(segment with { ReplacementSuggestion = text });
                    continue;
                }
            }
            result.Add(segment);
        }

        // A VAD omission leaves no transcript segment to trigger a retry. The
        // independent speaker detector can still locate a short, isolated reply.
        first = 0;
        var previousEnd = TimeSpan.Zero;
        for (var i = 0; i < turns.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var turn = turns[i];
            var duration = turn.End - turn.Start;
            if (i > 0 && turns[i - 1].End > previousEnd)
                previousEnd = turns[i - 1].End;
            if (duration < Minimum || duration + 2 * Padding > Maximum ||
                previousEnd > turn.Start ||
                (i + 1 < turns.Length && turns[i + 1].Start < turn.End))
                continue;
            while (first < input.Length && input[first].End <= turn.Start)
                first++;
            if (first < input.Length && input[first].Offset < turn.End)
                continue;
            var recovered = await ConfirmAsync(source, turn, token);
            if (recovered is not null &&
                !(first > 0 && input[first - 1].End > turn.Start - Padding && Same(input[first - 1].Text, recovered.Text)) &&
                !(first < input.Length && input[first].Offset < turn.End + Padding && Same(input[first].Text, recovered.Text)))
                result.Add(recovered);
        }
        return result.OrderBy(s => s.Offset).ToArray();
    }

    private static List<SpeakerTurn> Parts(SpeakerTurn[] turns, int first, TimeSpan start, TimeSpan end)
    {
        var parts = new List<SpeakerTurn>();
        for (var i = first; i < turns.Length && turns[i].Start < end; i++)
        {
            var turn = turns[i] with
            {
                Start = turns[i].Start < start ? start : turns[i].Start,
                End = turns[i].End > end ? end : turns[i].End
            };
            if (turn.End - turn.Start < Minimum)
                continue;
            if (parts.Count != 0 && parts[^1].Speaker == turn.Speaker)
            {
                if (turn.End > parts[^1].End)
                    parts[^1] = parts[^1] with { End = turn.End };
                continue;
            }
            if (parts.Count != 0 && parts[^1].End > turn.Start)
                return []; // Simultaneous speech requires manual confirmation.
            parts.Add(turn);
        }
        return parts;
    }

    private async Task<TranscriptSegment[]?> SplitAsync(TranscriptSegment segment, List<SpeakerTurn> parts,
        CancellationToken token)
    {
        var original = segment.OriginalText ?? segment.Text;
        var words = Words.Matches(original);
        var cursor = 0;
        var result = new List<TranscriptSegment>();
        for (var i = 0; i < parts.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var part = parts[i];
            var start = part.Start - Padding;
            var end = part.End + Padding;
            if (i > 0 && start < parts[i - 1].End)
                start = parts[i - 1].End;
            if (i + 1 < parts.Count && end > parts[i + 1].Start)
                end = parts[i + 1].Start;
            var raw = await ReadAsync(start, end);
            var candidate = Words.Matches(raw);
            if (candidate.Count == 0)
                return null;
            var next = cursor + candidate.Count;
            if (next > words.Count || !candidate.Select(w => w.Value).SequenceEqual(
                words.Skip(cursor).Take(candidate.Count).Select(w => w.Value), StringComparer.OrdinalIgnoreCase))
            {
                // An entire short response may have been swallowed by a louder voice.
                // Only insert it if both decodes agree and all original words still align.
                if (candidate.Count > 4 || part.End - part.Start > TimeSpan.FromSeconds(2.5))
                    return null;
                var extra = await ConfirmAsync(segment.Source, part, token);
                if (extra is null || !Same(extra.Text, vocabulary.Apply(raw)))
                    return null;
                result.Add(extra);
                continue;
            }
            var from = cursor == 0 ? 0 : words[cursor].Index;
            var to = next < words.Count ? words[next].Index : original.Length;
            var text = original[from..to].Trim();
            result.Add(new TranscriptSegment(part.Start, segment.Source, text) { End = part.End, Speaker = part.Speaker }
                .Correct(vocabulary.Apply(text)));
            cursor = next;
        }
        // Never split through a multi-word dictionary term or drop an original word.
        return cursor == words.Count && Same(segment.Text, string.Join(" ", result.Where(s => !s.Recovered).Select(s => s.Text)))
            ? result.ToArray() : null;
    }

    private async Task<TranscriptSegment?> ConfirmAsync(string source, SpeakerTurn turn, CancellationToken token)
    {
        var raw = await ReadAsync(turn.Start - Padding, turn.End + Padding);
        if (!Plausible(raw, turn.End - turn.Start))
            return null;
        token.ThrowIfCancellationRequested();
        var tight = await ReadAsync(turn.Start, turn.End);
        if (!Same(raw, tight))
            return null;
        return new TranscriptSegment(turn.Start, source, raw)
        {
            End = turn.End, Speaker = turn.Speaker, Recovered = true
        }.Correct(vocabulary.Apply(raw));
    }

    private async Task<string> ReadAsync(TimeSpan start, TimeSpan end)
    {
        if (end - start > Maximum)
            end = start + Maximum;
        return (await recognize(start, end)).Trim();
    }

    internal static bool Same(string left, string right) =>
        Content.Matches(left).Select(w => w.Value).SequenceEqual(
            Content.Matches(right).Select(w => w.Value), StringComparer.OrdinalIgnoreCase);

    private static bool Plausible(string text, TimeSpan duration)
    {
        var count = Words.Count(text);
        return count > 0 && count <= 2 + duration.TotalSeconds * 6 && !text.Any(char.IsControl);
    }
}
