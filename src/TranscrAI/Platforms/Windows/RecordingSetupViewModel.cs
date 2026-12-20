using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class RecordingSetupViewModel
{
    private readonly IPreferences _preferences;
    public AudioLevelTest Levels { get; }

    private void ReadDefaults()
    {
        UseMicrophone = _preferences.Get("audio.useMicrophone", true);
        UseSystemAudio = _preferences.Get("audio.useSystemAudio", false);
    }

    internal void ResetDraft()
    {
        ReadDefaults();
        _hasLoadedDevices = false;
        Microphone = Output = null;
        Levels.Clear();
    }

    // The paused call must reopen its own endpoints, even if a manual recording
    // would use a different microphone or leave system audio off.
    internal void SetCallSources(RecordingSource[] sources)
    {
        Microphones = sources.Where(s => !s.IsSystemAudio).Select(s => s.Device).ToArray();
        Outputs = sources.Where(s => s.IsSystemAudio).Select(s => s.Device).ToArray();
        Microphone = Microphones.FirstOrDefault();
        Output = Outputs.FirstOrDefault();
        UseMicrophone = Microphone is not null;
        UseSystemAudio = Output is not null;
        _hasLoadedDevices = true;
        DeviceMessage = null;
        Levels.Clear();
    }

    internal void ApplyDevices(RecordingSetupViewModel draft)
    {
        UseMicrophone = draft.UseMicrophone;
        UseSystemAudio = draft.UseSystemAudio;
        Microphones = draft.Microphones;
        Outputs = draft.Outputs;
        Microphone = draft.Microphone;
        Output = draft.Output;
        DeviceMessage = draft.DeviceMessage;
        _hasLoadedDevices = draft._hasLoadedDevices;
        _preferences.Set("audio.useMicrophone", UseMicrophone);
        _preferences.Set("audio.useSystemAudio", UseSystemAudio);
        // An unplugged headset must not silently become a different microphone next time.
        if (Microphone is not null)
            _preferences.Set("audio.microphone", Microphone.Id);
        if (Output is not null)
            _preferences.Set("audio.output", Output.Id);
    }

    public bool Discovering => RefreshDevicesCommand.IsRunning || UseCallDevicesCommand.IsRunning;
    public bool CanChooseDevices => !Discovering && !Levels.IsTesting;

    internal async Task StopDeviceWorkAsync()
    {
        await Levels.StopAsync();
        if (RefreshDevicesCommand.ExecutionTask is { } refresh)
            await refresh;
        if (UseCallDevicesCommand.ExecutionTask is { } call)
            await call;
    }

    private void DeviceLookupChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(RefreshDevicesCommand.IsRunning))
        {
            OnPropertyChanged(nameof(Discovering));
            OnPropertyChanged(nameof(CanChooseDevices));
            ToggleTestCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanToggleTest() => Levels.IsTesting || (!Discovering && (UseMicrophone || UseSystemAudio) &&
        (!UseMicrophone || Microphone is not null) && (!UseSystemAudio || Output is not null));

    [RelayCommand(CanExecute = nameof(CanToggleTest), AllowConcurrentExecutions = true)]
    private Task ToggleTestAsync() => Levels.ToggleAsync(Sources());
}
