#!/usr/bin/env dotnet
#:property PublishAot=false
#:package CommunityToolkit.Mvvm@8.4.2
#:package Interop.UIAutomationClient@10.19041.0
#:include ../src/TranscrAI/Platforms/Windows/WindowsTeamsMonitor.cs
#:include ../src/TranscrAI/Platforms/Windows/TeamsRecordingViewModel.cs

using TranscrAI.Services;
using TranscrAI.ViewModels;

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
}

if (args is [var pid, var expected])
{
    var status = await Task.Run(() => WindowsTeamsMonitor.ProbeWindows([int.Parse(pid)]));
    Check(status.ToString() == expected, "Windows call toolbar match");
    Console.WriteLine($"Windows call toolbar match: {status}");
}
var detector = new WindowsTeamsMonitor.CallDetector();
Check(detector.Observe(TeamsState.Idle) == TeamsState.Idle, "No call in lobby");
Check(detector.Observe(TeamsState.InCall) == TeamsState.InCall, "Detect participation");
Check(detector.Observe(TeamsState.Idle) == null && detector.Observe(TeamsState.Unavailable) == null,
    "Keep call through toolbar redraw");
Check(detector.Observe(TeamsState.InCall) == TeamsState.InCall &&
    detector.Observe(TeamsState.Idle) == null && detector.Observe(TeamsState.Idle) == null &&
    detector.Observe(TeamsState.Idle) == TeamsState.Idle, "Stop after three consecutive misses");
detector.Observe(TeamsState.InCall);
Check(detector.Observe(TeamsState.NotRunning) == TeamsState.NotRunning, "Stop on Teams exit");

var preferences = new IPreferences();
var capture = new RecordingCaptureViewModel();
Action<TeamsState>? notify = null;
Task Watch(Action<TeamsState> report, CancellationToken token)
{
    notify = report;
    return Task.Delay(Timeout.Infinite, token);
}
var teams = new TeamsRecordingViewModel(capture, preferences, Watch);
teams.Start();
Check(!teams.Enabled && notify is null, "No monitoring without opt-in");
teams.Enabled = true;
Check(new TeamsRecordingViewModel(capture, preferences, Watch).Enabled, "Remember opt-in");
notify!(TeamsState.Idle);
Check(capture.Starts == 0, "Opening Teams does not start recording");
notify(TeamsState.InCall);
notify(TeamsState.InCall);
Check(capture.Starts == 1, "Start once");
await capture.StopCommand.ExecuteAsync(null);
notify(TeamsState.Unavailable);
notify(TeamsState.InCall);
Check(capture.Starts == 1, "Respect manual stop on reconnect");
notify(TeamsState.Idle);
capture.HasOpenRecording = true;
notify(TeamsState.InCall);
notify(TeamsState.Idle);
Check(capture.HasOpenRecording && capture.Starts == 1 && capture.Stops == 1, "Leave manual sessions alone");
capture.HasOpenRecording = false;
notify(TeamsState.InCall);
notify(TeamsState.Idle);
Check(capture.Starts == 2 && capture.Stops == 2, "Stop at call end");
notify(TeamsState.InCall);
notify(TeamsState.Unavailable);
Check(capture.Stops == 3, "Stop on disconnect");
notify(TeamsState.Idle);
capture.Model.IsReady = false;
notify(TeamsState.InCall);
Check(capture.Starts == 3 && teams.Error is not null, "Missing model");
capture.Model.IsReady = true;
notify(TeamsState.InCall);
Check(capture.Starts == 4 && teams.Error is null, "Start when model becomes ready");
teams.Enabled = false;
notify(TeamsState.InCall);
Check(capture.Starts == 4 && capture.Stops == 4 && !preferences.Saved, "Disable during a call");
teams.Enabled = true;
WindowsAudioDevices.Pending = new();
notify!(TeamsState.InCall);
notify(TeamsState.Idle);
WindowsAudioDevices.Pending.SetResult(["mic", "out"]);
Check(capture.Starts == 4, "Call ended during device discovery");
WindowsAudioDevices.Pending = new();
WindowsAudioDevices.Pending.SetException(new InvalidOperationException("Headset connecting"));
notify(TeamsState.InCall);
Check(capture.Starts == 4 && teams.Error is not null, "Unavailable communication endpoint");
WindowsAudioDevices.Pending = null;
notify(TeamsState.InCall);
Check(capture.Starts == 5 && teams.Error is null, "Retry after headset becomes available");
notify(TeamsState.Idle);
WindowsAudioDevices.Pending = new();
WindowsAudioDevices.Pending.SetException(new InvalidOperationException("No headset"));
for (var sample = 0; sample < 3; sample++)
    notify(TeamsState.InCall);
WindowsAudioDevices.Pending = null;
notify(TeamsState.InCall);
Check(capture.Starts == 5 && teams.Error is not null, "Bound retries if device stays unavailable");
notify(TeamsState.Idle);
notify(TeamsState.InCall);
Check(capture.Starts == 6, "New call after device failure");
await capture.StopCommand.ExecuteAsync(null);
var oldMonitor = notify;
teams.PauseForSetup();
oldMonitor(TeamsState.Idle);
oldMonitor(TeamsState.InCall);
Check(capture.Starts == 6 && !capture.HasOpenRecording && preferences.Saved, "SetupPausesMonitoringWithoutOptOut");
teams.Start();
notify!(TeamsState.InCall);
Check(capture.Starts == 6 && !capture.HasOpenRecording, "SetupRespectsManualStop");
notify(TeamsState.Idle);
WindowsAudioDevices.Pending = new();
notify(TeamsState.InCall);
teams.PauseForSetup();
WindowsAudioDevices.Pending.SetResult(["mic", "out"]);
Check(capture.Starts == 6 && !capture.HasOpenRecording, "SetupCancelsPendingDeviceLookup");
WindowsAudioDevices.Pending = null;
teams.Start();
notify!(TeamsState.InCall);
Check(capture.Starts == 7 && capture.IsTeamsRecording, "SetupResumesMonitoring");
notify(TeamsState.Idle);
capture.Busy = true;
notify(TeamsState.InCall);
Check(capture.Starts == 7 && !capture.HasOpenRecording, "DictationBlocksTeamsStart");
capture.Busy = false;
WindowsAudioDevices.Pending = new();
notify(TeamsState.InCall);
capture.Busy = true;
WindowsAudioDevices.Pending.SetResult(["mic", "out"]);
Check(capture.Starts == 7 && !capture.HasOpenRecording, "DictationStartedDuringTeamsDiscovery");
WindowsAudioDevices.Pending = null;
capture.Busy = false;
notify(TeamsState.InCall);
Check(capture.Starts == 8 && capture.IsTeamsRecording, "TeamsStartsAfterDictationReleasesMicrophone");
teams.Stop();
Console.WriteLine("Alle controles van de Teams-opname zijn geslaagd.");

// Stand-ins for MAUI preferences, the Windows endpoint lookup and recording controls.
internal sealed class IPreferences
{
    internal bool Saved;
    public bool Get(string key, bool fallback) => Saved;
    public void Set(string key, bool value) => Saved = value;
}

internal static class WindowsAudioDevices
{
    internal static TaskCompletionSource<string[]>? Pending;
    public static Task<string[]> CallSourcesAsync() => Pending?.Task ?? Task.FromResult<string[]>(["mic", "out"]);
}

internal sealed class RecordingCaptureViewModel
{
    public int Starts, Stops;
    public bool HasOpenRecording, IsTeamsRecording;
    public bool Busy { get; set; }
    public string? Message => null;
    public RecordingCaptureViewModel Model => this;
    public bool IsReady = true;
    public RecordingCaptureViewModel StopCommand => this;
    public Task StartTeamsAsync(string[] sources)
    {
        Starts++;
        HasOpenRecording = IsTeamsRecording = true;
        return Task.CompletedTask;
    }

    public Task ExecuteAsync(object? parameter)
    {
        Stops++;
        HasOpenRecording = IsTeamsRecording = false;
        return Task.CompletedTask;
    }
}
