using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class TeamsRecordingViewModel : ObservableObject
{
    private const string Key = "windows.teams.auto-record";
    private readonly RecordingCaptureViewModel _capture;
    private readonly IPreferences _preferences;
    private readonly Func<Action<TeamsState>, CancellationToken, Task> _watch;
    private CancellationTokenSource? _monitor;
    private bool _ready;
    private bool _handled;
    private int _deviceFailures;
    private int _generation;
    private Task _transition = Task.CompletedTask;

    internal TeamsRecordingViewModel(RecordingCaptureViewModel capture, IPreferences preferences,
        Func<Action<TeamsState>, CancellationToken, Task> watch)
    {
        _watch = watch;
        _capture = capture;
        _preferences = preferences;
        Enabled = preferences.Get(Key, false);
    }

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "Wachten op het transcriptiemodel…";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }

    public bool HasError => !string.IsNullOrEmpty(Error);

    partial void OnEnabledChanged(bool value)
    {
        _preferences.Set(Key, value);
        if (_ready)
            UpdateMonitor();
    }

    internal void Start()
    {
        if (_ready)
            return;
        _ready = true;
        UpdateMonitor();
    }

    internal void Stop()
    {
        _ready = false;
        UpdateMonitor();
    }

    // Setup can only open without an active recording. A paused monitor has no
    // evidence that the user left a call they manually stopped recording.
    internal void PauseForSetup()
    {
        _ready = false;
        _generation++;
        if (!_transition.IsCompleted)
            _handled = false;
        _monitor?.Cancel();
        _monitor = null;
        Error = null;
    }

    private void UpdateMonitor()
    {
        var previous = _monitor;
        _monitor = null;
        previous?.Cancel();
        if (!_ready || !Enabled)
        {
            HandleState(TeamsState.Idle);
            Status = "";
            return;
        }

        Status = "Teams-vensters controleren…";
        _monitor = new CancellationTokenSource();
        _ = MonitorAsync(_monitor);
    }

    private async Task MonitorAsync(CancellationTokenSource source)
    {
        try
        {
            await _watch(state =>
            {
                if (!source.IsCancellationRequested)
                    HandleState(state);
            }, source.Token);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        finally
        {
            if (_monitor == source)
            {
                _monitor = null;
                if (!source.IsCancellationRequested)
                    HandleState(TeamsState.Unavailable);
            }
            source.Dispose();
        }
    }

    // Runs on the UI thread. Keep reading Teams updates while a WAV is being
    // finalized, but serialize changes to the shared recording controls.
    private void HandleState(TeamsState state)
    {
        if (state == TeamsState.InCall)
        {
            Status = _capture.IsTeamsRecording ? "Teams-opname actief." : "Teams-gesprek gedetecteerd.";
            if (_handled || !Enabled || !_ready)
                return;
            if (!_capture.Model.IsReady)
            {
                Error = "Teams wacht op een werkend transcriptiemodel. Controleer Modellen.";
                return;
            }
            if (_capture.Busy && !_capture.HasOpenRecording)
                return;
            Error = null;
            _handled = true;
            _transition = ApplyAsync(_transition, ++_generation, start: true);
            return;
        }

        Status = state switch
        {
            TeamsState.Idle => "Teams geopend. Wachten op deelname.",
            TeamsState.NotRunning => "Wachten op de Teams-desktopapp.",
            _ => "Teams-venster niet toegankelijk. Controleer de opname of start handmatig."
        };
        Error = null;
        // A manual stop must survive duplicate notifications and transient failures.
        if (state != TeamsState.Unavailable || _capture.IsTeamsRecording)
        {
            _handled = false;
            _deviceFailures = 0;
        }
        if (_transition.IsCompleted && !_capture.IsTeamsRecording)
            return;
        _transition = ApplyAsync(_transition, ++_generation, start: false);
    }

    private async Task ApplyAsync(Task previous, int generation, bool start)
    {
        await previous;
        try
        {
            if (start)
                await StartCallAsync(generation);
            else
                await StopCallAsync();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or IOException)
        {
            if (generation != _generation)
                return;
            Error = start ? "Teams-opname mislukt. Controleer de standaardapparaten voor communicatie in Windows."
                : "De Teams-opname kon niet worden afgerond. Controleer de opname.";
        }
    }

    private async Task StopCallAsync()
    {
        // A pause or source change may still be closing the audio writers.
        while (_capture.IsTeamsRecording && _capture.Busy)
            await Task.Delay(100);
        if (_capture.IsTeamsRecording)
            await _capture.StopCommand.ExecuteAsync(null);
    }

    private async Task StartCallAsync(int generation)
    {
        if (generation != _generation || _capture.HasOpenRecording || _capture.Busy)
            return;
        // A headset may still be switching to its communications endpoint at join.
        // Retry only discovery, never an actual recording that the user may have stopped.
        var discovered = false;
        try
        {
            var sources = await WindowsAudioDevices.CallSourcesAsync();
            discovered = true;
            if (generation != _generation || _capture.HasOpenRecording)
                return;
            if (_capture.Busy)
            {
                // Dictation may have claimed the microphone during discovery.
                // A fresh in-call signal can try again once dictation finishes.
                _handled = false;
                return;
            }
            await _capture.StartTeamsAsync(sources);
        }
        catch (Exception ex) when (!discovered && ex is COMException or InvalidOperationException)
        {
            if (generation != _generation)
                return;
            if (++_deviceFailures >= 3)
                throw;
            Error = "Wachten op de communicatieapparaten van Windows…";
            _handled = false;
            return;
        }
        if (!_capture.IsTeamsRecording && generation == _generation)
            Error = _capture.Message ?? "De Teams-opname kon niet starten.";
    }
}
