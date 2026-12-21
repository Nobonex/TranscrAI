using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class SpeechModelViewModel : ObservableObject
{
    private const string PreferenceKey = "local-transcription-model";
    private readonly LocalSpeechModel _model;
    private readonly LocalTranscription _transcription;
    private readonly IPreferences _preferences;
    private int _selectedIndex;
    private int _whisperLanguage;
    private int _whisperModel;
    public SpeakerSettingsViewModel Speakers { get; }
#if ANDROID
    public InstalledModelsViewModel InstalledModels { get; }
#endif
    public string[] Languages { get; } = ["Nederlands", "Engels", OperatingSystem.IsAndroid() ? "Automatisch (Parakeet)" : "Automatisch"];
    public string Language => LanguageIndex switch { 1 => "en", 2 => "auto", _ => "nl" };
    public int LanguageIndex
    {
        get => SelectedModel == SpeechModelCatalog.Parakeet ? 2 : _whisperLanguage;
        set
        {
            if (!CanSelectModel || value is < 0 or > 2 || value == LanguageIndex)
                return;
            if (value == 2 && OperatingSystem.IsAndroid())
                SelectedIndex = SpeechModelCatalog.IndexOf(SpeechModelCatalog.Parakeet);
            else
            {
                _whisperLanguage = value;
                _preferences.Set("whisper-language", value);
                if (SelectedModel == SpeechModelCatalog.Parakeet)
                    SelectedIndex = _whisperModel;
                else
                    OnPropertyChanged();
            }
        }
    }


    public SpeechModelViewModel(LocalSpeechModel model, LocalTranscription transcription, IPreferences preferences)
    {
        Speakers = new SpeakerSettingsViewModel(model, preferences);
        _model = model;
        _transcription = transcription;
        _preferences = preferences;
        _whisperLanguage = Math.Clamp(preferences.Get("whisper-language", 0), 0, OperatingSystem.IsAndroid() ? 1 : 2);
        var saved = preferences.Get(PreferenceKey, SpeechModelCatalog.Small.Id);
        _selectedIndex = SpeechModelCatalog.IndexOf(SpeechModelCatalog.Find(saved) ?? SpeechModelCatalog.Small);
        var previous = SpeechModelCatalog.Find(preferences.Get("whisper-model", ""));
        _whisperModel = SelectedModel != SpeechModelCatalog.Parakeet ? SelectedIndex :
            SpeechModelCatalog.IndexOf(previous is null || previous == SpeechModelCatalog.Parakeet ? SpeechModelCatalog.Small : previous);
#if ANDROID
        InstalledModels = new(this, model);
#endif
    }

    public string Folder => _model.Folder;
#if WINDOWS
    internal void SelectForLanguage(SpeechModelOption option, int language, bool prepared = false)
    {
        if (!CanSelectModel)
            return;
        // Set the language before changing models: that starts validation and locks the picker.
        if (option != SpeechModelCatalog.Parakeet)
        {
            _whisperLanguage = language;
            _preferences.Set("whisper-language", language);
        }
        SelectModel(SpeechModelCatalog.IndexOf(option), prepared);
        OnPropertyChanged(nameof(LanguageIndex));
    }

    internal Task<bool> PrepareSelectionAsync(SpeechModelOption option, CancellationToken token) =>
        _transcription.PrepareAsync(option, cancellationToken: token);
#endif
    public string[] ModelNames { get; } = SpeechModelCatalog.Options.Select(option =>
        OperatingSystem.IsAndroid() ? option.Name : $"{option.Name} · {option.DownloadSize}").ToArray();
    public SpeechModelOption SelectedModel => SpeechModelCatalog.Options[SelectedIndex];
    public string ModelDetails => OperatingSystem.IsAndroid()
        ? $"{SelectedModel.DownloadSize} · {SelectedModel.Languages}" +
          (SelectedModel == SpeechModelCatalog.Large ? " · Live tekst kan flink achterlopen." : "")
        : SelectedModel.Languages;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set => SelectModel(value, prepared: false);
    }

    private void SelectModel(int value, bool prepared)
    {
        if (!CanSelectModel || value < 0 || value >= SpeechModelCatalog.Options.Count)
            return;
        if (SetProperty(ref _selectedIndex, value, nameof(SelectedIndex)))
        {
            if (SelectedModel != SpeechModelCatalog.Parakeet)
            {
                _whisperModel = SelectedIndex;
                _preferences.Set("whisper-model", SelectedModel.Id);
            }
            OnPropertyChanged(nameof(LanguageIndex));
            _preferences.Set(PreferenceKey, SelectedModel.Id);
            OnPropertyChanged(nameof(SelectedModel));
            OnPropertyChanged(nameof(ModelDetails));
            if (!prepared)
                _ = CheckAsync();
        }
        if (prepared)
        {
            NeedsDownload = false;
            IsReady = true;
            Status = $"{SelectedModel.Name} · Gereed";
        }
    }

    [ObservableProperty]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial bool NeedsDownload { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectModel))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectModel))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial bool SelectionLocked { get; set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "Model controleren…";

    public bool CanSelectModel => !IsBusy && !SelectionLocked;
    private bool CanDownload() => NeedsDownload && CanSelectModel;

    internal async Task RemoveAsync(SpeechModelOption option)
    {
        IsBusy = true;
        var selected = option == SelectedModel;
        if (selected)
        {
            IsReady = false;
            Status = "Model verwijderen…";
        }
        try
        {
            await _transcription.RemoveAsync(option);
            if (selected)
            {
                NeedsDownload = true;
                Status = "Niet geïnstalleerd";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (selected)
                await PrepareAsync(option, ProgressUpdates(), CancellationToken.None);
            throw;
        }
        finally { IsBusy = false; }
    }

    public async Task CheckAsync()
    {
        if (!CanSelectModel)
            return;

        IsBusy = true;
        IsReady = false;
        NeedsDownload = false;
        Status = "Model controleren…";
        try
        {
            await Speakers.CheckAsync();
            await PrepareAsync(SelectedModel, ProgressUpdates(), CancellationToken.None);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private async Task DownloadAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(60));
        var option = SelectedModel;
        var updates = ProgressUpdates();
        Status = "Download voorbereiden…";
        try
        {
            await _model.InstallAsync(option, updates, timeout.Token);
            await PrepareAsync(option, updates, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            Status = cancellationToken.IsCancellationRequested ? "Download geannuleerd." : "Download duurde te lang. Probeer opnieuw.";
        }
        catch (HttpRequestException)
        {
            Status = "Modeldownload mislukt. Controleer je verbinding en probeer opnieuw.";
        }
        catch (InvalidDataException ex)
        {
            Status = ex.Message;
        }
        catch (InsufficientModelStorageException)
        {
            Status = $"Onvoldoende opslagruimte voor {option.Name} ({option.DownloadSize}). Maak ruimte vrij en probeer opnieuw.";
        }
        catch (UnauthorizedAccessException)
        {
            Status = "TranscrAI kan niet schrijven naar de eigen modelmap. Herstart de app en probeer opnieuw.";
        }
        catch (IOException)
        {
            Status = "Model opslaan mislukt. Controleer de vrije opslagruimte en probeer opnieuw.";
        }
        finally { IsBusy = false; }
    }

    private async Task PrepareAsync(SpeechModelOption option, IProgress<string> progress, CancellationToken token)
    {
        try
        {
            IsReady = await _transcription.PrepareAsync(option, progress, token);
            NeedsDownload = !IsReady;
            Status = IsReady ? $"{option.Name} · Gereed" : "Niet geïnstalleerd of onvolledig";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "De modelmap is niet toegankelijk.";
        }
        catch (PlatformNotSupportedException ex)
        {
            NeedsDownload = false;
            Status = ex.Message;
        }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or
            EntryPointNotFoundException or TypeInitializationException or BadImageFormatException or
            NotSupportedException or OutOfMemoryException or ArgumentException)
        {
            NeedsDownload = false;
            Status = $"{option.Name} kon niet worden geladen op dit apparaat. Kies een ander model.";
        }
    }

    private Progress<string> ProgressUpdates() => new(message => { if (IsBusy) Status = message; });

    [RelayCommand]
    private void CancelDownload() => DownloadCommand.Cancel();
}
