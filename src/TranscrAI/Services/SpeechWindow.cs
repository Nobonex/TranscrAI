namespace TranscrAI.Services;

// All positions are in mono samples. Only [Start, End) goes to the recognizer.
internal readonly record struct SpeechWindow(int Consumed, int Start, int End)
{
    internal const int SampleRate = 16_000;
    internal const int FrameSize = 512;
    internal const int MaxSamples = 16 * SampleRate;
    private const int Padding = 12; // 384 ms on either side of speech
    private const int MinSpeech = 4;
    private const int LongPhrase = 8 * SampleRate / FrameSize;
    private const int BriefBreak = 5; // 160 ms

    internal static SpeechWindow Select(ReadOnlySpan<float> samples, ReadOnlySpan<float> probabilities, bool final,
        bool conversation = false)
    {
        var window = Locate(samples, probabilities, final, conversation);
        if (window.End == 0)
            return window;

        // Isolated background sounds can look weakly speech-like for seconds.
        // Confirm the passage as a whole so quiet words around a clear voice stay in it.
        var confident = 0;
        for (var i = window.Start / FrameSize; i * FrameSize < window.End; i++)
            if (probabilities[i] >= .9f && ++confident >= 2)
                return window;
        return new(window.Consumed, 0, 0);
    }

    private static SpeechWindow Locate(ReadOnlySpan<float> samples, ReadOnlySpan<float> probabilities, bool final,
        bool conversation)
    {
        var required = conversation ? 3 : MinSpeech;
        var frames = Math.Min(probabilities.Length, MaxSamples / FrameSize);
        var first = -1;
        var last = 0;
        var run = 0;
        var longest = 0;
        var pause = 0;
        for (var i = 0; i < frames; i++)
        {
            run = probabilities[i] >= (run == 0 ? .5f : .35f) ? run + 1 : 0;
            if (run >= required)
            {
                var onset = i + 1 - run;
                if (first < 0)
                    first = onset;
                else if (run == required && onset - last >= BriefBreak && last - first >= 3 * SampleRate / FrameSize)
                {
                    // A much louder reply can drown out a soft voice in the same
                    // recognizer input. Separate them only at a detected break.
                    var middle = (last + onset) / 2 * FrameSize;
                    if (LevelChange(samples, middle, conversation))
                        return new(middle, Math.Max(0, first - Padding) * FrameSize, middle);
                }
                last = i + 1;
            }
            if (first < 0 || run != 0)
                continue;

            // Allow a hesitation within a sentence. Once we have enough context,
            // a shorter breath can finish a passage without waiting for the limit.
            var gap = i + 1 - last;
            var length = last - first;
            var requiredPause = length switch
            {
                < 2 * SampleRate / FrameSize => 50, // 1.6 s after a short lead-in
                < LongPhrase => 36,                 // 1.15 s
                _ => 16                             // 0.51 s
            };
            if (gap >= requiredPause)
            {
                var end = (last + Math.Min(Padding, gap / 2)) * FrameSize;
                return new(end, Math.Max(0, first - Padding) * FrameSize, end);
            }
            if (length >= LongPhrase && gap > longest)
            {
                longest = gap;
                pause = last + gap / 2;
            }
        }

        var atEnd = final && samples.Length <= MaxSamples;
        if (first < 0)
        {
            // A word can have just started at a live read boundary.
            var discard = Math.Max(0, frames - Padding - MinSpeech) * FrameSize;
            return new(atEnd ? samples.Length : discard, 0, 0);
        }

        var start = Math.Max(0, first - Padding) * FrameSize;
        if (atEnd)
            return new(samples.Length, start, Math.Min(samples.Length, (last + Padding) * FrameSize));
        if (start > 0 || frames < MaxSamples / FrameSize)
            return new(start, 0, 0);

        // Continuous speech: prefer a brief break over the quietest syllable.
        // Never overlap two recognizer calls or lose samples at a forced cut.
        var cut = longest >= BriefBreak ? pause * FrameSize : QuietestPoint(samples[..MaxSamples]);
        return new(cut, 0, cut);
    }

    private static bool LevelChange(ReadOnlySpan<float> samples, int middle, bool conversation)
    {
        const int length = 3 * SampleRate / 2;
        if (samples.Length - middle < length)
            return false;
        var before = Power(samples.Slice(middle - length, length));
        var after = Power(samples.Slice(middle, length));
        // In meetings also isolate a quiet reply following a louder speaker.
        return after > 16 * before || (conversation && after > 0 && before > 16 * after);
    }

    private static double Power(ReadOnlySpan<float> samples)
    {
        double power = 0;
        foreach (var sample in samples)
            power += sample * sample;
        return power;
    }

    private static int QuietestPoint(ReadOnlySpan<float> samples)
    {
        var lowest = double.MaxValue;
        var cut = 0;
        // Leave enough audio for the next word even if recording stops right now.
        for (var i = samples.Length - Padding * FrameSize; i >= samples.Length * 3 / 4; i -= FrameSize)
        {
            var power = Power(samples.Slice(i - FrameSize, 2 * FrameSize));
            if (power < lowest)
            {
                lowest = power;
                cut = i;
            }
        }
        return cut;
    }
}
