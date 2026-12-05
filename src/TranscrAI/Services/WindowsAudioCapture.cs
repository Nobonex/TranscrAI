using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace TranscrAI.Services;

public sealed record RecordingSource(AudioEndpoint Device, bool IsSystemAudio)
{
    public string Label => IsSystemAudio ? "Systeemgeluid" : "Microfoon";
}

public sealed record CapturedTrack(string Source, string Device, string? File, long AudioFrames, int SampleRate);

public sealed record CaptureResult(TimeSpan Offset, TimeSpan Duration, CapturedTrack[] Tracks, string? Error);

/// <summary>One continuous interval; a pause closes both WASAPI clients.</summary>
public sealed class CaptureInterval
{
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource<bool> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly double[] _levels;
    private long _start;
    private TimeSpan _offset;

    internal CaptureInterval(RecordingSource[] sources, string? folder, int number, long sessionStart)
    {
        _levels = new double[sources.Length];
        Completion = Task.Run(() => Capture(sources, folder, number, sessionStart));
    }

    public Task<bool> Started => _started.Task;
    public Task<CaptureResult> Completion { get; }
    public TimeSpan Offset => _offset;
    public double GetLevel(int index) => Volatile.Read(ref _levels[index]);
    public TimeSpan Elapsed
    {
        get
        {
            var start = Volatile.Read(ref _start);
            return start == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(start);
        }
    }

    public async Task<CaptureResult> StopAsync()
    {
        _stop.Cancel();
        return await Completion;
    }

    // The caller awaits Completion (including file finalization) before opening another interval.
    internal void Release() => _stop.Dispose();

    private CaptureResult Capture(RecordingSource[] sources, string? folder, int number, long sessionStart)
    {
        var tracks = new List<WasapiTrack>();
        string? error = null;
        RecordingSource? current = null;
        var offset = TimeSpan.Zero;
        var duration = TimeSpan.Zero;
        try
        {
            if (folder is not null)
                Directory.CreateDirectory(folder);

            using var enumerator = new MMDeviceEnumerator();
            foreach (var source in sources)
            {
                current = source;
                var name = source.IsSystemAudio ? "systeemgeluid" : "microfoon";
                tracks.Add(WasapiTrack.Open(enumerator, source, folder, $"{number:D4}-{name}.wav"));
            }

            var start = Stopwatch.GetTimestamp();
            offset = Stopwatch.GetElapsedTime(sessionStart, start);
            _offset = offset;
            foreach (var track in tracks)
            {
                current = track.Source;
                track.Start();
            }

            Volatile.Write(ref _start, start);
            _started.TrySetResult(true);
            var nextFlush = TimeSpan.FromSeconds(1);
            while (!_stop.Token.IsCancellationRequested)
            {
                var elapsed = Stopwatch.GetElapsedTime(start);
                for (var index = 0; index < tracks.Count; index++)
                {
                    var track = tracks[index];
                    current = track.Source;
                    Volatile.Write(ref _levels[index], track.Read(start, elapsed));
                    if (elapsed >= nextFlush)
                        track.CheckAndFlush(elapsed);
                }

                if (elapsed >= nextFlush)
                    nextFlush = elapsed + TimeSpan.FromSeconds(1);

                _stop.Token.WaitHandle.WaitOne(15);
            }

            var end = Stopwatch.GetElapsedTime(start);
            foreach (var track in tracks)
            {
                current = track.Source;
                track.Read(start, end);
                track.PadLoopbackTo(end);
            }
        }
        catch (Exception ex) when (IsCaptureError(ex))
        {
            error = DescribeError(current, ex);
        }
        finally
        {
            duration = Elapsed;
            foreach (var track in tracks)
            {
                try
                {
                    track.Dispose();
                }
                catch (Exception ex) when (IsCaptureError(ex))
                {
                    error ??= DescribeError(track.Source, ex);
                }
            }
            _started.TrySetResult(false);
        }

        return new CaptureResult(offset, duration, tracks.Select(track => track.Result).ToArray(), error);
    }

    private static bool IsCaptureError(Exception error) =>
        error is COMException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException;

    private static string DescribeError(RecordingSource? source, Exception error) => error switch
    {
        IOException => "De opname kon niet verder naar schijf worden geschreven.",
        UnauthorizedAccessException when source is null => "Geen toegang tot de opnamemap.",
        _ when error.HResult == unchecked((int)0x80070005) && source is { IsSystemAudio: false } =>
            "Geen microfoontoegang. Controleer de privacy-instellingen van Windows.",
        _ when source is not null =>
            $"{source.Label} is niet beschikbaar: {source.Device.Name}.",
        _ => "Windows kon de audiobronnen niet openen."
    };
}

public sealed class WindowsAudioCapture
{
    public CaptureInterval Start(RecordingSource[] sources, string? folder, int number, long sessionStart)
    {
        if (sources.Length is < 1 or > 2 || sources.Select(source => source.IsSystemAudio).Distinct().Count() != sources.Length)
            throw new ArgumentException("Kies één apparaat per ingeschakelde bron.", nameof(sources));

        return new CaptureInterval(sources, folder, number, sessionStart);
    }
}

internal sealed class WasapiTrack(
    RecordingSource source, MMDevice device, AudioClient client, WaveFormat format,
    string? file, WaveFileWriter? writer) : IDisposable
{
    private readonly AudioCaptureClient _reader = client.AudioCaptureClient;
    private readonly byte[] _silence = CreateSilence(format);
    private readonly WaveFormatEncoding _encoding =
        format is WaveFormatExtensible extended ? extended.ToStandardWaveFormat().Encoding : format.Encoding;
    private byte[] _buffer = new byte[client.BufferSize * format.BlockAlign];
    private long _frames;
    private long _receivedFrames;
    private TimeSpan _lastPacketAt;
    private static readonly TimeSpan LoopbackBuffer = TimeSpan.FromMilliseconds(250);

    public RecordingSource Source { get; } = source;
    public CapturedTrack Result => new(Source.Label, Source.Device.Name, file, _receivedFrames, format.SampleRate);

    public static WasapiTrack Open(MMDeviceEnumerator enumerator, RecordingSource source, string? folder, string name)
    {
        var device = enumerator.GetDevice(source.Device.Id);
        AudioClient? client = null;
        WaveFileWriter? writer = null;
        try
        {
            if (device.State != DeviceState.Active)
                throw new InvalidOperationException("The selected endpoint is inactive.");

            client = device.AudioClient;
            var format = client.MixFormat;
            var flags = source.IsSystemAudio ? AudioClientStreamFlags.Loopback : 0;
            client.Initialize(AudioClientShareMode.Shared, flags, TimeSpan.FromMilliseconds(150).Ticks,
                0, format, Guid.Empty);
            if (folder is not null)
                writer = new WaveFileWriter(Path.Combine(folder, name), format);

            return new WasapiTrack(source, device, client, format, folder is null ? null : name, writer);
        }
        catch
        {
            try { writer?.Dispose(); }
            finally { client?.Dispose(); device.Dispose(); }
            throw;
        }
    }

    public void Start() => client.Start();

    public double Read(long start, TimeSpan elapsed)
    {
        double peak = 0;
        // WASAPI may deliver no packets while a loopback endpoint is silent.
        // Use the shared QPC timeline to preserve silence before or between packets.
        while (_reader.GetNextPacketSize() > 0)
        {
            var pointer = _reader.GetBuffer(out var frames, out var flags, out _, out var qpcTicks);
            var length = frames * format.BlockAlign;
            var silent = (flags & AudioClientBufferFlags.Silent) != 0;
            try
            {
                if (!silent)
                {
                    if (length > _buffer.Length)
                        Array.Resize(ref _buffer, length);
                    Marshal.Copy(pointer, _buffer, 0, length);
                }
            }
            finally
            {
                _reader.ReleaseBuffer(frames);
            }

            if (!silent)
                peak = Math.Max(peak, MeasurePeak(_buffer.AsSpan(0, length)));

            if (writer is not null)
            {
                var packetOffset = TimeSpan.FromTicks(qpcTicks) - Stopwatch.GetElapsedTime(0, start);
                var missing = (long)(packetOffset.TotalSeconds * format.SampleRate) - _frames;
                if (missing > format.SampleRate / 50 && packetOffset <= elapsed &&
                    (flags & AudioClientBufferFlags.TimestampError) == 0)
                    WriteSilence(missing);

                if (silent)
                    WriteSilence(frames);
                else
                {
                    writer.Write(_buffer, 0, length);
                    _frames += frames;
                }
            }
            _receivedFrames += frames;
            _lastPacketAt = elapsed;
        }

        return peak;
    }

    public void CheckAndFlush(TimeSpan elapsed)
    {
        if (device.State != DeviceState.Active)
            throw new InvalidOperationException("The selected endpoint disconnected.");

        if (elapsed - _lastPacketAt > LoopbackBuffer)
            PadLoopbackTo(elapsed - LoopbackBuffer);
        writer?.Flush();
    }

    public void PadLoopbackTo(TimeSpan elapsed)
    {
        if (writer is null || !Source.IsSystemAudio)
            return;
        var missing = (long)(elapsed.TotalSeconds * format.SampleRate) - _frames;
        if (missing > 0)
            WriteSilence(missing);
    }

    public void Dispose()
    {
        try
        {
            client.Stop();
        }
        finally
        {
            try { writer?.Dispose(); }
            finally { client.Dispose(); device.Dispose(); }
        }
    }

    private void WriteSilence(long frames)
    {
        var bytes = frames * format.BlockAlign;
        while (bytes > 0)
        {
            var chunk = (int)Math.Min(bytes, _silence.Length);
            writer!.Write(_silence, 0, chunk);
            bytes -= chunk;
        }
        _frames += frames;
    }

    private static byte[] CreateSilence(WaveFormat format)
    {
        var silence = new byte[format.BlockAlign * 4096];
        if (format.BitsPerSample == 8)
            Array.Fill(silence, (byte)128);
        return silence;
    }

    private double MeasurePeak(ReadOnlySpan<byte> data)
    {
        double peak = 0;
        var bytesPerSample = format.BitsPerSample / 8;
        for (var i = 0; i + bytesPerSample <= data.Length; i += bytesPerSample)
        {
            var sample = data[i..];
            var value = bytesPerSample switch
            {
                1 => (sample[0] - 128) / 128d,
                2 => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768d,
                3 => ((sample[0] | sample[1] << 8 | sample[2] << 16) << 8) / 2147483648d,
                4 when _encoding == WaveFormatEncoding.IeeeFloat => BinaryPrimitives.ReadSingleLittleEndian(sample),
                4 => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2147483648d,
                _ => 0
            };
            if (double.IsFinite(value))
                peak = Math.Max(peak, Math.Abs(value));
        }
        return Math.Min(1, peak);
    }
}
