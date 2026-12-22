using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class LocalKnowledgeViewModel : ObservableObject
{
    private readonly LocalSpeechModel _files;
    private readonly E5Cache _cache;
    private static readonly E5Model[] Models = [E5Model.Small, E5Model.Base];
    private static readonly SpeechModelOption[] Options = Models.Select(model => model.Option).ToArray();
    private E5Model? _active;
    private int _modelIndex;
    private bool _chosen;
    internal KnowledgeBase Index { get; }
    private readonly RecordingCaptureViewModel _capture;
    private readonly string _root;
    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _pending;
    private CancellationTokenSource? _running;
    private bool _closed;
    private bool _dirty;

    internal LocalKnowledgeViewModel(NotebookStore store, LocalSpeechModel files, RecordingCaptureViewModel capture)
    {
        _root = store.AppData;
        _cache = new(model => files.ModelFolder(model.Option));
        Index = new(store, _cache.Rent);
        _files = files;
        _capture = capture;
        RefreshStorage();
        if (_active is not null)
        {
            _modelIndex = Array.IndexOf(Models, _active);
            Status = "Ingeschakeld";
        }
        else if (Enabled) Status = "Index niet beschikbaar. Probeer opnieuw.";
        else if (HasFiles) Status = "Uit · bestanden aanwezig";
    }

    private void RefreshStorage()
    {
        // A failed cleanup can leave just the tokenizer or a SQLite journal.
        // Keep removal available without re-enabling indexing or MCP search.
        Enabled = Index.Enabled;
        HasFiles = Index.HasFiles || _files.InstalledBytes(Options) is not null;
        try { _active = Index.ActiveModel; }
        catch (Exception ex) when (KnowledgeBase.IsUnavailable(ex)) { _active = null; }
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(ActionLabel));
    }

    public string Heading => _active is null ? "Lokale kennisbank" : $"Lokale kennisbank · {_active.Option.Name}";
    public string[] ModelNames { get; } =
        [$"Licht · E5 Small · {E5Model.Small.Option.DownloadSize}", $"Standaard · E5 Base · {E5Model.Base.Option.DownloadSize}"];
    public int ModelIndex
    {
        get => _modelIndex;
        set
        {
            if (!Busy && value >= 0 && value < Models.Length && SetProperty(ref _modelIndex, value))
            {
                _chosen = true;
                OnPropertyChanged(nameof(ActionLabel));
            }
        }
    }

    [ObservableProperty]
    public partial string? Advice { get; private set; }

    internal void Recommend(int memoryGb, int threads)
    {
        var model = E5Model.Recommend(memoryGb, threads);
        Advice = model == E5Model.Small ? "Advies: E5 Small" : "Advies: E5 Base";
        if (!Enabled && !_chosen && !Busy)
        {
            _modelIndex = Array.IndexOf(Models, model);
            OnPropertyChanged(nameof(ModelIndex));
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionLabel))]
    public partial bool Enabled { get; private set; }

    [ObservableProperty]
    public partial bool HasFiles { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "Uit";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Idle))]
    public partial bool Busy { get; private set; }

    public bool Idle => !Busy;
    public string ActionLabel => !Enabled ? "Downloaden" :
        _active == Models[ModelIndex] ? "Index bijwerken" : "Model wisselen";

    internal void Start(bool refresh = true)
    {
        if (!Enabled || _closed || _watcher is not null)
            return;
        try
        {
            _watcher = new FileSystemWatcher(_root, "*.json") { IncludeSubdirectories = true };
            _watcher.Changed += Changed;
            _watcher.Created += Changed;
            _watcher.Deleted += Changed;
            _watcher.Renamed += Changed;
            _watcher.Error += (_, _) => MainThread.BeginInvokeOnMainThread(Schedule);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (KnowledgeBase.IsUnavailable(ex))
        {
            StopWatching();
            Status = "Automatisch bijwerken lukt niet. Kies Index bijwerken.";
        }
        if (refresh) Schedule();
    }

    private void Changed(object sender, FileSystemEventArgs e)
    {
        if (Path.GetFileName(e.Name) is SessionNote.FileName or "transcript.json")
            MainThread.BeginInvokeOnMainThread(Schedule);
    }

    // Coalesce editor autosaves, including edits made by a separate stdio process.
    private async void Schedule()
    {
        if (_closed || !Enabled)
            return;
        _dirty = true;
        if (Busy || _capture.IsRecordingOrFinishing)
            return;
        _pending?.Cancel();
        using var pending = _pending = new CancellationTokenSource();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), pending.Token);
            if (!pending.IsCancellationRequested && !Busy && !_closed && Enabled && !_capture.IsRecordingOrFinishing)
                await UpdateAsync();
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        finally { if (_pending == pending) _pending = null; }
    }

    internal void CaptureChanged()
    {
        if (_capture.IsRecordingOrFinishing)
        {
            _dirty = true;
            _running?.Cancel();
        }
        else if (_dirty)
            Schedule();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (Busy || _closed)
            return;
        var selected = Models[ModelIndex];
        var install = selected != _active;
        if (install)
        {
            var message = $"Download {selected.Option.Name} ({selected.Option.DownloadSize}) van Hugging Face. " +
                (Enabled ? "TranscrAI bouwt de index opnieuw op en verwijdert daarna het vorige model. " +
                    "Je notities, transcripties en projectrechten blijven behouden." :
                    "TranscrAI indexeert opgeslagen notities en transcripties op deze pc, ook privé en zonder project. " +
                    "MCP-clients kunnen alleen gedeelde projecten doorzoeken.");
            if (!await Application.Current!.Windows.First().Page!.DisplayAlertAsync(
                Enabled ? "Zoekmodel wisselen?" : "Lokale kennisbank inschakelen?", message,
                "Downloaden en indexeren", "Annuleren"))
                return;
        }
        if (_capture.IsRecordingOrFinishing)
        {
            Status = "Werk de index bij na de opname.";
            return;
        }
        await UpdateAsync(install ? selected : null);
    }

    private async Task UpdateAsync(E5Model? install = null)
    {
        if (Busy || _closed) return;
        _pending?.Cancel();
        _dirty = false;
        Busy = true;
        using var running = _running = new CancellationTokenSource();
        var token = running.Token;
        var progress = new Progress<string>(message =>
        {
            if (_running == running && !token.IsCancellationRequested) Status = message;
        });
        try
        {
            using var guard = install is null ? null : Index.LockInstallation();
            if (install is not null)
            {
                if (Index.ActiveModel != _active)
                    throw new IOException("De kennisbank is gewijzigd.");
                Status = "Model controleren…";
                await _files.InstallAsync(install.Option, progress, token);
            }
            token.ThrowIfCancellationRequested();
            Status = "Index bijwerken…";
            var index = await Task.Run(() => install is null
                ? Index.RefreshAsync(false, progress, token)
                : Index.RebuildAsync(install, progress, token), token);
            Status = $"{index.Indexed:N0} fragmenten" + (index.Skipped > 0 ? $" · {index.Skipped} bronnen overgeslagen" : "");
            if (install is not null && _active is not null && install != _active)
            {
                try { _files.Remove(new[] { _active.Option }); }
                catch (Exception ex) when (KnowledgeBase.IsUnavailable(ex))
                {
                    Status += " · Vorig model nog aanwezig";
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Status = "Gestopt"; }
        catch (InsufficientModelStorageException) { Status = "Onvoldoende vrije schijfruimte voor het model."; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            Status = "Download mislukt. Controleer de verbinding en probeer opnieuw.";
        }
        catch (Exception ex) when (ex is NotebookException || KnowledgeBase.IsUnavailable(ex))
        {
            Status = install is not null && Enabled
                ? "Wisselen mislukt. Wacht tot zoekopdrachten klaar zijn en probeer opnieuw."
                : "Indexeren mislukt. Probeer opnieuw of verwijder de kennisbank en installeer het model opnieuw.";
        }
        finally
        {
            _running = null;
            Busy = false;
            RefreshStorage();
            if (install is not null && install != _active) _cache.Clear();
            if (Enabled && _watcher is null) Start(refresh: false);
            if (_dirty) Schedule();
        }
    }

    [RelayCommand]
    private void Cancel() => _running?.Cancel();

    [RelayCommand]
    private async Task RemoveAsync()
    {
        if (Busy || !await Application.Current!.Windows.First().Page!.DisplayAlertAsync(
            "Lokale kennisbank verwijderen?", "De index en de gedownloade E5-modellen worden verwijderd. " +
            "Je notities, opnames en MCP-projectrechten blijven behouden.", "Verwijderen", "Annuleren"))
            return;
        if (Busy) return;
        try
        {
            using var guard = Index.LockInstallation();
            Index.Remove();
            _cache.Clear();
            _files.Remove(Options);
            Status = "Uit";
        }
        catch (Exception ex) when (KnowledgeBase.IsUnavailable(ex))
        {
            Status = "Verwijderen niet voltooid. Wacht tot zoekopdrachten en downloads klaar zijn en probeer opnieuw.";
        }
        finally
        {
            RefreshStorage();
            if (!Enabled) StopWatching();
        }
    }

    private void StopWatching()
    {
        _pending?.Cancel();
        _watcher?.Dispose();
        _watcher = null;
    }

    internal void Close()
    {
        _closed = true;
        StopWatching();
        _running?.Cancel();
        _cache.Dispose();
    }
}
