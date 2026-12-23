using System.Runtime.InteropServices;

namespace TranscrAI.Services;

// Runs only in the --voxtral child. Its private ggml build must not share a
// process with LLamaSharp. Model weights are shared; decoder state is per WAV.
internal static class VoxtralWorker
{
    internal static int Run(string path)
    {
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(VoxtralWorker).Assembly, (name, assembly, _) =>
                name == VoxtralRuntime.Library ? NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "Voxtral", "transcribe.dll"),
                    assembly, DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32) : 0);
            VoxtralRuntime.CheckRuntime();
            using var runtime = new VoxtralRuntime(path);
            using var input = new BinaryReader(Console.OpenStandardInput());
            using var output = new BinaryWriter(Console.OpenStandardOutput());
            output.Write(runtime.BackendName);
            output.Flush();
            var audio = new float[SpeechWindow.MaxSamples];
            while (true)
            {
                var id = input.ReadInt64();
                if (id < 0)
                    return 0;
                var count = input.ReadInt32();
                if ((uint)count > audio.Length || (id == 0 && count == 0))
                    throw new InvalidDataException();
                var pcm = audio.AsSpan(0, count);
                input.BaseStream.ReadExactly(MemoryMarshal.AsBytes(pcm));
                output.Write(runtime.Process(id, pcm));
                output.Flush();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or DllNotFoundException or
            EntryPointNotFoundException or BadImageFormatException or OutOfMemoryException or InvalidDataException)
        {
            return 1;
        }
    }
}
