using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using static TranscrAI.Services.TransferLink;

namespace TranscrAI.Services;

internal sealed record ReceiverIdentity(string Certificate, string Credential)
{
    public override string ToString() => "TranscrAI";
}

internal sealed class TransferReceiver : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly TcpListener _listener;
    private readonly IPAddress _bind;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _connections = new(4);
    private readonly SemaphoreSlim _import = new(1);
    private readonly X509Certificate2 _certificate;
    private string? _newCertificate;
    private readonly Func<ReceiverIdentity, Task> _save;
    private readonly string _root;
    private string? _credential;
    private string? _invitation;
    private UdpClient? _udp;

    internal event Action<SessionPackage.Receipt>? Received;
    internal event Action<string>? Failed;
    internal DateTimeOffset Expires { get; private set; }
    internal int ListeningPort => ((IPEndPoint)_listener.LocalEndpoint).Port;

    internal TransferReceiver(string root, ReceiverIdentity? identity, Func<ReceiverIdentity, Task> save,
        IPAddress? bind = null, TimeProvider? clock = null)
    {
        _bind = bind ?? IPAddress.Any;
        _listener = new(_bind, IPAddress.IsLoopback(_bind) ? 0 : Port);
        _clock = clock ?? TimeProvider.System;
        _root = root;
        _save = save;
        if (identity is null)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=transcrai.local", key, HashAlgorithmName.SHA256);
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
            var pfx = cert.Export(X509ContentType.Pfx);
            _newCertificate = Convert.ToBase64String(pfx);
            _certificate = X509CertificateLoader.LoadPkcs12(pfx, null);
        }
        else
        {
            _certificate = X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(identity.Certificate), null);
            _credential = identity.Credential;
        }
    }

    internal void Start()
    {
        _listener.Start(4);
        _udp = new UdpClient(new IPEndPoint(_bind, ListeningPort));
        _ = Task.Run(() => ListenAsync(_stop.Token));
        _ = Task.Run(() => DiscoverAsync(_stop.Token));
    }

    private static IEnumerable<UnicastIPAddressInformation> Interfaces() =>
        NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => IsLocal(a.Address) && a.PrefixLength > 0);

    private bool OnLocalNetwork(IPAddress ip) =>
        IPAddress.IsLoopback(_bind) ? ip.Equals(_bind) :
        IsLocal(ip) && Interfaces().Any(local => new IPNetwork(local.Address, local.PrefixLength).Contains(ip));

    internal TransferLink Invite()
    {
        if (_credential is not null || _newCertificate is null)
            throw new InvalidOperationException("Er is al een telefoon gekoppeld.");
        var addresses = _bind.Equals(IPAddress.Any)
            ? Interfaces().Select(a => a.Address.ToString()).Distinct().Take(8).ToArray() : [_bind.ToString()];
        if (addresses.Length == 0)
            throw new IOException("Geen lokaal netwerk.");
        Expires = _clock.GetUtcNow().AddMinutes(2);
        _invitation = CreateSecret();
        return new(addresses, Pin(_certificate), _invitation) { ConnectPort = ListeningPort };
    }

    private async Task DiscoverAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var request = await _udp!.ReceiveAsync(token);
                if (request.Buffer.SequenceEqual(Probe) && OnLocalNetwork(request.RemoteEndPoint.Address))
                    await _udp.SendAsync(Reply, request.RemoteEndPoint, token);
            }
        }
        catch (Exception ex) when (token.IsCancellationRequested || ex is SocketException or NetworkInformationException)
        {
            if (!token.IsCancellationRequested)
                Failed?.Invoke("Automatisch vinden is gestopt. Start TranscrAI opnieuw.");
        }
    }

    private async Task ListenAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(token);
                if (client.Client.RemoteEndPoint is IPEndPoint endpoint && OnLocalNetwork(endpoint.Address) && _connections.Wait(0))
                    _ = HandleAsync(client, token);
                else
                    client.Dispose();
            }
        }
        catch (Exception ex) when (token.IsCancellationRequested || ex is SocketException or NetworkInformationException)
        {
            if (!token.IsCancellationRequested)
                Failed?.Invoke("Ontvangst gestopt. Start TranscrAI opnieuw.");
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken stop)
    {
        using var connection = client;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        try
        {
            using var stream = new SslStream(client.GetStream());
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, token);
            var request = new byte[33];
            await stream.ReadExactlyAsync(request, token);
            if (request[0] == Pair && _invitation is { } invitation && _clock.GetUtcNow() < Expires &&
                CryptographicOperations.FixedTimeEquals(request.AsSpan(1), Convert.FromBase64String(invitation)) &&
                Interlocked.CompareExchange(ref _invitation, null, invitation) == invitation)
            {
                var credential = CreateSecret();
                await _save(new(_newCertificate!, credential));
                _newCertificate = null;
                stop.ThrowIfCancellationRequested();
                _credential = credential;
                byte[] answer = [Accepted, .. Convert.FromBase64String(credential)];
                await stream.WriteAsync(answer, token);
                return;
            }
            if (request[0] != Send || _credential is not { } expected ||
                !CryptographicOperations.FixedTimeEquals(request.AsSpan(1), Convert.FromBase64String(expected)))
            {
                await stream.WriteAsync(new byte[] { Rejected }, token);
                return;
            }
            await _import.WaitAsync(token);
            try
            {
                await stream.WriteAsync(new byte[] { Accepted }, token);
                timeout.CancelAfter(TimeSpan.FromMinutes(15));
                SessionPackage.Receipt receipt;
                try { receipt = await SessionPackage.ImportAsync(stream, _root, token); }
                catch (Exception ex) when (ex is UnauthorizedAccessException ||
                    ex is IOException { InnerException: not SocketException } and not EndOfStreamException)
                {
                    await stream.WriteAsync(new byte[] { StorageFailed }, token);
                    Failed?.Invoke("Opslaan mislukt. Controleer de vrije ruimte en de opnamemap.");
                    return;
                }
                Received?.Invoke(receipt);
                await stream.WriteAsync(new byte[] { Saved }, token);
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or FormatException or ArgumentException)
            {
                await stream.WriteAsync(new byte[] { Invalid }, token);
            }
            finally { _import.Release(); }
        }
        catch (Exception ex) when (stop.IsCancellationRequested || ex is IOException or SocketException or
            AuthenticationException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception)
        {
            Failed?.Invoke("Ontvangst mislukt. Controleer de opslag en probeer opnieuw.");
        }
        finally { _connections.Release(); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _udp?.Dispose();
        _certificate.Dispose();
    }
}
