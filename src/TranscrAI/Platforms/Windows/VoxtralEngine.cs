using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TranscrAI.Services;

// LocalTranscription serializes requests on a background thread. One child
// keeps the model resident and exchanges only PCM and UTF-8 over private pipes.
internal sealed class VoxtralEngine : LocalSpeechEngine
{
    private readonly string _model;
    private Process? _process;
    private BinaryReader? _reader;
    private BinaryWriter? _writer;
    private bool _cpu;
    internal string Backend { get; private set; } = "";

    internal static void CheckRuntime()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            !File.Exists(Path.Combine(AppContext.BaseDirectory, "Voxtral", "transcribe.dll")))
            throw new PlatformNotSupportedException("Voxtral vereist de Windows x64-versie van TranscrAI met transcribe.cpp.");
    }

    internal VoxtralEngine(string model, CancellationToken token)
    {
        _model = model;
        Exchange(-1, default, token); // Start and read the backend handshake only.
    }

    public override Task RecognizeAsync(ReadOnlyMemory<float> samples, string language, Vocabulary vocabulary,
        Action<TimeSpan, TimeSpan, string> publish, CancellationToken token, long trackId = 0,
        bool conversation = false)
    {
        if (language != "auto")
            throw new InvalidOperationException("Voxtral herkent de taal automatisch.");
        var text = Exchange(trackId, samples.Span, token);
        publish(TimeSpan.Zero, TimeSpan.FromSeconds((double)samples.Length / SpeechWindow.SampleRate), text);
        return Task.CompletedTask;
    }

    public override string FinishTrack(long trackId, CancellationToken token) =>
        Exchange(trackId, default, token);

    private void Start()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();
        using var errors = File.OpenNullHandle();
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "TranscrAI.exe"))
        {
            ArgumentList = { "--voxtral", _model },
            CreateNoWindow = true,
            KillOnParentExit = true,
            InheritedHandles = [],
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardErrorHandle = errors
        };
        info.Environment.Remove("GGML_BACKEND_PATH");
        if (_cpu)
            info.Environment["TRANSCRIBE_BACKENDS"] = "cpu";
        _process = Process.Start(info)!;
        _reader = new BinaryReader(_process.StandardOutput.BaseStream);
        _writer = new BinaryWriter(_process.StandardInput.BaseStream);
    }

    private string Exchange(long id, ReadOnlySpan<float> pcm, CancellationToken token)
    {
        // A GPU driver can fail at first inference as well as during model load.
        // Retry only the uncommitted window, once, in a fresh CPU-only process.
        while (true)
        {
            token.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            try
            {
                if (_process is null)
                    Start();
                using var registration = timeout.Token.Register(static state =>
                {
                    try { ((Process)state!).Kill(); }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
                }, _process);
                if (Backend.Length == 0)
                    Backend = _reader!.ReadString();
                if (id < 0)
                    return "";
                _writer!.Write(id);
                _writer.Write(pcm.Length);
                _writer.Write(MemoryMarshal.AsBytes(pcm));
                _writer.Flush();
                return _reader!.ReadString();
            }
            catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException or FormatException)
            {
                Dispose();
                token.ThrowIfCancellationRequested();
                if (_cpu || (pcm.IsEmpty && id >= 0))
                    throw new InvalidOperationException("Voxtral is onderbroken. Probeer opnieuw of kies een ander model.", ex);
                _cpu = true;
            }
        }
    }

    public override void Dispose()
    {
        if (_process is not { } process)
            return;
        try
        {
            if (!process.HasExited)
            {
                try { _writer?.Write(-1L); _writer?.Flush(); }
                catch (IOException) { }
                process.SafeHandle.WaitForExitOrKillOnTimeout(TimeSpan.FromSeconds(2));
            }
        }
        finally
        {
            _reader?.Dispose();
            // A failed write can leave buffered PCM. Closing the pipe then
            // flushes it again, even if the worker has already exited.
            try { _writer?.Dispose(); }
            catch (IOException) { }
            process.Dispose();
            _process = null;
            _reader = null;
            _writer = null;
            Backend = "";
        }
    }
}
