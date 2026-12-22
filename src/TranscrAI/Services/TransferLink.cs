using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Serialization;

namespace TranscrAI.Services;

internal sealed class TransferStorageException() : IOException("De pc kon de sessie niet opslaan.");

// The QR contains a short-lived invitation. A successful exchange replaces it
// with an independent, revocable credential stored in secure storage.
internal sealed record TransferLink(string[] Addresses, string Fingerprint, string Secret)
{
    internal const int Port = 45731;
    internal int ConnectPort { get; init; } = Port;
    internal Action<Socket>? BindSocket { get; init; }
    internal const byte Pair = 1, Send = 2, Accepted = 3, Saved = 4, Rejected = 5, Invalid = 6, StorageFailed = 7;
    internal static readonly byte[] Probe = "TranscrAI/1?"u8.ToArray();
    internal static readonly byte[] Reply = "TranscrAI/1!"u8.ToArray();
    internal static string CreateSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    internal static string Pin(X509Certificate certificate) => Convert.ToBase64String(certificate.GetCertHash(HashAlgorithmName.SHA256));

    [JsonIgnore]
    internal string Code => $"TranscrAI:1|{string.Join(',', Addresses)}|{Fingerprint}|{Secret}";
    public override string ToString() => "TranscrAI";

    // Allow time for discovery even when all addresses from the QR have changed.
    private TimeSpan ConnectTimeout => TimeSpan.FromSeconds(12 + 3 * Addresses.Length);

    internal static bool IsLocal(IPAddress address) => address.GetAddressBytes() is
        [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _] or [169, 254, _, _];

    internal static TransferLink Parse(string? code)
    {
        if (code is not { Length: <= 300 } || code.Trim().Split('|') is not ["TranscrAI:1", var ips, var pin, var secret])
            throw new InvalidDataException();
        var addresses = ips.Split(',');
        Span<byte> data = stackalloc byte[32];
        if (addresses.Length > 8 || addresses.Any(ip => !IPAddress.TryParse(ip, out var value) ||
                !IsLocal(value) || value.ToString() != ip) ||
            !Convert.TryFromBase64String(pin, data, out int size) || size != 32 ||
            !Convert.TryFromBase64String(secret, data, out size) || size != 32)
            throw new InvalidDataException();
        return new(addresses, pin, secret);
    }

    internal async Task<TransferLink> PairAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(ConnectTimeout);
        using var stream = await ConnectAsync(timeout.Token);
        await AuthenticateAsync(stream, Pair, timeout.Token);
        var credential = new byte[32];
        await stream.ReadExactlyAsync(credential, timeout.Token);
        return this with { Secret = Convert.ToBase64String(credential) };
    }

    internal async Task SendAsync(string folder, Guid revision, bool audio, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(ConnectTimeout);
        using var stream = await ConnectAsync(timeout.Token);
        await AuthenticateAsync(stream, Send, timeout.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        await SessionPackage.WriteAsync(folder, revision, audio, stream, timeout.Token);
        var response = await ReadStatusAsync(stream, timeout.Token);
        if (response == Invalid)
            throw new InvalidDataException("De pc kan deze sessie niet openen.");
        if (response == StorageFailed)
            throw new TransferStorageException();
        if (response != Saved)
            throw new IOException("De pc heeft de opslag niet bevestigd.");
    }

    private async Task AuthenticateAsync(Stream stream, byte operation, CancellationToken token)
    {
        byte[] request = [operation, .. Convert.FromBase64String(Secret)];
        await stream.WriteAsync(request, token);
        if (await ReadStatusAsync(stream, token) != Accepted)
            throw new UnauthorizedAccessException("Koppeling geweigerd.");
    }

    private static async Task<byte> ReadStatusAsync(Stream stream, CancellationToken token)
    {
        var response = new byte[1];
        await stream.ReadExactlyAsync(response, token);
        return response[0];
    }

    private async Task<SslStream> ConnectAsync(CancellationToken token)
    {
        foreach (var ip in Addresses)
            if (await TryConnectAsync(IPAddress.Parse(ip), token) is { } known)
                return known;
        if (Addresses is ["127.0.0.1"])
            throw new IOException("Ontvanger niet bereikbaar.");

        // DHCP may have changed the address. Discovery never contains a token,
        // fingerprint, device name or transcript. All candidates still require TLS.
        using var discovery = CancellationTokenSource.CreateLinkedTokenSource(token);
        discovery.CancelAfter(TimeSpan.FromSeconds(4));
        using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        BindSocket?.Invoke(udp.Client);
        await udp.SendAsync(Probe, new IPEndPoint(IPAddress.Broadcast, Port), discovery.Token);
        var tried = new HashSet<IPAddress>();
        while (tried.Count < 8)
        {
            var packet = await udp.ReceiveAsync(discovery.Token);
            if (packet.RemoteEndPoint.Port == Port && packet.Buffer.SequenceEqual(Reply) &&
                tried.Add(packet.RemoteEndPoint.Address) &&
                await TryConnectAsync(packet.RemoteEndPoint.Address, discovery.Token) is { } moved)
                return moved;
        }
        throw new IOException("Pc niet bereikbaar.");
    }

    private async Task<SslStream?> TryConnectAsync(IPAddress address, CancellationToken token)
    {
        if (!IsLocal(address) && !address.Equals(IPAddress.Loopback))
            return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        SslStream? tls = null;
        try
        {
            BindSocket?.Invoke(socket);
            await socket.ConnectAsync(address, ConnectPort, timeout.Token);
            tls = new SslStream(new NetworkStream(socket, ownsSocket: true), false,
                (_, certificate, _, _) => certificate is not null && Pin(certificate) == Fingerprint);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "transcrai.local",
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, timeout.Token);
            return tls;
        }
        catch (Exception ex)
        {
            tls?.Dispose();
            socket.Dispose();
            token.ThrowIfCancellationRequested();
            if (ex is not (SocketException or AuthenticationException or IOException or OperationCanceledException))
                throw;
            return null;
        }
    }
}
