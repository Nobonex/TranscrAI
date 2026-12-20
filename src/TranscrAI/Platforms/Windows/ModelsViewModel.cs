using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class ModelsViewModel : ObservableObject
{
    private readonly LocalSpeechModel _files;
    private readonly IPreferences _preferences;
    private const string AssistantKey = "assistant.model";
    private int _assistantIndex;
    public SpeechModelViewModel Speech { get; }
    public string[] LanguageChoices { get; } = ["Automatisch", "Nederlands", "Engels"];
    public string[] AssistantNames { get; } = ModelAdvice.Assistants.Select(item => item.Name).ToArray();

    public ModelsViewModel(SpeechModelViewModel speech, LocalSpeechModel files, IPreferences preferences)
    {
        Speech = speech;
        _files = files;
        _preferences = preferences;
        LanguageChoice = Math.Clamp(preferences.Get("advice.language", 0), 0, 2);
        _assistantIndex = Math.Max(0, Array.FindIndex(ModelAdvice.Assistants,
            item => item.Id == preferences.Get(AssistantKey, "")));
    }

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
    public string AssistantDetails => $"{Assistant.DownloadSize} · Q4_K_M · {Assistant.License}";
    public string AssistantFile => Assistant.Files[0].Name;
    internal string ModelPath => _preferences.Get($"assistant.file.{Assistant.Id}", Path.Combine(_files.Folder, AssistantFile));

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
    [NotifyPropertyChangedFor(nameof(AssistantMissing))]
    public partial bool AssistantReady { get; private set; }

    [ObservableProperty]
    public partial string? AssistantStatus { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand), nameof(ChooseFileCommand))]
    [NotifyPropertyChangedFor(nameof(CanChangeAssistant))]
    public partial bool AssistantBusy { get; internal set; }

    public bool CanChangeAssistant => !AssistantBusy;
    public bool AssistantMissing => !AssistantReady;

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
        Speech.SelectForLanguage(Advice.Speech, LanguageChoice == 2 ? 1 : 0);
    }

    private void RefreshAssistant()
    {
        AssistantReady = File.Exists(ModelPath);
        AssistantStatus = AssistantReady ? "Beschikbaar op deze pc" : "Kies een bestaand GGUF-bestand of download het model.";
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
            await using var stream = await OpenVerifiedAsync(file.FullPath, Assistant, token);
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

    // Keep this read handle open while llama.cpp opens the same file. A user-selected
    // file can have changed since the previous launch.
    internal static async Task<FileStream> OpenVerifiedAsync(string path, SpeechModelOption model, CancellationToken token)
    {
        var file = model.Files[0];
        var input = File.OpenRead(path);
        try
        {
            if (input.Length != file.Bytes || Convert.ToHexString(await SHA256.HashDataAsync(input, token)) != file.Sha256)
                throw new InvalidDataException($"Het bestand komt niet overeen met {file.Name} van bartowski.");
            return input;
        }
        catch { await input.DisposeAsync(); throw; }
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
