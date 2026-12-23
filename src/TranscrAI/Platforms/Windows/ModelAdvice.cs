namespace TranscrAI.Services;

internal sealed record ModelAdvice(SpeechModelOption Speech, SpeechModelOption Assistant, string Reason)
{
    // Both engines run on the CPU. These are conservative starting points, not a speed test.
    internal static ModelAdvice For(int memoryGb, int threads, bool automaticLanguage)
    {
        var assistant = memoryGb >= 16 && threads >= 8 ? Full : Compact;
        if (memoryGb < 8 || threads < 4)
            return new(SpeechModelCatalog.Small, assistant,
                "Whisper Small vraagt minder geheugen en opslag.");
        if (automaticLanguage)
            return new(SpeechModelCatalog.ParakeetUltra, assistant,
                "Parakeet Ultra ondersteunt 25 talen, waaronder Nederlands en Engels.");
        if (memoryGb >= 16 && threads >= 8)
            return new(SpeechModelCatalog.Large, assistant,
                "Voor een vaste taal heeft deze pc voldoende geheugen en rekenkracht voor Whisper large-v3.");
        return new(SpeechModelCatalog.Small, assistant, "Whisper Small houdt de belasting bij een vaste taal beperkt.");
    }

    internal static SpeechModelOption Compact { get; } = Qwen("2B", "7d26695454df6de5fbcce2e58681e62dae06ce43",
        1_396_198_496, "57A1085840F497D764A7FC5D346922DBDE961EFB54CC792EA81D694FD846A1D8");
    internal static SpeechModelOption Full { get; } = Qwen("4B", "4168f45a16a1290d65a4ec0fa312ae917a4c15d6",
        3_013_027_808, "13C16F426047E2DE38CD075BDADE4A7BCBC8C774384876F677740CDA65F8A983");
    internal static SpeechModelOption Mini { get; } = Qwen("0.8B", "f36b1ea49a332ede8fe5f389bbf5b3575ef71f48",
        579_615_840, "FB044E93939A70469C905781334F5DE1E6C8B608CED6CBC8C9249BD4127D9526");
    internal static SpeechModelOption Max { get; } = Qwen("9B", "182be2fd6c7bc44887d88a91cb03ff009cc9f549",
        6_169_341_984, "D784CE9EDA1A5A7B51E8F705A9E6310844BF4F173654D115823C775FDEA56D43");
    internal static SpeechModelOption[] Assistants { get; } = [Mini, Compact, Full, Max];

    private static SpeechModelOption Qwen(string size, string revision, long bytes, string sha256) =>
        new($"qwen35-{size}", $"Qwen 3.5 {size}", "Meertalig", "Qwen · Apache 2.0", null,
            $"https://huggingface.co/bartowski/Qwen_Qwen3.5-{size}-GGUF/resolve/{revision}/",
            new SpeechModelFile($"Qwen_Qwen3.5-{size}-Q4_K_M.gguf", bytes, sha256));
}
