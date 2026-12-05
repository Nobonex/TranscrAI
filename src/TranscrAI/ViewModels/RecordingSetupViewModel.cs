using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class RecordingSetupViewModel : ObservableObject
{
    private readonly WindowsAudioDevices _audioDevices;
    private bool _hasLoadedDevices;

    public RecordingSetupViewModel(WindowsAudioDevices audioDevices)
    {
        _audioDevices = audioDevices;
        Title = "";
        UseMicrophone = true;
        Microphones = [];
        Outputs = [];
        ShowsRecordingDetails = true;
    }

    public string[] Languages { get; } = ["Nederlands", "Engels"];

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial int LanguageIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeviceStatus), nameof(HasDeviceStatus))]
    public partial bool UseMicrophone { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeviceStatus), nameof(HasDeviceStatus))]
    public partial bool UseSystemAudio { get; set; }

    [ObservableProperty]
    public partial bool KeepAudio { get; set; }

    [ObservableProperty]
    public partial bool ShowsRecordingDetails { get; set; }

    [ObservableProperty]
    public partial AudioEndpoint[] Microphones { get; private set; }

    [ObservableProperty]
    public partial AudioEndpoint[] Outputs { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeviceStatus), nameof(HasDeviceStatus))]
    public partial AudioEndpoint? Microphone { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeviceStatus), nameof(HasDeviceStatus))]
    public partial AudioEndpoint? Output { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeviceStatus), nameof(HasDeviceStatus))]
    public partial string? DeviceMessage { get; private set; }

    public string? DeviceStatus => DeviceMessage ?? (
        (UseMicrophone && Microphone is null) || (UseSystemAudio && Output is null)
            ? "Kies een apparaat voor elke ingeschakelde bron."
            : null);
    public bool HasDeviceStatus => DeviceStatus is not null;

    [RelayCommand]
    private async Task RefreshDevicesAsync()
    {
        var microphoneId = Microphone?.Id;
        var outputId = Output?.Id;
        DeviceMessage = "Audiobronnen zoeken…";
        try
        {
            var devices = await _audioDevices.ListAsync();
            var microphones = devices.Microphones.Endpoints.ToArray();
            var outputs = devices.Outputs.Endpoints.ToArray();
            Microphones = microphones;
            Outputs = outputs;
            Microphone = SelectEndpoint(microphones, microphoneId, devices.Microphones.DefaultId, !_hasLoadedDevices);
            Output = SelectEndpoint(outputs, outputId, devices.Outputs.DefaultId, !_hasLoadedDevices);
            _hasLoadedDevices = true;
            DeviceMessage = microphones.Length == 0 && outputs.Length == 0
                ? "Geen actieve audiobronnen gevonden."
                : null;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            DeviceMessage = "Windows kon de audiobronnen niet ophalen. Probeer opnieuw.";
        }
    }

    private static AudioEndpoint? SelectEndpoint(AudioEndpoint[] endpoints, string? selectedId,
        string? defaultId, bool firstLoad)
    {
        if (selectedId is not null)
            return Array.Find(endpoints, endpoint => endpoint.Id == selectedId);

        return firstLoad
            ? Array.Find(endpoints, endpoint => endpoint.Id == defaultId) ?? endpoints.FirstOrDefault()
            : null;
    }
}
