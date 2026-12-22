using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class PhoneTransferViewModel(ISecureStorage storage, IPreferences preferences) : ObservableObject
{
    private const string Key = "transfer.computer.v1";
    private const string AutoKey = "transfer.auto";
    private readonly TransferOutbox _outbox = new(Path.Combine(FileSystem.AppDataDirectory, "naar-pc.json"), LocalRecordings.Root);
    private readonly SemaphoreSlim _delivery = new(1);
    private CancellationTokenSource? _current;
    private TransferOutbox.Item? _sending;
    private bool _queueChanged;
    private TransferLink? _link;
    private Task? _initialization;
    private readonly Dictionary<Guid, string> _progress = [];
    internal event Action? ProgressChanged;
    internal string? ProgressFor(Guid revision) => _progress.GetValueOrDefault(revision);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotPaired))]
    public partial bool Paired { get; private set; }
    public bool NotPaired => !Paired;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNotice))]
    public partial bool Pending { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNotice))]
    private partial bool NotifySelection { get; set; }

    public bool ShowNotice => Pending || NotifySelection;

    [ObservableProperty]
    public partial string? Status { get; private set; }

    public bool Automatic
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                preferences.Set(AutoKey, value);
        }
    } = preferences.Get(AutoKey, false);

    private sealed class NetworkPermission : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            [("android.permission.ACCESS_LOCAL_NETWORK", true)];
    }

    private static async Task<bool> NetworkAllowedAsync(bool request)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(37) ||
            await Permissions.CheckStatusAsync<NetworkPermission>() == PermissionStatus.Granted)
            return true;
        return request && await Permissions.RequestAsync<NetworkPermission>() == PermissionStatus.Granted;
    }

    private Task InitializeAsync()
    {
        if (_initialization is null or { IsFaulted: true })
            _initialization = LoadAsync();
        return _initialization;
    }

    private async Task LoadAsync()
    {
        if (await storage.GetAsync(Key) is { } stored)
        {
            _link = JsonSerializer.Deserialize<TransferLink>(stored) ?? throw new InvalidDataException();
            Paired = true;
            Status = "Pc gekoppeld";
        }
    }

    [RelayCommand]
    private async Task PairAsync(string? source)
    {
        try
        {
            await InitializeAsync();
            if (Paired)
                return;
            if (!await NetworkAllowedAsync(true))
                throw new PermissionException("Geen toegang tot het lokale netwerk. Geef toestemming en koppel opnieuw.");
            var code = await PairingScanner.ReadAsync(source == "image");
            if (code is null)
                return;
            Status = "Verbinden met pc…";
            var invitation = await TransferLink.Parse(code).OnLanAsync(default);
            var link = await Task.Run(() => invitation.PairAsync(default));
            await storage.SetAsync(Key, JsonSerializer.Serialize(link));
            _link = link with { BindSocket = null };
            Automatic = false;
            Paired = true;
            Status = "Pc gekoppeld";
        }
        catch (PermissionException ex) { Status = ex.Message; }
        catch (InvalidDataException) { Status = "Ongeldige QR-code. Open op de pc Koppelingen → Telefoon koppelen."; }
        catch (UnauthorizedAccessException) { Status = "QR-code verlopen of gebruikt. Maak een nieuwe code op de pc."; }
        catch (Exception) { Status = "Koppelen mislukt. Controleer het lokale netwerk en de Windows-firewall en probeer opnieuw."; }
    }

    internal async Task QueueAsync(string folder, Guid revision, bool audio, bool automatic = false)
    {
        try
        {
            await InitializeAsync();
            if (_link is not { } link || (automatic && !Automatic))
                return;
            var id = Guid.ParseExact(Path.GetFileName(folder), "N");
            await EnqueueAsync([new(id, revision, audio, link.Fingerprint)]);
        }
        catch (Exception) { Report(revision, "Klaarzetten mislukt. Controleer de vrije ruimte."); }
    }

    [RelayCommand]
    private async Task SendSelectionAsync(SessionsViewModel sessions)
    {
        if (_link is not { } link)
            return;
        try
        {
            var rows = sessions.VisibleSessions.Where(row => row.HasTranscript).ToArray();
            if (rows.Length == 0)
            {
                NotifySelection = true;
                Status = "Geen transcripties in deze selectie.";
                return;
            }
            var selected = await TransferSelection.ChooseAsync(rows);
            if (selected.Length == 0)
                return;
            var items = new List<TransferOutbox.Item>();
            foreach (var row in selected)
            {
                var folder = row.Recording.Folder;
                var doc = await LocalJson.ReadJsonAsync<TranscriptDocument>(Path.Combine(folder, "transcript.json"));
                if (doc is null || doc.Title != row.Title)
                    throw new InvalidDataException();
                items.Add(new(Guid.ParseExact(Path.GetFileName(folder), "N"), doc.Revision, false, link.Fingerprint));
            }
            if (_link != link)
                return;
            NotifySelection = true;
            await EnqueueAsync(items.ToArray());
        }
        catch (Exception)
        {
            NotifySelection = true;
            Status = "Selectie niet klaargezet. Controleer de sessies en probeer opnieuw.";
        }
    }

    private async Task EnqueueAsync(TransferOutbox.Item[] items)
    {
        await _outbox.QueueAsync(items);
        Pending = true;
        Status = "Klaargezet voor pc";
        foreach (var item in items)
            _progress[item.Revision] = Status;
        ProgressChanged?.Invoke();
        if (_current is { } running)
        {
            // A concurrent attempt may already have read the queue as empty.
            _queueChanged = true;
            if (_sending is { } active && items.Any(item => item.Session == active.Session && item != active))
                running.Cancel();
        }
        else
            _ = DeliverAsync();
    }

    private void Report(Guid revision, string message)
    {
        Status = message;
        _progress[revision] = message;
        ProgressChanged?.Invoke();
    }

    [RelayCommand]
    private async Task RetryAsync()
    {
        try
        {
            if (await NetworkAllowedAsync(true))
                await DeliverAsync();
            else
                Status = "Geef TranscrAI toegang tot het lokale netwerk.";
        }
        catch (PermissionException) { Status = "Geef TranscrAI toegang tot het lokale netwerk."; }
    }

    // Called on the main thread by the window, the job service and the send
    // action. The socket and any large file reads run outside the UI thread.
    internal async Task<bool> DeliverAsync(CancellationToken token = default)
    {
        if (!await _delivery.WaitAsync(0))
            return true;
        using var cancellation = _current = CancellationTokenSource.CreateLinkedTokenSource(token);
        TransferOutbox.Item[] items = [];
        try
        {
            await InitializeAsync();
            if (_link is not { } link)
                return false;
            var skipped = false;
            while (!cancellation.IsCancellationRequested)
            {
                _queueChanged = false;
                items = await _outbox.ReadAsync();
                if (_queueChanged)
                    continue;
                if (items.Length == 0)
                {
                    if (Pending && !token.CanBeCanceled)
                        TransferJob.Cancel();
                    Pending = false;
                    if (skipped)
                    {
                        NotifySelection = true;
                        Status = "Sessie gewijzigd of niet leesbaar. Open de sessie en verstuur opnieuw.";
                    }
                    return false;
                }
                Pending = true;
                if (!token.CanBeCanceled)
                {
                    try { TransferJob.Schedule(); }
                    catch (Java.Lang.Exception) { /* Opening the app also retries pending transfers. */ }
                }
                if (!await NetworkAllowedAsync(false))
                {
                    ReportWaiting("Geen toegang tot het lokale netwerk. Kies Opnieuw proberen.");
                    return false;
                }
                var item = items[0];
                _sending = item;
                Report(item.Revision, $"Naar pc versturen… ({items.Length})");
                try
                {
                    var destination = await link.OnLanAsync(cancellation.Token);
                    if (await Task.Run(() => _outbox.DeliverAsync(item, destination, cancellation.Token), cancellation.Token))
                        Report(item.Revision, "Opgeslagen op pc");
                }
                catch (Exception ex) when (ex is InvalidDataException or JsonException or FileNotFoundException)
                {
                    await _outbox.RemoveAsync(item);
                    Report(item.Revision, "Sessie gewijzigd of niet leesbaar. Verstuur opnieuw.");
                    skipped = true;
                }
                finally { _sending = null; }
            }
        }
        catch (UnauthorizedAccessException)
        {
            ReportWaiting("Koppeling geweigerd. Ontkoppel de pc en koppel opnieuw.");
            return false;
        }
        catch (TransferStorageException)
        {
            ReportWaiting("Opslaan op pc mislukt. Controleer de vrije ruimte op de pc.");
        }
        catch (Exception)
        {
            ReportWaiting(Pending ? "Wacht op pc" : "Koppeling niet beschikbaar. Probeer opnieuw.");
        }
        finally
        {
            _current = null;
            _delivery.Release();
            if (_queueChanged)
            {
                _queueChanged = false;
                _ = DeliverAsync();
            }
        }
        return Pending;

        void ReportWaiting(string message)
        {
            Status = message;
            foreach (var item in items)
                _progress[item.Revision] = message;
            ProgressChanged?.Invoke();
        }
    }

    internal void DismissNotice() => NotifySelection = false;

    internal async Task ForgetAsync(string folder, bool audioOnly = false)
    {
        if (!Pending)
            return;
        var id = Guid.ParseExact(Path.GetFileName(folder), "N");
        var item = (await _outbox.ReadAsync()).FirstOrDefault(i => i.Session == id);
        if (item is null || (audioOnly && !item.Audio))
            return;
        _current?.Cancel();
        await _delivery.WaitAsync();
        try
        {
            await _outbox.RemoveAsync(item);
            _progress.Remove(item.Revision);
            ProgressChanged?.Invoke();
            Pending = (await _outbox.ReadAsync()).Length != 0;
            if (!Pending)
            {
                TransferJob.Cancel();
                Status = "Pc gekoppeld";
            }
        }
        finally { _delivery.Release(); }
        if (Pending)
            _ = DeliverAsync();
    }

    [RelayCommand]
    private async Task ClearAsync() => await ResetAsync(false);

    [RelayCommand]
    private async Task UnlinkAsync() => await ResetAsync(true);

    private async Task ResetAsync(bool unlink)
    {
        if (Pending && !await Application.Current!.Windows.First().Page!.DisplayAlertAsync(
                unlink ? "Pc ontkoppelen?" : "Wachtrij wissen?",
                "Wachtende overdrachten worden geannuleerd. De sessies blijven op je telefoon.",
                unlink ? "Ontkoppelen" : "Wissen", "Terug"))
            return;
        _current?.Cancel();
        await _delivery.WaitAsync();
        try
        {
            await _outbox.ClearAsync();
            TransferJob.Cancel();
            Pending = NotifySelection = false;
            _progress.Clear();
            ProgressChanged?.Invoke();
            if (unlink)
            {
                if (!storage.Remove(Key) && await storage.GetAsync(Key) is not null)
                    throw new IOException();
                _link = null;
                Automatic = Paired = false;
            }
            Status = unlink ? "Pc ontkoppeld" : "Wachtrij gewist";
        }
        catch (Exception) { Status = "Wissen mislukt. Probeer opnieuw."; }
        finally { _delivery.Release(); }
    }
}
