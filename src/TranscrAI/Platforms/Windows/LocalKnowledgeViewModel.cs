using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class LocalKnowledgeViewModel : ObservableObject
{
    private readonly LocalSpeechModel _files;
    private readonly E5Cache _cache;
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
        _cache = new(files.ModelFolder(E5Embedding.Model));
        Index = new(store, _cache.Rent);
        _files = files;
        _capture = capture;
        RefreshStorage();
        if (Enabled) Status = "Ingeschakeld";
        else if (HasFiles) Status = "Uit · bestanden aanwezig";
    }

    private void RefreshStorage()
    {
        // A failed cleanup can leave just the tokenizer or a SQLite journal.
        // Keep removal available without re-enabling indexing or MCP search.
        Enabled = Index.Enabled;
        HasFiles = Index.HasFiles || _files.InstalledBytes(new[] { E5Embedding.Model }) is not null;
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
    public string ActionLabel => Enabled ? "Index bijwerken" : $"Downloaden · {E5Embedding.Model.DownloadSize}";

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
                await UpdateAsync(install: false);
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
        if (!Enabled && !await Application.Current!.Windows.First().Page!.DisplayAlertAsync(
            "Lokale kennisbank inschakelen?",
            $"Download Multilingual E5 Base ({E5Embedding.Model.DownloadSize}) van Hugging Face. " +
            "TranscrAI indexeert opgeslagen notities en transcripties op deze pc, ook privé en zonder project. " +
            "MCP-clients kunnen alleen gedeelde projecten doorzoeken.",
            "Downloaden en indexeren", "Annuleren"))
            return;
        if (_capture.IsRecordingOrFinishing)
        {
            Status = "Werk de index bij na de opname.";
            return;
        }
        await UpdateAsync(install: !Enabled);
    }

    private async Task UpdateAsync(bool install)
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
            if (install)
            {
                Status = "Model controleren…";
                await _files.InstallAsync(E5Embedding.Model, progress, token);
            }
            token.ThrowIfCancellationRequested();
            Status = "Index bijwerken…";
            var index = await Task.Run(() => Index.RefreshAsync(install, progress, token), token);
            Status = $"{index.Indexed:N0} fragmenten" + (index.Skipped > 0 ? $" · {index.Skipped} bronnen overgeslagen" : "");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Status = "Gestopt"; }
        catch (InsufficientModelStorageException) { Status = "Onvoldoende vrije schijfruimte voor het model."; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            Status = "Download mislukt. Controleer de verbinding en probeer opnieuw.";
        }
        catch (Exception ex) when (ex is NotebookException || KnowledgeBase.IsUnavailable(ex))
        {
            Status = "Indexeren mislukt. Probeer opnieuw of verwijder de kennisbank en installeer het model opnieuw.";
        }
        finally
        {
            _running = null;
            Busy = false;
            RefreshStorage();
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
            "Lokale kennisbank verwijderen?", "De index en Multilingual E5 Base worden verwijderd. " +
            "Je notities, opnames en MCP-projectrechten blijven behouden.", "Verwijderen", "Annuleren"))
            return;
        if (Busy) return;
        try
        {
            Index.Remove();
            _files.Remove(new[] { E5Embedding.Model });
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
