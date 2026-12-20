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
    public string[] Languages { get; } = ["Nederlands", "Engels", "Automatisch (Parakeet)"];
    public string Language => LanguageIndex switch { 1 => "en", 2 => "auto", _ => "nl" };
    public int LanguageIndex
    {
        get => SelectedModel == SpeechModelCatalog.Parakeet ? 2 : _whisperLanguage;
        set
        {
            if (!CanSelectModel || value is < 0 or > 2 || value == LanguageIndex)
                return;
            if (value == 2)
                SelectedIndex = SpeechModelCatalog.Options.ToList().IndexOf(SpeechModelCatalog.Parakeet);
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
        _whisperLanguage = preferences.Get("whisper-language", 0) == 1 ? 1 : 0;
        var saved = preferences.Get(PreferenceKey, SpeechModelCatalog.Small.Id);
        _selectedIndex = Math.Max(0, Array.FindIndex(SpeechModelCatalog.Options.ToArray(), option => option.Id == saved));
        if (SelectedModel != SpeechModelCatalog.Parakeet)
            _whisperModel = SelectedIndex;
    }

    public string Folder => _model.Folder;
#if WINDOWS
    internal void SelectForLanguage(SpeechModelOption option, int language)
    {
        if (!CanSelectModel)
            return;
        // Set the language before changing models: that starts validation and locks the picker.
        if (option != SpeechModelCatalog.Parakeet)
        {
            _whisperLanguage = language;
            _preferences.Set("whisper-language", language);
        }
        SelectedIndex = SpeechModelCatalog.Options.ToList().IndexOf(option);
        OnPropertyChanged(nameof(LanguageIndex));
    }
#endif
    public string[] ModelNames { get; } = SpeechModelCatalog.Options.Select(option => option.Name).ToArray();
    public SpeechModelOption SelectedModel => SpeechModelCatalog.Options[SelectedIndex];
    public string ModelDetails => $"{SelectedModel.DownloadSize} · {SelectedModel.Languages}" +
        (OperatingSystem.IsAndroid() && SelectedModel == SpeechModelCatalog.Large
            ? " · Live tekst kan flink achterlopen." : "");

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (!CanSelectModel || value < 0 || value >= SpeechModelCatalog.Options.Count ||
                !SetProperty(ref _selectedIndex, value))
                return;
            if (SelectedModel != SpeechModelCatalog.Parakeet)
                _whisperModel = SelectedIndex;
            OnPropertyChanged(nameof(LanguageIndex));
            _preferences.Set(PreferenceKey, SelectedModel.Id);
            OnPropertyChanged(nameof(SelectedModel));
            OnPropertyChanged(nameof(ModelDetails));
            _ = CheckAsync();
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
            Status = IsReady ? $"{option.Name} is gereed voor offline transcriptie." : "Nog niet geïnstalleerd of onvolledig.";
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
