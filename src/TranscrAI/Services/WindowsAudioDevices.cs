using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace TranscrAI.Services;

public sealed class WindowsAudioDevices : IAudioDevices
{
    public Task<RecordingDevices> ListAsync() => Task.Run(() =>
    {
        using var enumerator = new MMDeviceEnumerator();
        return new RecordingDevices(
            List(enumerator, DataFlow.Capture),
            List(enumerator, DataFlow.Render));
    });

    internal static Task<RecordingSource[]> CallSourcesAsync() => Task.Run(() =>
    {
        using var enumerator = new MMDeviceEnumerator();
        using var microphone = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
        using var output = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Communications);
        return new RecordingSource[]
        {
            new(new AudioEndpoint(microphone.ID, microphone.FriendlyName), false),
            new(new AudioEndpoint(output.ID, output.FriendlyName), true)
        };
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
