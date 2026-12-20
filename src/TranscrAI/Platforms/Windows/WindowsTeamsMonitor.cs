using System.Diagnostics;
using System.Runtime.InteropServices;
using Interop.UIAutomationClient;
using static Interop.UIAutomationClient.UIA_PropertyIds;

namespace TranscrAI.Services;

internal enum TeamsState { NotRunning, Unavailable, Idle, InCall }

internal static class WindowsTeamsMonitor
{
    // The local Teams meeting-control socket was retired in June 2026 (MC1266901).
    // Look only for the in-call Leave control. The microphone exists in pre-join too.
    public static async Task WatchAsync(Action<TeamsState> report, CancellationToken token)
    {
        var detector = new CallDetector();
        while (!token.IsCancellationRequested)
        {
            // UI Automation must run off the UI thread, including when minimized.
            var probe = Task.Run(Probe, token);
            try
            {
                var sample = await probe.WaitAsync(TimeSpan.FromSeconds(5), token);
                token.ThrowIfCancellationRequested();
                if (detector.Observe(sample) is { } state)
                    report(state);
            }
            catch (TimeoutException)
            {
                // Never keep recording indefinitely, or accumulate blocked UIA workers.
                detector = new CallDetector();
                report(TeamsState.Unavailable);
                await probe.WaitAsync(token);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(1500), token);
        }
    }

    internal sealed class CallDetector
    {
        private bool _inCall;
        private int _misses;

        internal TeamsState? Observe(TeamsState sample)
        {
            // A toolbar can briefly disappear while switching layouts or sharing.
            if (_inCall && sample is TeamsState.Idle or TeamsState.Unavailable && ++_misses < 3)
                return null;
            _misses = 0;
            _inCall = sample == TeamsState.InCall;
            return sample;
        }
    }

    private static TeamsState Probe()
    {
        try
        {
            var processes = Process.GetProcessesByName("ms-teams");
            try
            {
                if (processes.Length == 0)
                    return TeamsState.NotRunning;
                return ProbeWindows(processes.Select(process => process.Id));
            }
            finally
            {
                foreach (var process in processes)
                    process.Dispose();
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidCastException)
        {
            return TeamsState.Unavailable;
        }
    }

    internal static TeamsState ProbeWindows(IEnumerable<int> processIds)
    {
        IUIAutomation automation = new CUIAutomation8();
        var root = automation.GetRootElement();
        var leaveButton = automation.CreateAndCondition(
            automation.CreatePropertyCondition(UIA_ControlTypePropertyId, UIA_ControlTypeIds.UIA_ButtonControlTypeId),
            automation.CreateOrCondition(
                automation.CreatePropertyCondition(UIA_AutomationIdPropertyId, "hangup-button"),
                automation.CreatePropertyCondition(UIA_AutomationIdPropertyId, "hangup-main-btn")));
        var leave = automation.CreateAndCondition(leaveButton,
            automation.CreatePropertyCondition(UIA_IsEnabledPropertyId, true));
        var result = TeamsState.Idle;
        foreach (var id in processIds)
        {
            // The meeting is often a second window. Its WebView descendants can
            // belong to another process; restrict by PID at the desktop level only.
            var windows = root.FindAll(TreeScope.TreeScope_Children,
                automation.CreatePropertyCondition(UIA_ProcessIdPropertyId, id));
            for (var i = 0; i < windows.Length; i++)
            {
                try
                {
                    if (windows.GetElement(i).FindFirst(TreeScope.TreeScope_Descendants, leave) is not null)
                        return TeamsState.InCall;
                }
                catch (COMException) { result = TeamsState.Unavailable; }
            }
        }
        return result;
    }
}
