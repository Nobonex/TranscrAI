namespace TranscrAI.Services;

internal static class ParakeetPassages
{
    // Parakeet returns one string per decode. Keep useful seek and speaker
    // boundaries in longer utterances without decoding the sentences separately.
    internal static void Publish(string text, string[]? tokens, float[]? times, TimeSpan duration,
        Action<TimeSpan, TimeSpan, string> publish, bool conversation = false)
    {
        var start = times is { Length: > 0 } && float.IsFinite(times[0])
            ? TimeSpan.FromSeconds(Math.Clamp(times[0], 0, duration.TotalSeconds)) : TimeSpan.Zero;
        if ((!conversation && duration.TotalSeconds <= 7) || tokens is null || times is null || tokens.Length != times.Length ||
            string.Concat(tokens).Trim() != text.Trim())
        {
            publish(start, duration, text);
            return;
        }

        var first = 0;
        for (var i = 1; i < tokens.Length; i++)
        {
            if (tokens[i - 1] is not ("." or "?" or "!") || !tokens[i].StartsWith(' ') ||
                !float.IsFinite(times[i]) || times[i] < start.TotalSeconds + (conversation ? .32 : 2) ||
                times[i] >= duration.TotalSeconds - (conversation ? .24 : 1))
                continue;

            var boundary = TimeSpan.FromSeconds(times[i]);
            publish(start, boundary, string.Concat(tokens[first..i]).Trim());
            first = i;
            start = boundary;
        }
        publish(start, duration, string.Concat(tokens[first..]).Trim());
    }
}
