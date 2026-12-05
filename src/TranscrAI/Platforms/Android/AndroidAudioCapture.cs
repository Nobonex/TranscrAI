using Android.Content;
using Android.Media;
using Android.Media.Projection;
using NAudio.Wave;
using System.Diagnostics;

namespace TranscrAI.Services;

internal sealed class AndroidAudioDevices : IAudioDevices
{
    public Task<RecordingDevices> ListAsync() => Task.FromResult(new RecordingDevices(
        new([new("mic", "Microfoon van Android")], "mic"),
        new([new("media", "Toegestane media")], "media")));
}

internal sealed class AndroidAudioCapture : IAudioCapture
{
    private RecordingService? _service;
    private long _sessionStart;

    public async Task<ICaptureInterval> StartAsync(RecordingSource[] sources, string? folder, int number, long sessionStart)
    {
        var microphone = sources.Any(source => !source.IsSystemAudio);
        var playback = sources.Any(source => source.IsSystemAudio);
        if (await Permissions.RequestAsync<Permissions.Microphone>() != PermissionStatus.Granted)
            throw new InvalidOperationException("Geef TranscrAI microfoontoegang in Android-instellingen. Android vereist dit ook voor app-audio.");

        if (_service is null || _service.IsStopped || _service.IncludesMicrophone != microphone ||
            (_service.Projection is not null) != playback)
        {
            Intent? consent = null;
            if (playback)
            {
                var activity = (MainActivity)Platform.CurrentActivity!;
                using var manager = (MediaProjectionManager)activity.GetSystemService(Context.MediaProjectionService)!;
                using var request = manager.CreateScreenCaptureIntent();
                consent = await activity.RequestAsync(request);
                if (consent is null)
                    throw new InvalidOperationException("App-audio is niet toegestaan. Kies alleen microfoon of probeer opnieuw.");
            }
            using (consent)
            {
                EndSession();
                _service = await RecordingService.StartAsync(microphone, consent);
            }
        }
        if (number == 1)
            _sessionStart = Stopwatch.GetTimestamp();
        return new AndroidCaptureInterval(_service, sources, folder, number, _sessionStart);
    }

    public void EndSession()
    {
        _service?.Close();
        _service = null;
    }
}

internal sealed class AndroidCaptureInterval : ICaptureInterval
{
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource<bool> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly double[] _levels;
    private long _start;

    public AndroidCaptureInterval(RecordingService service, RecordingSource[] sources, string? folder, int number, long sessionStart)
    {
        _levels = new double[sources.Length];
        Completion = Task.Run(() => Capture(service, sources, folder, number, sessionStart));
    }

    public Task<bool> Started => _started.Task;
    public Task<CaptureResult> Completion { get; }
    public TimeSpan Offset { get; private set; }
    public TimeSpan Elapsed => Volatile.Read(ref _start) is var start && start != 0 ? Stopwatch.GetElapsedTime(start) : TimeSpan.Zero;
    public double GetLevel(int index) => Volatile.Read(ref _levels[index]);

    public Task<CaptureResult> StopAsync()
    {
        _stop.Cancel();
        return Completion;
    }

    public void Dispose() => _stop.Dispose();

    private CaptureResult Capture(RecordingService service, RecordingSource[] sources, string? folder, int number, long sessionStart)
    {
        var tracks = new List<AndroidTrack>(sources.Length);
        string? error = null;
        TimeSpan duration;
        try
        {
            if (folder is not null)
                Directory.CreateDirectory(folder);
            foreach (var source in sources)
                tracks.Add(AndroidTrack.Open(source, service.Projection, folder, source.TrackFile(number)));
            var start = Stopwatch.GetTimestamp();
            Offset = Stopwatch.GetElapsedTime(sessionStart, start);
            foreach (var track in tracks)
                track.Start();
            Volatile.Write(ref _start, start);
            _started.TrySetResult(true);

            var lastFlush = TimeSpan.Zero;
            while (!_stop.IsCancellationRequested)
            {
                if (service.IsStopped)
                    throw new InvalidOperationException("Android heeft de audiotoestemming ingetrokken. Kies bronnen om verder te gaan.");
                for (var index = 0; index < tracks.Count; index++)
                    Volatile.Write(ref _levels[index], tracks[index].Read());
                if (Elapsed - lastFlush >= TimeSpan.FromSeconds(1))
                {
                    foreach (var track in tracks)
                        track.Flush();
                    lastFlush = Elapsed;
                }
                _stop.Token.WaitHandle.WaitOne(15);
            }
            foreach (var track in tracks)
                track.Read();
        }
        catch (InvalidOperationException ex) { error = ex.Message; }
        catch (Exception ex) when (ex is Java.Lang.Exception or IOException or UnauthorizedAccessException)
        { error = "De opname is onderbroken. Controleer de audiotoestemming en vrije opslag."; }
        finally
        {
            duration = Elapsed;
            foreach (var track in tracks)
            {
                try { track.Dispose(); }
                catch (Exception ex) when (ex is Java.Lang.Exception or IOException or UnauthorizedAccessException)
                { error ??= "De audiobestanden konden niet volledig worden afgesloten."; }
            }
            _started.TrySetResult(false);
        }
        return new CaptureResult(Offset, duration, tracks.Select(track => track.Result).ToArray(), error);
    }
}

file sealed class AndroidTrack(RecordingSource source, AudioRecord recorder, string? file, WaveFileWriter? writer) : IDisposable
{
    private const int Rate = 48000;
    private readonly short[] _samples = new short[4096];
    private readonly byte[] _bytes = new byte[8192];
    private long _frames;
    private bool _started;

    public CapturedTrack Result => new(source.Label, source.Device.Name, file, _frames, Rate);

    public static AndroidTrack Open(RecordingSource source, MediaProjection? projection, string? folder, string name)
    {
        using var formatBuilder = new AudioFormat.Builder();
        formatBuilder.SetSampleRate(Rate);
        formatBuilder.SetChannelMask((ChannelOut)ChannelIn.Mono);
        formatBuilder.SetEncoding(Encoding.Pcm16bit);
        using var format = formatBuilder.Build() ?? throw new InvalidOperationException("Android ondersteunt het opnameformaat niet.");
        var minimum = AudioRecord.GetMinBufferSize(Rate, ChannelIn.Mono, Encoding.Pcm16bit);
        if (minimum <= 0)
            throw new InvalidOperationException($"{source.Label} is niet beschikbaar.");
        using var builder = new AudioRecord.Builder();
        builder.SetAudioFormat(format);
        builder.SetBufferSizeInBytes(Math.Max(minimum, Rate));
        if (source.IsSystemAudio)
        {
            if (projection is null)
                throw new InvalidOperationException("Android-toestemming voor app-audio ontbreekt.");
            using var playback = new AudioPlaybackCaptureConfiguration.Builder(projection)
                .AddMatchingUsage(AudioUsageKind.Media).AddMatchingUsage(AudioUsageKind.Game)
                .AddMatchingUsage(AudioUsageKind.Unknown).Build();
            builder.SetAudioPlaybackCaptureConfig(playback);
        }
        else
            builder.SetAudioSource(AudioSource.Mic);
        var recorder = builder.Build() ?? throw new InvalidOperationException($"{source.Label} is niet beschikbaar.");
        try
        {
            if (recorder.State != State.Initialized)
                throw new InvalidOperationException($"{source.Label} is niet beschikbaar.");
            var writer = folder is null ? null : new WaveFileWriter(Path.Combine(folder, name), new WaveFormat(Rate, 16, 1));
            return new AndroidTrack(source, recorder, writer is null ? null : name, writer);
        }
        catch
        {
            try { recorder.Release(); }
            finally { recorder.Dispose(); }
            throw;
        }
    }

    public void Start()
    {
        recorder.StartRecording();
        _started = recorder.RecordingState == RecordState.Recording;
        if (!_started)
            throw new InvalidOperationException($"{source.Label} kon niet worden gestart.");
    }

    public double Read()
    {
        var count = recorder.Read(_samples, 0, _samples.Length, (int)AudioRecordReadOptions.NonBlocking);
        if (count < 0 || recorder.RecordingState != RecordState.Recording)
            throw new InvalidOperationException($"{source.Label} is onderbroken. Controleer de Android-toestemming.");
        if (count == 0)
            return 0;
        var peak = 0;
        for (var index = 0; index < count; index++)
            peak = Math.Max(peak, Math.Abs((int)_samples[index]));
        if (writer is not null)
        {
            Buffer.BlockCopy(_samples, 0, _bytes, 0, count * sizeof(short));
            writer.Write(_bytes, 0, count * sizeof(short));
        }
        _frames += count;
        return peak / 32768d;
    }

    public void Flush() => writer?.Flush();

    public void Dispose()
    {
        try
        {
            if (_started)
                recorder.Stop();
        }
        finally
        {
            try { writer?.Dispose(); }
            finally
            {
                try { recorder.Release(); }
                finally { recorder.Dispose(); }
            }
        }
    }
}
