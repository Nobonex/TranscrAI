using System.Net.WebSockets;
using System.Text.Json;

namespace TranscrAI.Services;

internal enum TeamsState { Unavailable, Connected, Idle, InCall }

internal static class WindowsTeamsMonitor
{
    // Teams desktop's local third-party device API. Read notifications only.
    private static readonly Uri Endpoint = new("ws://127.0.0.1:8124/?token=&protocol-version=2.0.0" +
        "&manufacturer=Nobonex&device=TranscrAI&app=TranscrAI&app-version=1.0.0");

    public static async Task WatchAsync(Action<TeamsState> report, CancellationToken token)
    {
        using var http = new HttpMessageInvoker(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(5)
        });
        var buffer = new byte[16 * 1024];
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var socket = new ClientWebSocket();
                socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(5);
                socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(5);
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    await socket.ConnectAsync(Endpoint, http, timeout.Token);
                }

                report(TeamsState.Connected);
                await ReadUpdatesAsync(socket, buffer, report, token);
            }
            catch (Exception ex) when (ex is WebSocketException or HttpRequestException or
                OperationCanceledException or IOException or JsonException or InvalidOperationException)
            {
                // Teams can close, restart or disable the API during a call.
            }

            report(TeamsState.Unavailable);
            await Task.Delay(TimeSpan.FromSeconds(5), token);
        }
    }

    internal static async Task ReadUpdatesAsync(WebSocket socket, byte[] buffer,
        Action<TeamsState> report, CancellationToken token)
    {
        var used = 0;
        while (!token.IsCancellationRequested)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(used), token);
            if (result.MessageType != WebSocketMessageType.Text)
                return;
            used += result.Count;
            if (result.EndOfMessage)
            {
                if (ReadCallState(buffer.AsMemory(0, used)) is { } inCall)
                    report(inCall ? TeamsState.InCall : TeamsState.Idle);
                used = 0;
            }
            else if (used == buffer.Length)
                return;
        }
    }

    internal static bool? ReadCallState(ReadOnlyMemory<byte> message)
    {
        using var document = JsonDocument.Parse(message);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("meetingUpdate", out var update) ||
            update.ValueKind != JsonValueKind.Object)
            return null;

        if (update.TryGetProperty("meetingState", out var state) && state.ValueKind == JsonValueKind.Object &&
            state.TryGetProperty("isInMeeting", out var active) && active.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return active.GetBoolean();

        // Before pairing Teams exposes permissions instead of meetingState. Pairing is
        // offered during a call. Never request control of the meeting or a pairing token.
        if (update.TryGetProperty("meetingPermissions", out var permissions) &&
            permissions.ValueKind == JsonValueKind.Object && permissions.TryGetProperty("canPair", out var pair) &&
            pair.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return pair.GetBoolean() && (!permissions.TryGetProperty("canLeave", out var leave) ||
                leave.ValueKind == JsonValueKind.True);

        return null;
    }
}
