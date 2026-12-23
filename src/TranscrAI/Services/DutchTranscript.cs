namespace TranscrAI.Services;

// Look for clusters of English function words, not names, brands or individual loanwords.
// This is a retry signal, never a reason to translate or discard the original audio.
internal static class DutchTranscript
{
    internal static bool LooksEnglish(string text)
    {
        var (words, dutch, english) = Count(text);
        return words >= 4 && english >= 3 && english >= words / 4 && english > 2 * dutch;
    }

    internal static bool HasLanguageSwitch(string text)
    {
        var (_, dutch, english) = Count(text);
        return dutch >= 1 && english >= 2;
    }

    internal static bool PreferRetry(string original, string retry)
    {
        var before = Count(original);
        var after = Count(retry);
        return after.dutch >= 2 && after.dutch > before.dutch && after.english < after.dutch &&
               after.words * 2 >= before.words && after.words <= before.words * 2;
    }

    private static (int words, int dutch, int english) Count(string text)
    {
        var words = 0;
        var dutch = 0;
        var english = 0;
        foreach (var word in text.ToLowerInvariant().Split(
            [' ', '\t', '\r', '\n', ',', '.', '!', '?', ':', ';', '"', '…', '’', '\''], StringSplitOptions.RemoveEmptyEntries))
        {
            words++;
            switch (word)
            {
                case "the" or "and":
                case "a" or "i" or "he" or "she" or "it" or "they" or "them" or "you" or "your" or "my":
                case "are" or "were" or "have" or "has" or "would" or "can" or "could" or "will" or "should":
                case "this" or "that" or "these" or "those" or "to" or "for" or "with" or "from" or "about" or "on":
                case "what" or "how" or "if" or "when" or "where" or "who" or "why" or "there" or "here":
                case "not" or "but" or "do" or "did" or "just" or "going" or "want" or "think" or "know":
                    english++;
                    break;
                case "het" or "een" or "de" or "ik" or "jij" or "wij" or "je" or "ze" or "zij" or "hij":
                case "van" or "voor" or "dat" or "dit" or "die" or "en" or "op" or "naar" or "met" or "te":
                case "heeft" or "hebben" or "zijn" or "gaan" or "kan" or "kunnen" or "zal" or "zullen" or "wil":
                case "als" or "wat" or "waar" or "wie" or "hoe" or "wanneer" or "hier" or "niet" or "maar" or "ook":
                    dutch++;
                    break;
            }
        }
        return (words, dutch, english);
    }
}
