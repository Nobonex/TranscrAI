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
    public partial string? Error { get; private set; }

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

        Status = "Verbinden met Teams…";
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
        if (state == TeamsState.Connected)
        {
            Status = "Verbonden met Teams. Wachten op gespreksstatus…";
            return;
        }

        if (state == TeamsState.InCall)
        {
            Status = "Teams-gesprek gedetecteerd.";
            if (_handled || !Enabled || !_ready)
                return;
            _handled = true;
            _transition = ApplyAsync(_transition, ++_generation, start: true);
            return;
        }

        Status = state == TeamsState.Idle ? "Teams is verbonden. Klaar voor een gesprek."
            : "Geen verbinding. Controleer of Teams en de lokale API aanstaan. TranscrAI probeert het opnieuw.";
        Error = null;
        // A manual stop must survive duplicate notifications and reconnects.
        if (state == TeamsState.Idle)
            _handled = false;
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
        if (!_capture.Model.IsReady)
        {
            Error = "Teams-opname overgeslagen. Controleer het transcriptiemodel.";
            return;
        }

        var sources = await WindowsAudioDevices.CallSourcesAsync();
        if (generation != _generation || _capture.HasOpenRecording || _capture.Busy)
            return;
        await _capture.StartTeamsAsync(sources);
        if (!_capture.IsTeamsRecording && generation == _generation)
            Error = _capture.Message ?? "De Teams-opname kon niet starten.";
    }
}
