using System.Net.Sockets;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QRCoder;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class WindowsTransferViewModel(ISecureStorage storage) : ObservableObject
{
    private const string Key = "transfer.receiver.v1";
    private TransferReceiver? _receiver;
    private CancellationTokenSource? _expiry;
    private readonly SemaphoreSlim _changes = new(1);
    internal event Action? SessionsChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInvite))]
    public partial bool Paired { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInvite), nameof(Inviting))]
    public partial ImageSource? Code { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; private set; }
    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImportStatus))]
    public partial string? LastImport { get; private set; }
    public bool HasImportStatus => !string.IsNullOrEmpty(LastImport);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenReceived))]
    internal partial string? ReceivedFolder { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInvite))]
    private partial bool InUse { get; set; }

    public bool CanOpenReceived => ReceivedFolder is not null;
    public bool CanInvite => !Paired && !Inviting && !InUse;
    public bool Inviting => Code is not null;

    internal async Task StartAsync()
    {
        await _changes.WaitAsync();
        try
        {
            if (await storage.GetAsync(Key) is { } stored)
            {
                Paired = true;
                StartReceiver(JsonSerializer.Deserialize<ReceiverIdentity>(stored) ?? throw new InvalidDataException());
                Status = "Telefoon gekoppeld";
            }
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            // A second instance cannot revoke the credential of the live listener.
            Close();
            InUse = true;
            Paired = false;
            Status = "Ontvangstpoort in gebruik. Sluit andere instanties van TranscrAI en start opnieuw.";
        }
        catch (Exception)
        {
            Close();
            Status = "Ontvangen niet beschikbaar. Start TranscrAI opnieuw of koppel de telefoon opnieuw.";
        }
        finally { _changes.Release(); }
    }

    private void StartReceiver(ReceiverIdentity? identity)
    {
        TransferReceiver? host = null;
        host = new TransferReceiver(LocalRecordings.Root, identity, SavePairingAsync);
        _receiver = host;
        host.Received += receipt => MainThread.BeginInvokeOnMainThread(() => ShowReceipt(receipt));
        host.Failed += message => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (host == _receiver)
                Status = message;
        });
        host.Start();

        Task SavePairingAsync(ReceiverIdentity incoming) => MainThread.InvokeOnMainThreadAsync(async () =>
        {
            await _changes.WaitAsync();
            try
            {
                if (host is null || _receiver != host || DateTimeOffset.UtcNow >= host.Expires)
                    throw new OperationCanceledException();
                await storage.SetAsync(Key, JsonSerializer.Serialize(incoming));
                if (_receiver != host)
                {
                    storage.Remove(Key);
                    throw new OperationCanceledException();
                }
                Paired = true;
                ClearCode();
                Status = "Telefoon gekoppeld";
            }
            finally { _changes.Release(); }
        });
    }

    [RelayCommand]
    private async Task InviteAsync()
    {
        await _changes.WaitAsync();
        try
        {
            if (!CanInvite)
                return;
            StartReceiver(null);
            var invitation = _receiver!.Invite();
            var png = PngByteQRCodeHelper.GetQRCode(invitation.Code, QRCodeGenerator.ECCLevel.M, 8);
            Code = ImageSource.FromStream(() => new MemoryStream(png, writable: false));
            Status = $"Eenmalige QR-code · geldig tot {_receiver.Expires.ToLocalTime():HH:mm:ss}";
            _expiry = new();
            _ = ExpireAsync(_expiry.Token);
        }
        catch (Exception)
        {
            Close();
            Status = "Koppelen lukt niet. Controleer het lokale netwerk en sluit andere instanties van TranscrAI.";
        }
        finally { _changes.Release(); }
    }

    private async Task ExpireAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), token);
            if (!token.IsCancellationRequested)
            {
                CancelInvite();
                Status = "QR-code verlopen. Koppel opnieuw.";
            }
        }
        catch (OperationCanceledException) { }
    }

    private void ClearCode()
    {
        _expiry?.Cancel();
        _expiry?.Dispose();
        _expiry = null;
        Code = null;
    }

    [RelayCommand]
    internal void CancelInvite()
    {
        if (!Inviting)
            return;
        Close();
        Status = null;
    }

    [RelayCommand]
    private async Task UnlinkAsync()
    {
        await _changes.WaitAsync();
        try
        {
            Close();
            if (!storage.Remove(Key) && await storage.GetAsync(Key) is not null)
                throw new IOException();
            Paired = false;
            Status = "Telefoon ontkoppeld";
        }
        catch (Exception) { Status = "Ontkoppelen mislukt. Probeer opnieuw."; }
        finally { _changes.Release(); }
    }

    internal void Close()
    {
        ClearCode();
        _receiver?.Dispose();
        _receiver = null;
    }

    [RelayCommand]
    private void CancelImport() => ImportCommand.Cancel();

    [RelayCommand]
    private async Task ImportAsync(CancellationToken token)
    {
        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "TranscrAI-sessie importeren",
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    [DevicePlatform.WinUI] = new[] { ".transcrai" }
                })
            });
            if (file is null)
                return;
            ReceivedFolder = null;
            LastImport = "Sessie controleren…";
            await using var stream = await file.OpenReadAsync();
            ShowReceipt(await Task.Run(() => SessionPackage.ImportAsync(stream, LocalRecordings.Root, token), token));
        }
        catch (OperationCanceledException) { ClearReceipt("Import geannuleerd."); }
        catch (Exception) { ClearReceipt("Import mislukt. Controleer het sessiebestand en de vrije ruimte."); }
    }

    internal void ClearReceipt(string? message = null)
    {
        ReceivedFolder = null;
        LastImport = message;
    }

    private void ShowReceipt(SessionPackage.Receipt receipt)
    {
        LastImport = $"{(receipt.AlreadySaved ? "Al ontvangen" : "Ontvangen")}: {receipt.Title}";
        ReceivedFolder = receipt.Folder;
        SessionsChanged?.Invoke();
    }
}
