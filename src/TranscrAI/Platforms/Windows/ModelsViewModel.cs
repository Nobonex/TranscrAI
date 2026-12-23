using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class ModelsViewModel : ObservableObject
{
    private readonly LocalSpeechModel _files;
    private readonly IPreferences _preferences;
    internal PersonalDictionary Dictionary { get; }
    private const string AssistantKey = "assistant.model";
    private const string ChatKey = "assistant.chat";
    private const string GrammarKey = "assistant.grammar";
    private int _assistantIndex;
    public SpeechModelViewModel Speech { get; }
    public InstalledModelsViewModel InstalledModels { get; }
    public string[] LanguageChoices { get; } = ["Automatisch", "Nederlands", "Engels"];
    public string[] AssistantNames { get; } = ModelAdvice.Assistants.Select(item => $"{item.Name} · {item.DownloadSize}").ToArray();

    public ModelsViewModel(SpeechModelViewModel speech, LocalSpeechModel files, IPreferences preferences,
        PersonalDictionary dictionary)
    {
        Speech = speech;
        _files = files;
        _preferences = preferences;
        Dictionary = dictionary;
        // Keep chat visible on upgrade. Skipping first-run setup leaves all optional features off.
        var upgrade = !preferences.ContainsKey("setup.completed") &&
            (preferences.Get("advice.presented", false) || preferences.ContainsKey("local-transcription-model"));
        HasCompletedSetup = preferences.Get("setup.completed", upgrade);
        ChatEnabled = preferences.Get(ChatKey, upgrade);
        GrammarEnabled = preferences.Get(GrammarKey, false);
        LanguageChoice = Math.Clamp(preferences.Get("advice.language", 0), 0, 2);
        var saved = preferences.Get(AssistantKey, "");
        var assistant = ModelAdvice.Assistants.FirstOrDefault(item => item.Id == saved) ?? ModelAdvice.Compact;
        _assistantIndex = Array.IndexOf(ModelAdvice.Assistants, assistant);
        InstalledModels = new(speech, files, this);
    }

    internal bool HasCompletedSetup { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Recommendation), nameof(Reason), nameof(HasProfile), nameof(Detecting))]
    public partial ComputerProfile? Profile { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Recommendation), nameof(Reason))]
    public partial int LanguageChoice { get; set; }

    partial void OnLanguageChoiceChanged(int value)
    {
        if (value is >= 0 and <= 2)
            _preferences.Set("advice.language", value);
    }

    public bool HasProfile => Profile is not null;
    public bool Detecting => !HasProfile;
    private ModelAdvice Advice => ModelAdvice.For(Profile?.MemoryGb ?? 0, Profile?.Threads ?? 0, LanguageChoice == 0);
    public string Recommendation => $"{Advice.Speech.Name}  +  {Advice.Assistant.Name}";
    public string Reason => Advice.Reason;
    public SpeechModelOption Assistant => ModelAdvice.Assistants[AssistantIndex];
    public string AssistantDetails => $"Q4_K_M · {Assistant.License}";
    public string AssistantFile => Assistant.Files[0].Name;
    internal string? ExternalPath(SpeechModelOption assistant) =>
        _preferences.Get<string?>($"assistant.file.{assistant.Id}", null);
    internal string ModelPath => ExternalPath(Assistant) ?? Path.Combine(_files.Folder, AssistantFile);

    public int AssistantIndex
    {
        get => _assistantIndex;
        set
        {
            if (AssistantBusy || value < 0 || value >= AssistantNames.Length || !SetProperty(ref _assistantIndex, value))
                return;
            _preferences.Set(AssistantKey, Assistant.Id);
            OnPropertyChanged(nameof(Assistant));
            OnPropertyChanged(nameof(AssistantDetails));
            OnPropertyChanged(nameof(AssistantFile));
            RefreshAssistant();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AssistantMissing), nameof(CanToggleGrammar))]
    public partial bool AssistantReady { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAssistantStatus))]
    public partial string? AssistantStatus { get; private set; }

    public bool HasAssistantStatus => !string.IsNullOrEmpty(AssistantStatus);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand), nameof(ChooseFileCommand))]
    [NotifyPropertyChangedFor(nameof(CanChangeAssistant))]
    public partial bool AssistantBusy { get; internal set; }

    public bool CanChangeAssistant => !AssistantBusy;
    public bool AssistantMissing => !AssistantReady;

    [ObservableProperty]
    public partial bool ChatEnabled { get; set; }

    partial void OnChatEnabledChanged(bool value) => _preferences.Set(ChatKey, value);

    internal void SelectAssistant(int index, bool useExternalFile)
    {
        if (!useExternalFile)
            _preferences.Remove($"assistant.file.{ModelAdvice.Assistants[index].Id}");
        AssistantIndex = index;
        RefreshAssistant();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleGrammar))]
    public partial bool GrammarEnabled { get; set; }

    public bool CanToggleGrammar => AssistantReady || GrammarEnabled;

    partial void OnGrammarEnabledChanged(bool value) => _preferences.Set(GrammarKey, value);

    internal async Task<(GrammarResult? Result, string Message)> CorrectAsync(
        TranscriptSegment[] input, string language, Action<string> status, CancellationToken token, Vocabulary? words = null)
    {
        if (AssistantBusy)
            return (null, "Het lokale model is in gebruik. Probeer de correctie later opnieuw.");
        if (!AssistantReady)
            return (null, "Kies of download eerst een taalmodel onder Modellen → Chat en grammatica.");
        var path = ModelPath;
        var model = Assistant;
        words ??= Dictionary.Current;
        var active = true;
        AssistantBusy = true;
        try
        {
            status("Modelbestand controleren…");
            var progress = new Progress<string>(message =>
            {
                if (active && !token.IsCancellationRequested)
                    status(message);
            });
            var result = await Task.Run(() => LocalGrammar.CorrectAsync(
                path, model, input, language, words, progress, token), token);
            token.ThrowIfCancellationRequested();
            return (result, result.Summary);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return (null, "Grammaticacorrectie geannuleerd.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MarkInvalid();
            return (null, "Controleer het taalmodel onder Modellen → Chat en grammatica.");
        }
        catch (Exception ex) when (ex is LLama.Exceptions.RuntimeError or InvalidOperationException or
            ArgumentException or NotSupportedException or DllNotFoundException or EntryPointNotFoundException or
            BadImageFormatException or TypeInitializationException or OutOfMemoryException or TimeoutException)
        {
            return (null, "Correctie mislukt. Probeer opnieuw of kies een kleiner taalmodel onder Modellen.");
        }
        finally
        {
            active = false;
            AssistantBusy = false;
        }
    }

    internal async Task InitializeAsync()
    {
        Profile = await Task.Run(ComputerProfile.Detect);
        if (!_preferences.ContainsKey(AssistantKey) && !AssistantBusy)
            AssistantIndex = Array.IndexOf(ModelAdvice.Assistants, Advice.Assistant);
        if (!AssistantBusy)
            RefreshAssistant();
    }

    [RelayCommand]
    private void Apply()
    {
        if (!Speech.CanSelectModel || AssistantBusy || !HasProfile)
            return;
        AssistantIndex = Array.IndexOf(ModelAdvice.Assistants, Advice.Assistant);
        Speech.SelectForLanguage(Advice.Speech, LanguageChoice switch { 1 => 0, 2 => 1, _ => 2 });
    }

    internal bool HasLocalAssistant(SpeechModelOption option) =>
        _files.InstalledBytes(new[] { option }) == option.DownloadBytes;

    private void RefreshAssistant()
    {
        AssistantReady = ExternalPath(Assistant) is { } path ? File.Exists(path) : HasLocalAssistant(Assistant);
        AssistantStatus = AssistantReady ? "Beschikbaar" : null;
    }

    internal void RemoveAssistant(SpeechModelOption option, bool unlink)
    {
        if (unlink)
            _preferences.Remove($"assistant.file.{option.Id}");
        else
            _files.Remove(new[] { option });

        if (Assistant != option || (!unlink && ExternalPath(option) is not null))
            return;
        RefreshAssistant();
        if (!AssistantReady)
            ChatEnabled = GrammarEnabled = false;
    }

    [RelayCommand(CanExecute = nameof(CanChangeAssistant))]
    private async Task ChooseFileAsync(CancellationToken token)
    {
        AssistantBusy = true;
        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = $"Kies {AssistantFile}",
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    [DevicePlatform.WinUI] = new[] { ".gguf" }
                })
            });
            if (file is null)
                return;
            AssistantStatus = "Modelbestand controleren…";
            await using var stream = await LocalAssistant.OpenVerifiedAsync(file.FullPath, Assistant, token);
            _preferences.Set($"assistant.file.{Assistant.Id}", file.FullPath);
            RefreshAssistant();
        }
        catch (InvalidDataException ex) { AssistantStatus = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException
            or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            AssistantStatus = "Kies een leesbaar GGUF-bestand op deze pc.";
        }
        finally { AssistantBusy = false; }
    }

    [RelayCommand]
    private void CancelInstall() => InstallCommand.Cancel();

    [RelayCommand(CanExecute = nameof(CanChangeAssistant))]
    private async Task InstallAsync(CancellationToken token)
    {
        AssistantBusy = true;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromHours(2));
            AssistantStatus = "Download voorbereiden…";
            var progress = new Progress<string>(text => { if (InstallCommand.IsRunning) AssistantStatus = text; });
            await _files.InstallAsync(Assistant, progress, timeout.Token);
            _preferences.Remove($"assistant.file.{Assistant.Id}");
            RefreshAssistant();
        }
        catch (OperationCanceledException) { AssistantStatus = token.IsCancellationRequested ? "Download geannuleerd." : "Download duurde te lang."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or InvalidDataException)
        {
            AssistantStatus = "Installatie mislukt. Controleer je verbinding en vrije schijfruimte.";
        }
        finally { AssistantBusy = false; }
    }

    internal void MarkInvalid()
    {
        AssistantReady = false;
        AssistantStatus = "Modelbestand ontbreekt of is gewijzigd. Kies het opnieuw of download het model.";
    }
}
