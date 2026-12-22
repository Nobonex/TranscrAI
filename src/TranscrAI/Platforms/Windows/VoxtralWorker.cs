using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TranscrAI.Services;

// Runs only in the --voxtral child. Its private ggml build must not share a
// process with LLamaSharp. Model weights are shared; decoder state is per WAV.
internal static partial class VoxtralWorker
{
    private const string Library = "transcribe";

    internal static int Run(string path)
    {
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(VoxtralWorker).Assembly, (name, assembly, _) =>
                name == Library ? NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "Voxtral", "transcribe.dll"),
                    assembly, DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32) : 0);
            Check(InitBackends());
            Check(LoadModel(path, 0, out var model));
            using (model)
            using (var input = new BinaryReader(Console.OpenStandardInput()))
            using (var output = new BinaryWriter(Console.OpenStandardOutput()))
            {
                output.Write(Marshal.PtrToStringUTF8(Backend(model)) ?? "auto");
                output.Flush();
                Serve(model, input, output);
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or DllNotFoundException or
            EntryPointNotFoundException or BadImageFormatException or OutOfMemoryException or InvalidDataException)
        {
            return 1;
        }
    }

    private static void Serve(Model model, BinaryReader input, BinaryWriter output)
    {
        var streams = new Dictionary<long, Decoder>();
        var audio = new float[SpeechWindow.MaxSamples];
        try
        {
            while (true)
            {
                var id = input.ReadInt64();
                if (id < 0)
                    return;
                var count = input.ReadInt32();
                if ((uint)count > audio.Length || (id == 0 && count == 0))
                    throw new InvalidDataException();
                var pcm = audio.AsSpan(0, count);
                input.BaseStream.ReadExactly(MemoryMarshal.AsBytes(pcm));
                var text = "";
                if (id == 0) // Independent second pass for overlapping speakers.
                {
                    Check(NewSession(model, 0, out var session));
                    using (session)
                    {
                        Check(Recognize(session, pcm, count, 0));
                        text = Marshal.PtrToStringUTF8(FullText(session)) ?? "";
                    }
                }
                else if (count == 0)
                {
                    if (streams.Remove(id, out var closed))
                        using (closed) text = closed.Finish();
                }
                else
                {
                    if (!streams.TryGetValue(id, out var decoder))
                    {
                        // At most two active tracks. An abandoned dictation must
                        // never retain another decoder for every new recording.
                        if (streams.Count == 2)
                        {
                            var oldest = streams.Keys.Min();
                            streams[oldest].Dispose();
                            streams.Remove(oldest);
                        }
                        streams[id] = decoder = new Decoder(model);
                    }
                    text = decoder.Feed(pcm);
                    // Bound retained audio and accumulated hypotheses on long calls.
                    // Only renew the context between complete passages.
                    if (decoder.Samples >= 120 * SpeechWindow.SampleRate)
                    {
                        text += decoder.Finish();
                        decoder.Dispose();
                        streams.Remove(id);
                    }
                }
                output.Write(text);
                output.Flush();
            }
        }
        finally
        {
            foreach (var decoder in streams.Values)
                decoder.Dispose();
        }
    }

    private sealed class Decoder : IDisposable
    {
        // Silero omits most of the gap between passages. Supply enough quiet
        // frames to drain the default 480 ms lookahead before stamping a passage.
        private static readonly float[] Quiet = new float[SpeechWindow.SampleRate];
        private readonly Session _session;
        private int _published;
        internal int Samples { get; private set; }

        internal Decoder(Model model)
        {
            Check(NewSession(model, 0, out _session));
            try
            {
                // One hypothesis per complete speech window. The library default
                // waits for three agreeing updates, spanning several passages.
                var options = new StreamOptions { Size = (ulong)Marshal.SizeOf<StreamOptions>(), Agreement = 1 };
                Check(Begin(_session, 0, in options));
            }
            catch { _session.Dispose(); throw; }
        }

        internal string Feed(ReadOnlySpan<float> pcm)
        {
            Check(Send(_session, pcm, pcm.Length, 0));
            Check(Send(_session, Quiet, Quiet.Length, 0));
            Samples += pcm.Length + Quiet.Length;
            return ReadNewText();
        }

        internal string Finish()
        {
            Check(End(_session, 0));
            return ReadNewText();
        }

        private string ReadNewText()
        {
            var snapshot = new StreamText { Size = (ulong)Marshal.SizeOf<StreamText>() };
            Check(GetText(_session, ref snapshot));
            // Committed UTF-8 bytes are append-only and borrowed until the next feed.
            int length = checked((int)snapshot.CommittedBytes);
            if (length == _published)
                return "";
            string text = Marshal.PtrToStringUTF8(snapshot.Committed + _published, length - _published)!;
            _published = length;
            return text;
        }

        public void Dispose() => _session.Dispose();
    }

    private static void Check(int status)
    {
        if (status != 0)
            throw new InvalidOperationException($"Voxtral: {status}");
    }

    // transcribe.cpp v0.6.0/include/transcribe.h (Windows x64)
    [StructLayout(LayoutKind.Sequential)]
    private struct StreamOptions
    {
        public ulong Size;
        public nint Family;
        public int CommitPolicy;
        public uint Agreement;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StreamText
    {
        public ulong Size;
        public nint Full;
        public ulong FullBytes;
        public nint Committed;
        public ulong CommittedBytes;
        public nint Tentative;
        public ulong TentativeBytes, TentativeStart;
    }

    private sealed class Model() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() { FreeModel(handle); return true; }
    }

    private sealed class Session() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() { FreeSession(handle); return true; }
    }

    [LibraryImport(Library, EntryPoint = "transcribe_init_backends_default")]
    private static partial int InitBackends();
    [LibraryImport(Library, EntryPoint = "transcribe_model_load_file", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LoadModel(string path, nint options, out Model model);
    [LibraryImport(Library, EntryPoint = "transcribe_model_backend")]
    private static partial nint Backend(Model model);
    [LibraryImport(Library, EntryPoint = "transcribe_model_free")]
    private static partial void FreeModel(nint model);
    [LibraryImport(Library, EntryPoint = "transcribe_session_init")]
    private static partial int NewSession(Model model, nint options, out Session session);
    [LibraryImport(Library, EntryPoint = "transcribe_session_free")]
    private static partial void FreeSession(nint session);
    [LibraryImport(Library, EntryPoint = "transcribe_run")]
    private static partial int Recognize(Session session, ReadOnlySpan<float> pcm, int count, nint options);
    [LibraryImport(Library, EntryPoint = "transcribe_full_text")]
    private static partial nint FullText(Session session);
    [LibraryImport(Library, EntryPoint = "transcribe_stream_begin")]
    private static partial int Begin(Session session, nint runOptions, in StreamOptions options);
    [LibraryImport(Library, EntryPoint = "transcribe_stream_feed")]
    private static partial int Send(Session session, ReadOnlySpan<float> pcm, int count, nint update);
    [LibraryImport(Library, EntryPoint = "transcribe_stream_finalize")]
    private static partial int End(Session session, nint update);
    [LibraryImport(Library, EntryPoint = "transcribe_stream_get_text")]
    private static partial int GetText(Session session, ref StreamText snapshot);
}
