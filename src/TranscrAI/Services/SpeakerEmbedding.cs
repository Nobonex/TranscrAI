using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SherpaOnnx;

namespace TranscrAI.Services;

// sherpa-onnx 2.0.4. As with SpeakerDiarizer, check the native handle before use
// and pass UTF-8 paths, including on Windows with a non-ASCII profile name.
internal sealed partial class SpeakerEmbedding : SafeHandleZeroOrMinusOneIsInvalid
{
    private const string Library = "sherpa-onnx-c-api";
    private SpeakerEmbedding() : base(ownsHandle: true) { }

    [StructLayout(LayoutKind.Sequential)]
    private struct Config
    {
        internal nint Model;
        internal int Threads;
        internal int Debug;
        internal nint Provider;
    }

    internal static SpeakerEmbedding Open(string path)
    {
        ParakeetRecognizer.CheckRuntime();
        var config = new Config { Model = Marshal.StringToCoTaskMemUTF8(path), Threads = 1 };
        try
        {
            var extractor = new SpeakerEmbedding();
            extractor.SetHandle(Create(in config));
            if (!extractor.IsInvalid)
                return extractor;
            extractor.Dispose();
            throw new InvalidOperationException("Het stemmodel kon niet worden geladen.");
        }
        finally { Marshal.FreeCoTaskMem(config.Model); }
    }

    internal float[]? Extract(float[] samples)
    {
        var handle = CreateStream(this);
        if (handle == 0)
            return null;
        using var stream = new OnlineStream(handle);
        stream.AcceptWaveform(SpeechWindow.SampleRate, samples);
        stream.InputFinished();
        var size = Dimension(this);
        if (size is < 1 or > 4096 || IsReady(this, stream.Handle) == 0)
            return null;
        var vector = Compute(this, stream.Handle);
        if (vector == 0)
            return null;
        try
        {
            var result = new float[size];
            Marshal.Copy(vector, result, 0, size);
            return result;
        }
        finally { FreeVector(vector); }
    }

    protected override bool ReleaseHandle()
    {
        Destroy(handle);
        return true;
    }

    [LibraryImport(Library, EntryPoint = "SherpaOnnxCreateSpeakerEmbeddingExtractor")]
    private static partial nint Create(in Config config);
    [LibraryImport(Library, EntryPoint = "SherpaOnnxDestroySpeakerEmbeddingExtractor")]
    private static partial void Destroy(nint extractor);
    [LibraryImport(Library, EntryPoint = "SherpaOnnxSpeakerEmbeddingExtractorDim")]
    private static partial int Dimension(SpeakerEmbedding extractor);
    [LibraryImport(Library, EntryPoint = "SherpaOnnxSpeakerEmbeddingExtractorCreateStream")]
    private static partial nint CreateStream(SpeakerEmbedding extractor);
    [LibraryImport(Library, EntryPoint = "SherpaOnnxSpeakerEmbeddingExtractorIsReady")]
    private static partial int IsReady(SpeakerEmbedding extractor, nint stream);
    [LibraryImport(Library, EntryPoint = "SherpaOnnxSpeakerEmbeddingExtractorComputeEmbedding")]
    private static partial nint Compute(SpeakerEmbedding extractor, nint stream);
    [LibraryImport(Library, EntryPoint = "SherpaOnnxSpeakerEmbeddingExtractorDestroyEmbedding")]
    private static partial void FreeVector(nint vector);
}
