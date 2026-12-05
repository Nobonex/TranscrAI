using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace TranscrAI.Services;

public sealed record AudioEndpoint(string Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record AudioDeviceList(IReadOnlyList<AudioEndpoint> Endpoints, string? DefaultId);

public sealed record RecordingDevices(AudioDeviceList Microphones, AudioDeviceList Outputs);

public sealed class WindowsAudioDevices
{
    public Task<RecordingDevices> ListAsync() => Task.Run(() =>
    {
        using var enumerator = new MMDeviceEnumerator();
        return new RecordingDevices(
            List(enumerator, DataFlow.Capture),
            List(enumerator, DataFlow.Render));
    });

    private static AudioDeviceList List(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        var endpoints = new List<AudioEndpoint>();
        foreach (var endpoint in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            using (endpoint)
                endpoints.Add(new AudioEndpoint(endpoint.ID, endpoint.FriendlyName));
        }

        return new AudioDeviceList(
            endpoints.OrderBy(endpoint => endpoint.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            GetDefaultId(enumerator, flow));
    }

    private static string? GetDefaultId(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        const int noDefaultEndpoint = unchecked((int)0x80070490);
        try
        {
            using var endpoint = enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            return endpoint.ID;
        }
        catch (COMException ex) when (ex.HResult == noDefaultEndpoint)
        {
            return null;
        }
    }
}
