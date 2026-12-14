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
    public string License { get; }
    public long DownloadBytes { get; }
    public string DownloadSize => $"{DownloadBytes / 1_000_000d:N0} MB";
    internal string? Subfolder { get; }
    internal string Source { get; }
    internal IReadOnlyList<SpeechModelFile> Files { get; }
}

internal sealed record SpeechModelFile(string Name, long Bytes, string Sha256);

public static class SpeechModelCatalog
{
    private const string WhisperSource =
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/";

    public static SpeechModelOption Small { get; } = new("whisper-small", "Whisper Small",
        "Nederlands en Engels", "OpenAI Whisper · MIT", null, WhisperSource,
        new SpeechModelFile("ggml-small-q5_1.bin", 190_085_487,
            "AE85E4A935D7A567BD102FE55AFC16BB595BDB618E11B2FC7591BC08120411BB"));

    public static SpeechModelOption Large { get; } = new("whisper-large-v3", "Whisper large-v3",
        "Nederlands en Engels", "OpenAI Whisper · MIT", null, WhisperSource,
        new SpeechModelFile("ggml-large-v3-q5_0.bin", 1_081_140_203,
            "D75795ECFF3F83B5FAA89D1900604AD8C780ABD5739FAE406DE19F23ECD98AD1"));

    // NVIDIA weights, exported and quantized to ONNX int8 by the sherpa-onnx project.
    public static SpeechModelOption Parakeet { get; } = new("parakeet-tdt-0.6b-v3", "NVIDIA Parakeet TDT 0.6B v3",
        "Automatische taalherkenning. Kies Nederlands of Engels bij Transcriptietaal voor een vaste taal met Whisper.", "NVIDIA · CC BY 4.0 · ONNX-int8 door sherpa-onnx",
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

    public static IReadOnlyList<SpeechModelOption> Options { get; } = Array.AsReadOnly(new[] { Small, Large, Parakeet });

    public static SpeechModelOption? Find(string? id) =>
        id is null ? Small : Options.FirstOrDefault(option => option.Id == id);
}
