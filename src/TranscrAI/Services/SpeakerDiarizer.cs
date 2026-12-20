using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SherpaOnnx;

namespace TranscrAI.Services;

// The packaged .NET wrapper does not check whether the native constructor
// returned null. Calling its Process on such a handle can terminate the app.
internal sealed partial class SpeakerDiarizer : SafeHandleZeroOrMinusOneIsInvalid
{
    private const string Library = "sherpa-onnx-c-api";
    private SpeakerDiarizer() : base(ownsHandle: true) { }

    internal static SpeakerDiarizer Open(string segmentation, string embedding)
    {
        ParakeetRecognizer.CheckRuntime(); // Same sherpa-onnx library and Android ABI guard.
        // A single ONNX worker limits contention with live transcription. A 3.5 s stride
        // still evaluates overlapping 10 s windows without the default 10-fold overlap.
        const int threads = 1;
        var config = new OfflineSpeakerDiarizationConfig
        {
            Segmentation = new OfflineSpeakerSegmentationModelConfig
            {
                Pyannote = new OfflineSpeakerSegmentationPyannoteModelConfig { Model = null, WindowShiftRatio = .35f },
                NumThreads = threads
            },
            Embedding = new SpeakerEmbeddingExtractorConfig { Model = null, NumThreads = threads },
            Clustering = new FastClusteringConfig { Threshold = .58f },
            MinDurationOn = .20f,
            MinDurationOff = .15f
        };

        // Preserve the package ABI but marshal Windows paths as UTF-8 rather than LPStr.
        var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<OfflineSpeakerDiarizationConfig>());
        try
        {
            Marshal.StructureToPtr(config, ptr, false);
            try
            {
                var seg = ptr + (int)Marshal.OffsetOf<OfflineSpeakerDiarizationConfig>(nameof(config.Segmentation));
                var py = seg + (int)Marshal.OffsetOf<OfflineSpeakerSegmentationModelConfig>(nameof(config.Segmentation.Pyannote));
                var emb = ptr + (int)Marshal.OffsetOf<OfflineSpeakerDiarizationConfig>(nameof(config.Embedding));
                Marshal.WriteIntPtr(py, (int)Marshal.OffsetOf<OfflineSpeakerSegmentationPyannoteModelConfig>(nameof(config.Segmentation.Pyannote.Model)),
                    Marshal.StringToCoTaskMemUTF8(segmentation));
                Marshal.WriteIntPtr(emb, (int)Marshal.OffsetOf<SpeakerEmbeddingExtractorConfig>(nameof(config.Embedding.Model)),
                    Marshal.StringToCoTaskMemUTF8(embedding));
                var engine = new SpeakerDiarizer();
                engine.SetHandle(Create(ptr));
                if (!engine.IsInvalid)
                    return engine;
                engine.Dispose();
                throw new InvalidOperationException("De modellen voor sprekerherkenning konden niet worden geladen.");
            }
            finally { Marshal.DestroyStructure<OfflineSpeakerDiarizationConfig>(ptr); }
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    internal SpeakerTurn[] Process(float[] samples, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (samples.Length == 0)
            return [];

        var result = ProcessNative(this, samples, samples.Length);
        if (result == IntPtr.Zero)
            throw new InvalidOperationException("Sprekerherkenning is niet beschikbaar.");
        try
        {
            token.ThrowIfCancellationRequested();
            var count = Count(result);
            if (count == 0)
                return [];

            var sorted = Sort(result);
            if (sorted == IntPtr.Zero)
                throw new InvalidOperationException("Sprekers konden niet worden ingelezen.");
            try
            {
                // SherpaOnnxOfflineSpeakerDiarizationSegment: start, end, speaker ID and confidence.
                const int size = 3 * sizeof(float) + sizeof(int);
                var duration = TimeSpan.FromSeconds((double)samples.Length / SpeechWindow.SampleRate);
                var ids = new Dictionary<int, int>();
                var turns = new List<SpeakerTurn>(count);
                for (var i = 0; i < count; i++)
                {
                    var item = new OfflineSpeakerDiarizationSegment(sorted + i * size);
                    if (item.Speaker < 0 || !float.IsFinite(item.Start) || !float.IsFinite(item.End))
                        continue;
                    var start = TimeSpan.FromSeconds(Math.Max(0, item.Start));
                    var end = TimeSpan.FromSeconds(item.End);
                    if (end > duration)
                        end = duration;
                    if (start >= end)
                        continue;
                    ids.TryAdd(item.Speaker, ids.Count + 1);
                    turns.Add(new SpeakerTurn(start, end, ids[item.Speaker]));
                }
                return turns.ToArray();
            }
            finally { FreeSegments(sorted); }
        }
        finally { FreeResult(result); }
    }

    protected override bool ReleaseHandle()
    {
        Destroy(handle);
        return true;
    }

    [LibraryImport(Library, EntryPoint = "SherpaOnnxCreateOfflineSpeakerDiarization")]
    private static partial IntPtr Create(IntPtr config);

    [LibraryImport(Library, EntryPoint = "SherpaOnnxDestroyOfflineSpeakerDiarization")]
    private static partial void Destroy(IntPtr handle);

    [LibraryImport(Library, EntryPoint = "SherpaOnnxOfflineSpeakerDiarizationProcess")]
    private static partial IntPtr ProcessNative(SpeakerDiarizer engine, [In] float[] samples, int length);

    [LibraryImport(Library, EntryPoint = "SherpaOnnxOfflineSpeakerDiarizationResultGetNumSegments")]
    private static partial int Count(IntPtr result);

    [LibraryImport(Library, EntryPoint = "SherpaOnnxOfflineSpeakerDiarizationResultSortByStartTime")]
    private static partial IntPtr Sort(IntPtr result);

    [LibraryImport(Library, EntryPoint = "SherpaOnnxOfflineSpeakerDiarizationDestroySegment")]
    private static partial void FreeSegments(IntPtr segments);

    [LibraryImport(Library, EntryPoint = "SherpaOnnxOfflineSpeakerDiarizationDestroyResult")]
    private static partial void FreeResult(IntPtr result);
}
