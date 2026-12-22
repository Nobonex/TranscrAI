using System.Net.Sockets;
using Android.Content;
using Android.Net;
using Android.OS;

namespace TranscrAI.Services;

internal static class TransferNetwork
{
    internal static NetworkRequest Request() => new NetworkRequest.Builder()!
        .AddTransportType(TransportType.Wifi)!.AddTransportType(TransportType.Ethernet)!.Build()!;

    private sealed class AvailableNetwork : ConnectivityManager.NetworkCallback
    {
        internal TaskCompletionSource<Network> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void OnAvailable(Network network) => Ready.TrySetResult(network);
    }

    // Android may prefer cellular data on a Wi-Fi network without Internet.
    // Bind only the transfer sockets, leaving other app traffic alone.
    internal static async Task<TransferLink> OnLanAsync(this TransferLink link, CancellationToken token)
    {
        var manager = (ConnectivityManager)Platform.AppContext.GetSystemService(Context.ConnectivityService)!;
        using var request = Request();
        using var callback = new AvailableNetwork();
        manager.RegisterNetworkCallback(request, callback);
        try
        {
            var network = await callback.Ready.Task.WaitAsync(TimeSpan.FromSeconds(3), token);
            return link with { BindSocket = socket => Bind(network, socket) };
        }
        finally { manager.UnregisterNetworkCallback(callback); }
    }

    private static void Bind(Network network, Socket socket)
    {
        // FromFd duplicates the descriptor. The original remains owned by Socket.
        using var duplicate = ParcelFileDescriptor.FromFd(socket.Handle.ToInt32())!;
        try { network.BindSocket(duplicate.FileDescriptor!); }
        finally { duplicate.Close(); }
    }
}
