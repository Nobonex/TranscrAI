namespace TranscrAI.Services;

public sealed record AudioEndpoint(string Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record AudioDeviceList(IReadOnlyList<AudioEndpoint> Endpoints, string? DefaultId);

public sealed record RecordingDevices(AudioDeviceList Microphones, AudioDeviceList Outputs);

public sealed record RecordingSource(AudioEndpoint Device, bool IsSystemAudio)
{
    public static string OutputLabel => OperatingSystem.IsAndroid() ? "App-audio" : "Systeemgeluid";
    public string Label => IsSystemAudio ? OutputLabel : "Microfoon";

    public string TrackFile(int number) => $"{number:D4}-{(IsSystemAudio ? "systeemgeluid" : "microfoon")}.wav";
}

public sealed record CapturedTrack(string Source, string Device, string? File, long AudioFrames, int SampleRate);

public sealed record CaptureResult(TimeSpan Offset, TimeSpan Duration, CapturedTrack[] Tracks, string? Error);

public interface IAudioDevices
{
    Task<RecordingDevices> ListAsync();
}

public interface IAudioCapture
{
    Task<ICaptureInterval> StartAsync(RecordingSource[] sources, string? folder, int number, long sessionStart);
    void EndSession();
}

public interface ICaptureInterval : IDisposable
{
    Task<bool> Started { get; }
    Task<CaptureResult> Completion { get; }
    TimeSpan Offset { get; }
    TimeSpan Elapsed { get; }
    double GetLevel(int index);
    Task<CaptureResult> StopAsync();
}
