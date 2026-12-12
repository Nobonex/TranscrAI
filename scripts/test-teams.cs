#!/usr/bin/env dotnet
#:property PublishAot=false
#:package CommunityToolkit.Mvvm@8.4.2
#:include ../src/TranscrAI/Platforms/Windows/WindowsTeamsMonitor.cs
#:include ../src/TranscrAI/Platforms/Windows/TeamsRecordingViewModel.cs

using System.Net.WebSockets;
using System.Text;
using TranscrAI.Services;
using TranscrAI.ViewModels;

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
}

static bool? Parse(string json) => WindowsTeamsMonitor.ReadCallState(Encoding.UTF8.GetBytes(json));
Check(Parse("""{"meetingUpdate":{"meetingState":{"isInMeeting":true,"isMuted":true}}}""") == true, "Muted call");
Check(Parse("""{"meetingUpdate":{"meetingState":{"isInMeeting":false},"meetingPermissions":{"canPair":true}}}""") == false, "Explicit state wins");
Check(Parse("""{"meetingUpdate":{"meetingPermissions":{"canPair":true,"canLeave":true}}}""") == true, "Unpaired call");
Check(Parse("""{"meetingUpdate":{"meetingPermissions":{"canPair":false}}}""") == false, "Leave call");
Check(Parse("""{"meetingUpdate":{"meetingState":{"isVideoOn":true}}}""") is null, "Camera alone is not a call");
Check(Parse("""{"meetingUpdate":{"meetingState":{"isInMeeting":"true"}}}""") is null, "Invalid type");
Check(Parse("""{"response":"Success"}""") is null, "Ignore unrelated responses");

// Fragmented server message followed by a close frame, without opening a network port.
using var wire = new MemoryStream();
var payload = """{"meetingUpdate":{"meetingState":{"isInMeeting":true}}}"""u8.ToArray();
wire.Write([1, 10]);
wire.Write(payload, 0, 10);
wire.Write([128, (byte)(payload.Length - 10)]);
wire.Write(payload, 10, payload.Length - 10);
wire.Write([136, 0]);
wire.Position = 0;
using var socket = WebSocket.CreateFromStream(wire, false, null, Timeout.InfiniteTimeSpan);
var states = new List<TeamsState>();
await WindowsTeamsMonitor.ReadUpdatesAsync(socket, new byte[1024], states.Add, default);
Check(states.SequenceEqual([TeamsState.InCall]), "Fragmented Teams update");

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
notify!(TeamsState.Connected);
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
notify(TeamsState.Idle);
notify(TeamsState.InCall);
teams.Enabled = false;
notify(TeamsState.InCall);
Check(capture.Starts == 4 && capture.Stops == 4 && !preferences.Saved, "Disable during a call");
teams.Enabled = true;
WindowsAudioDevices.Pending = new();
notify!(TeamsState.InCall);
notify(TeamsState.Idle);
WindowsAudioDevices.Pending.SetResult([]);
Check(capture.Starts == 4, "Call ended during device discovery");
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
    public bool Busy => false;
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
