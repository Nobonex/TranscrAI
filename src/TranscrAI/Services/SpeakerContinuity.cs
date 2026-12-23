namespace TranscrAI.Services;

// One instance per audio source, discarded when this recording is finished.
// The diarizer numbers each five-minute block independently. Never equate
// two clusters in the same block, even if they both resemble a previous voice.
internal sealed class SpeakerContinuity
{
    private readonly Dictionary<int, float[]> _voices = [];
    internal int Count { get; private set; }

    internal void Match(SpeakerTurn[] turns, float[] samples, Func<float[], float[]?> extract, CancellationToken token)
    {
        var signatures = new Dictionary<int, float[]?>();
        foreach (var group in turns.GroupBy(t => t.Speaker))
        {
            token.ThrowIfCancellationRequested();
            // Use only clearly separated speech. A long interruption inside a turn
            // must not train the identity of the interrupted speaker.
            var excerpts = group.Where(t => t.End - t.Start >= TimeSpan.FromMilliseconds(800))
                .OrderByDescending(t => t.End - t.Start)
                .Where(t => !turns.Any(other => other.Speaker != t.Speaker &&
                    other.Start < t.End && other.End > t.Start)).Take(3);
            var audio = new List<float>();
            foreach (var excerpt in excerpts)
            {
                var start = (int)(excerpt.Start.TotalSeconds * SpeechWindow.SampleRate);
                var end = Math.Min(samples.Length, (int)(excerpt.End.TotalSeconds * SpeechWindow.SampleRate));
                var length = Math.Min(end - start, 8 * SpeechWindow.SampleRate - audio.Count);
                if (length > 0)
                    audio.AddRange(samples.AsSpan(start, length));
                if (audio.Count >= 5 * SpeechWindow.SampleRate)
                    break;
            }
            signatures[group.Key] = audio.Count >= SpeechWindow.SampleRate * 3 / 2 ? extract(audio.ToArray()) : null;
        }
        var ids = Assign(signatures);
        for (var i = 0; i < turns.Length; i++)
            turns[i] = turns[i] with { Speaker = ids[turns[i].Speaker] };
    }

    internal Dictionary<int, int> Assign(Dictionary<int, float[]?> signatures)
    {
        const double minimum = .60, margin = .08;
        var candidates = new List<(int Local, int Known, double Score)>();
        var usable = new Dictionary<int, float[]>();
        foreach (var (local, voice) in signatures)
        {
            if (voice is null || !Normalize(voice))
                continue;
            usable.Add(local, voice);
            foreach (var (known, previous) in _voices)
            {
                if (voice.Length != previous.Length)
                    continue;
                double score = 0;
                for (var i = 0; i < voice.Length; i++)
                    score += voice[i] * previous[i];
                if (score >= minimum - margin)
                    candidates.Add((local, known, score));
            }
        }

        var ids = new Dictionary<int, int>();
        foreach (var candidate in candidates)
        {
            if (candidate.Score < minimum || candidates.Any(other => other != candidate &&
                (other.Local == candidate.Local || other.Known == candidate.Known) &&
                other.Score >= candidate.Score - margin))
                continue;
            ids.Add(candidate.Local, candidate.Known);
        }
        foreach (var local in signatures.Keys)
        {
            if (ids.ContainsKey(local))
                continue;
            ids.Add(local, ++Count);
            // Bound memory even on a noisy source that keeps producing new clusters.
            if (_voices.Count < 64 && usable.TryGetValue(local, out var voice))
                _voices.Add(Count, voice);
        }
        return ids;
    }

    private static bool Normalize(float[] voice)
    {
        var norm = Math.Sqrt(voice.Sum(value => (double)value * value));
        if (!double.IsFinite(norm) || norm <= 1e-8)
            return false;
        for (var i = 0; i < voice.Length; i++)
            voice[i] = (float)(voice[i] / norm);
        return true;
    }
}
