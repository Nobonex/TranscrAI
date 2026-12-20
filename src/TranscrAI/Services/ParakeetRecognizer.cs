using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SherpaOnnx;

namespace TranscrAI.Services;

internal sealed partial class ParakeetRecognizer : SafeHandleZeroOrMinusOneIsInvalid
{
    private const string Library = "sherpa-onnx-c-api";

    private ParakeetRecognizer() : base(ownsHandle: true) { }

    internal static void CheckOnnxArchitecture()
    {
#if ANDROID
        // The x64 emulator's native bridge can crash while initializing the arm64 ONNX library.
        // Normal installs on that emulator use the x64 ABI shipped in the same APK.
        if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 &&
            Android.OS.Build.SupportedAbis?.FirstOrDefault() == "x86_64")
            throw new PlatformNotSupportedException("Installeer op deze emulator de x64-uitvoering van TranscrAI.");
#endif
    }

    public static void CheckRuntime()
    {
        CheckOnnxArchitecture();
        if (GetVersion() == IntPtr.Zero)
            throw new InvalidOperationException("De lokale Parakeet-engine is niet beschikbaar op dit apparaat.");
    }

    public static ParakeetRecognizer Load(string folder, int threads)
    {
        var config = new OfflineRecognizerConfig
        {
            FeatConfig = new FeatureConfig { SampleRate = LocalTranscription.SampleRate, FeatureDim = 80 },
            ModelConfig = new OfflineModelConfig
            {
                Transducer = new OfflineTransducerModelConfig { Encoder = null, Decoder = null, Joiner = null },
                Tokens = null,
                ModelType = "nemo_transducer",
                Provider = "cpu",
                NumThreads = threads
            }
        };

        // Keep the package's C struct layout, but supply UTF-8 paths. Its LPStr fields
        // would otherwise use the Windows ANSI code page and lose characters in profile paths.
        var buffer = Marshal.AllocHGlobal(Marshal.SizeOf<OfflineRecognizerConfig>());
        try
        {
            Marshal.StructureToPtr(config, buffer, fDeleteOld: false);
            try
            {
                var model = buffer + (int)Marshal.OffsetOf<OfflineRecognizerConfig>(nameof(config.ModelConfig));
                var transducer = model + (int)Marshal.OffsetOf<OfflineModelConfig>(nameof(config.ModelConfig.Transducer));
                WritePath<OfflineModelConfig>(model, nameof(config.ModelConfig.Tokens), Path.Combine(folder, "tokens.txt"));
                WritePath<OfflineTransducerModelConfig>(transducer, nameof(config.ModelConfig.Transducer.Encoder),
                    Path.Combine(folder, "encoder.int8.onnx"));
                WritePath<OfflineTransducerModelConfig>(transducer, nameof(config.ModelConfig.Transducer.Decoder),
                    Path.Combine(folder, "decoder.int8.onnx"));
                WritePath<OfflineTransducerModelConfig>(transducer, nameof(config.ModelConfig.Transducer.Joiner),
                    Path.Combine(folder, "joiner.int8.onnx"));

                var recognizer = new ParakeetRecognizer();
                recognizer.SetHandle(Create(buffer));
                if (!recognizer.IsInvalid)
                    return recognizer;
                recognizer.Dispose();
                throw new InvalidOperationException("Parakeet kon niet worden geladen.");
            }
            finally
            {
                // Frees the LPStr fields, including the four replacement CoTaskMem strings.
                Marshal.DestroyStructure<OfflineRecognizerConfig>(buffer);
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static void WritePath<T>(IntPtr buffer, string field, string path) where T : struct =>
        Marshal.WriteIntPtr(buffer, (int)Marshal.OffsetOf<T>(field), Marshal.StringToCoTaskMemUTF8(path));

    public OfflineStream CreateStream()
    {
        var stream = CreateStream(this);
        return stream != IntPtr.Zero ? new OfflineStream(stream) :
            throw new InvalidOperationException("De Parakeet-audiostroom kon niet worden geopend.");
    }

    public void Decode(OfflineStream stream)
    {
        Decode(this, stream.Handle);
        GC.KeepAlive(stream);
    }

    protected override bool ReleaseHandle()
    {
        Destroy(handle);
        return true;
    }

    [LibraryImport(Library, EntryPoint = "SherpaOnnxCreateOfflineRecognizer")]
    private static partial IntPtr Create(IntPtr config);

    [LibraryImport(Library, EntryPoint = "SherpaOnnxGetVersionStr")]
    private static partial IntPtr GetVersion();

    [LibraryImport(Library, EntryPoint = "SherpaOnnxDestroyOfflineRecognizer")]
    private static partial void Destroy(IntPtr recognizer);

    [LibraryImport(Library, EntryPoint = "SherpaOnnxCreateOfflineStream")]
    private static partial IntPtr CreateStream(ParakeetRecognizer recognizer);

    [LibraryImport(Library, EntryPoint = "SherpaOnnxDecodeOfflineStream")]
    private static partial void Decode(ParakeetRecognizer recognizer, IntPtr stream);
}
