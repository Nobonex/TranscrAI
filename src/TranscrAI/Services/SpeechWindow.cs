namespace TranscrAI.Services;

// Consumed advances the WAV cursor. Only the part from Start to End goes to the recognizer.
internal readonly record struct SpeechWindow(int Consumed, int Start, int End)
{
    internal const int SampleRate = 16_000;
    internal const int LiveSeconds = 7;
    internal const int FinalSeconds = 9;
    private const int FramesPerSecond = 50;
    private const int FrameSize = SampleRate / FramesPerSecond;
    private const int Padding = SampleRate / 5;

    public static SpeechWindow Select(ReadOnlySpan<float> samples, bool lastWindow)
    {
        if (samples.IsEmpty)
            return default;

        // Measure 20 ms frames. Single peaks above a fixed amplitude are common even in pauses.
        var levels = new float[(samples.Length + FrameSize - 1) / FrameSize];
        for (var i = 0; i < levels.Length; i++)
        {
            var frame = samples.Slice(i * FrameSize, Math.Min(FrameSize, samples.Length - i * FrameSize));
            double power = 0;
            foreach (var sample in frame)
                power += sample * sample;
            levels[i] = (float)Math.Sqrt(power / frame.Length);
        }

        // Estimate background from the quietest tenth. Limit the threshold so continuous
        // speech cannot raise it indefinitely, and retain context around soft consonants.
        var sorted = (float[])levels.Clone();
        Array.Sort(sorted);
        var quiet = Math.Clamp(sorted[levels.Length / 10] * 1.6f, .00015f, .008f);
        var first = Array.FindIndex(levels, level => level > quiet);
        var last = Array.FindLastIndex(levels, level => level > quiet);
        // Ignore an isolated 20 ms click. Keep a little live audio in case a word
        // has just started when the recording writer updates the WAV header.
        if (first == last)
            return new(lastWindow ? samples.Length : Math.Max(0, samples.Length - Padding), 0, 0);

        var start = Math.Max(0, first * FrameSize - Padding);
        if (!lastWindow && start >= SampleRate)
            return new(start, 0, 0); // Save the full live window for the upcoming phrase.

        var cut = samples.Length;
        if (!lastWindow && samples.Length - (last + 1) * FrameSize < SampleRate)
        {
            if (samples.Length < 6 * SampleRate)
                return default;
            cut = ChooseCut(levels, quiet, samples.Length >= LiveSeconds * SampleRate);
            if (cut == 0)
                return default;
            last = Array.FindLastIndex(levels, cut / FrameSize - 1, level => level > quiet);
        }

        var end = Math.Min(cut, (last + 1) * FrameSize + Padding);
        return new(cut, start, end);
    }

    private static int ChooseCut(float[] levels, float quiet, bool atLimit)
    {
        // Prefer the middle of a sustained pause. When speech runs on, use the
        // lowest-energy 60 ms near the target instead of always splitting at 7 s.
        const int earliest = 9 * FramesPerSecond / 2;
        const int target = 6 * FramesPerSecond;
        var best = 0;
        var longest = 0;
        var run = 0;
        var lowest = float.MaxValue;
        var dip = 0;
        for (var i = 3 * FramesPerSecond; i < levels.Length; i++)
        {
            run = levels[i] <= quiet ? run + 1 : 0;
            var center = i + 1 - run / 2;
            // An earlier break is worthwhile only for a clear phrase boundary.
            var minimumPause = center < earliest ? 15 : 6; // 300 or 120 ms
            if (run >= minimumPause &&
                (run > longest || run == longest && Math.Abs(center - target) < Math.Abs(best - target)))
            {
                longest = run;
                best = center;
            }
            if (i >= earliest + 2)
            {
                var energy = levels[i - 2] + levels[i - 1] + levels[i];
                if (energy < lowest || (energy == lowest && Math.Abs(i - 1 - target) < Math.Abs(dip - target)))
                {
                    lowest = energy;
                    dip = i - 1;
                }
            }
        }
        return (best != 0 ? best : atLimit ? dip : 0) * FrameSize;
    }
}
