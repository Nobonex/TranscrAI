namespace TranscrAI.ViewModels;

internal sealed record TranscriptSelection(string Source, int Start, int Length)
{
    internal string Value => Source.Substring(Start, Length);
    internal string Replace(string word) => string.Concat(Source.AsSpan(0, Start), word, Source.AsSpan(Start + Length));

    internal static TranscriptSelection? From(string source, int start, int length)
    {
        if (start < 0 || length <= 0 || start > source.Length - length)
            return null;
        var end = start + length;
        while (start < end && char.IsWhiteSpace(source[start]))
            start++;
        while (end > start && char.IsWhiteSpace(source[end - 1]))
            end--;
        return start == end ? null : new(source, start, end - start);
    }
}
