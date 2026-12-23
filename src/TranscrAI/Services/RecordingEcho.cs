namespace TranscrAI.Services;

internal static class RecordingEcho
{
    // A laptop microphone can pick up the system output a little later. Keep
    // simultaneous reactions unless both the words and the sound envelope match.
    internal static TranscriptSegment[] Remove(TranscriptSegment[] sorted, IReadOnlyList<TranscriptTrack> tracks,
        CancellationToken token)
    {
        var microphone = tracks.Where(t => t.Source == "Microfoon").ToArray();
        var output = tracks.Where(t => t.Source == RecordingSource.OutputLabel).ToArray();
        if (microphone.Length == 0 || output.Length == 0)
            return sorted;
        var kept = new List<TranscriptSegment>(sorted.Length);
        var first = 0;
        var slack = TimeSpan.FromMilliseconds(500);
        foreach (var segment in sorted)
        {
            token.ThrowIfCancellationRequested();
            if (segment.Source != "Microfoon" || segment.End is not { } end || segment.MultipleSpeakers ||
                segment.OverlapSuggestion is not null || segment.ReplacementSuggestion is not null ||
                end - segment.Offset < TimeSpan.FromSeconds(1) ||
                segment.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 3)
            {
                kept.Add(segment);
                continue;
            }
            while (first < sorted.Length && sorted[first].Offset < segment.Offset - slack)
                first++;
            var duplicate = false;
            for (var i = first; i < sorted.Length && sorted[i].Offset <= segment.Offset + slack; i++)
            {
                var other = sorted[i];
                if (other.Source != RecordingSource.OutputLabel || other.End is not { } otherEnd ||
                    (otherEnd - end).Duration() > slack || !ConversationReview.Same(segment.Text, other.Text))
                    continue;
                var mic = microphone.Where(t => t.Offset <= segment.Offset).MaxBy(t => t.Offset);
                var system = output.Where(t => t.Offset <= other.Offset).MaxBy(t => t.Offset);
                if (mic is null || system is null || mic.Offset != system.Offset)
                    continue;
                var start = (segment.Offset < other.Offset ? segment.Offset : other.Offset) - mic.Offset;
                var stop = (end > otherEnd ? end : otherEnd) - mic.Offset;
                if (Matches(SpeechAudio.ReadClip(mic.File, start, stop), SpeechAudio.ReadClip(system.File, start, stop)))
                {
                    duplicate = true;
                    break;
                }
            }
            if (!duplicate)
                kept.Add(segment);
        }
        return kept.ToArray();
    }

    internal static bool Matches(float[] mic, float[] system)
    {
        const int frame = SpeechWindow.SampleRate / 100;
        static double[] Envelope(float[] samples)
        {
            var values = new double[samples.Length / frame];
            for (var i = 0; i < values.Length; i++)
            {
                double power = 0;
                foreach (var sample in samples.AsSpan(i * frame, frame))
                    power += sample * sample;
                values[i] = Math.Sqrt(power / frame);
            }
            return values;
        }
        var a = Envelope(mic);
        var b = Envelope(system);
        for (var lag = 0; lag <= 35; lag++)
        {
            var length = Math.Min(a.Length - lag, b.Length);
            if (length < 85)
                break;
            double x = 0, y = 0, xx = 0, yy = 0, xy = 0;
            for (var i = 0; i < length; i++)
            {
                var left = a[i + lag];
                var right = b[i];
                x += left;
                y += right;
                xx += left * left;
                yy += right * right;
                xy += left * right;
            }
            var variance = (xx - x * x / length) * (yy - y * y / length);
            if (variance > 1e-12 && (xy - x * y / length) / Math.Sqrt(variance) >= .95)
                return true;
        }
        return false;
    }
}
