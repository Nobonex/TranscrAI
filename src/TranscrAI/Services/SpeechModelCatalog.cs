namespace TranscrAI.Services;

public sealed class SpeechModelOption
{
    internal SpeechModelOption(string id, string name, string languages, string license, string? subfolder,
        string source, params SpeechModelFile[] files)
    {
        Id = id;
        Name = name;
        Languages = languages;
        License = license;
        Subfolder = subfolder;
        Source = source;
        Files = files;
        DownloadBytes = files.Sum(file => file.Bytes);
    }

    public string Id { get; }
    public string Name { get; }
    public string Languages { get; }
    internal bool IsParakeet => this == SpeechModelCatalog.Parakeet || this == SpeechModelCatalog.ParakeetUltra;
    internal bool AutomaticOnly => IsParakeet || this == SpeechModelCatalog.Voxtral;
    public string License { get; }
    public long DownloadBytes { get; }
    public string DownloadSize => FormatSize(DownloadBytes);
    internal static string FormatSize(long bytes) => bytes >= 1_000_000_000
        ? $"{bytes / 1_000_000_000d:0.##} GB" : $"{bytes / 1_000_000d:N0} MB";
    internal string? Subfolder { get; }
    internal string Source { get; }
    internal IReadOnlyList<SpeechModelFile> Files { get; }
}

internal sealed record SpeechModelFile(string Name, long Bytes, string Sha256);

public static class SpeechModelCatalog
{
    private const string WhisperSource =
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/";

    private static SpeechModelOption Whisper(string name, string size, string quantization, long bytes, string hash) =>
        new($"whisper-{size}", $"Whisper {name}", OperatingSystem.IsAndroid() ? "Nederlands en Engels" :
            "Nederlands, Engels en automatisch", "OpenAI Whisper · MIT", null, WhisperSource,
            new SpeechModelFile($"ggml-{size}-{quantization}.bin", bytes, hash));

    public static SpeechModelOption Tiny { get; } = Whisper("Tiny", "tiny", "q5_1", 32_152_673,
        "818710568DA3CA15689E31A743197B520007872FF9576237BDA97BD1B469C3D7");
    public static SpeechModelOption Base { get; } = Whisper("Base", "base", "q5_1", 59_707_625,
        "422F1AE452ADE6F30A004D7E5C6A43195E4433BC370BF23FAC9CC591F01A8898");
    public static SpeechModelOption Small { get; } = Whisper("Small", "small", "q5_1", 190_085_487,
        "AE85E4A935D7A567BD102FE55AFC16BB595BDB618E11B2FC7591BC08120411BB");
    public static SpeechModelOption Medium { get; } = Whisper("Medium", "medium", "q5_0", 539_212_467,
        "19FEA4B380C3A618EC4723C3EEF2EB785FFBA0D0538CF43F8F235E7B3B34220F");
    public static SpeechModelOption Turbo { get; } = Whisper("large-v3 Turbo", "large-v3-turbo", "q5_0", 574_041_195,
        "394221709CD5AD1F40C46E6031CA61BCE88931E6E088C188294C6D5A55FFA7E2");
    public static SpeechModelOption Large { get; } = Whisper("large-v3", "large-v3", "q5_0", 1_081_140_203,
        "D75795ECFF3F83B5FAA89D1900604AD8C780ABD5739FAE406DE19F23ECD98AD1");

    // NVIDIA weights, exported and quantized to ONNX int8 by the sherpa-onnx project.
    public static SpeechModelOption Parakeet { get; } = new("parakeet-tdt-0.6b-v3", "NVIDIA Parakeet TDT 0.6B v3",
        "Automatische taalherkenning", "NVIDIA · CC BY 4.0 · ONNX-int8 door sherpa-onnx",
        "parakeet-tdt-0.6b-v3-int8",
        "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/ed5d745623472f97cfc2e6c2916ee248798fc5a8/",
        new SpeechModelFile("encoder.int8.onnx", 652_282_294,
            "1AFBE69C1FFDABEE94755F42E4DAF1D93549131A3DA11356BDA84FCEF0F2C479"),
        new SpeechModelFile("decoder.int8.onnx", 11_845_274,
            "0222A86147299D4DEE90EDF95B6D13827EDB42AD8B7C9CF0B2582F030937C0B5"),
        new SpeechModelFile("joiner.int8.onnx", 6_355_277,
            "CBD02F3696E9944970111FB439D9C3FD365A80374565F13F2B9C7007D253FC98"),
        new SpeechModelFile("tokens.txt", 93_939,
            "D58544679EA4BC6AC563D1F545EB7D474BD6CFA467F0A6E2C1DC1C7D37E3C35D"));

    // Moondream's post-trained v3 uses the same tokenizer and transducer layout, but different weights.
    public static SpeechModelOption ParakeetUltra { get; } = new("parakeet-ultra", "Parakeet Ultra",
        "Automatische taalherkenning · 25 talen", "Moondream / NVIDIA · CC BY 4.0 · ONNX-int8 door sherpa-onnx",
        "parakeet-ultra-int8",
        "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8/resolve/402e1190ce85b9793118ee223db21fb0d12f52db/",
        new SpeechModelFile("encoder.int8.onnx", 652_282_345,
            "B43072E1B721F18A3DF03FCFEB763FF7C4DEBDF29843598A3ABA2F703E2780A3"),
        new SpeechModelFile("decoder.int8.onnx", 11_845_274,
            "1FAB98FE6C12ADED87D2DA66272CC9E148D0A0044CE3850A12FE56302EC4A922"),
        new SpeechModelFile("joiner.int8.onnx", 6_355_277,
            "8A71AACCFDBA3D451775507A889AFD2257D2E754463FD81095A8C8F290F924C2"),
        new SpeechModelFile("tokens.txt", 93_939,
            "D58544679EA4BC6AC563D1F545EB7D474BD6CFA467F0A6E2C1DC1C7D37E3C35D"));

    public static SpeechModelOption Voxtral { get; } = new("voxtral-mini-4b-realtime-2602", "Mistral Voxtral Mini 4B Realtime",
        "Automatische taalherkenning", "Mistral AI · Apache 2.0 · GGUF Q4_K_M door Handy",
        "voxtral-mini-4b-realtime-2602",
        "https://huggingface.co/handy-computer/Voxtral-Mini-4B-Realtime-2602-gguf/resolve/7fd3d424fc558edca2c53808578b0541ef52a81a/",
        new SpeechModelFile("Voxtral-Mini-4B-Realtime-2602-Q4_K_M.gguf", 2_830_493_984,
            "39DC1F65539373A406EDEA7490505822D77C12EDFF521744678717EEF4DA4723"));

    private static readonly SpeechModelOption[] Available = OperatingSystem.IsAndroid()
        ? [Small, Large, Parakeet] : [Tiny, Base, Small, Medium, Turbo, Large, Parakeet, ParakeetUltra, Voxtral];
    public static IReadOnlyList<SpeechModelOption> Options { get; } = Array.AsReadOnly(Available);

    public static SpeechModelOption? Find(string? id) =>
        id is null ? Small : Options.FirstOrDefault(option => option.Id == id);

    internal static int IndexOf(SpeechModelOption model) => Array.IndexOf(Available, model);

    internal static (SpeechModelOption Model, string Language)[] RecoveryOptions { get; } =
        Options.SelectMany(model => (model.AutomaticOnly ? new[] { "auto" } :
            OperatingSystem.IsAndroid() ? new[] { "nl", "en" } : new[] { "nl", "en", "auto" })
            .Select(language => (model, language))).ToArray();

    internal static int RecoveryIndex(string? modelId, string? language)
    {
        var model = language == "auto" && modelId is null ? Parakeet : Find(modelId) ?? Small;
        var code = model.AutomaticOnly ? "auto" : language is "en" or "auto" ? language : "nl";
        var index = Array.IndexOf(RecoveryOptions, (model, code));
        return index >= 0 ? index : Array.IndexOf(RecoveryOptions, (Parakeet, "auto"));
    }
}
