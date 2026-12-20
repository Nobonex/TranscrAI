using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class SetupWizardViewModel(
    ModelsViewModel models, TeamsRecordingViewModel teams, RecordingSetupViewModel currentDevices,
    RecordingSetupViewModel draft, LocalSpeechModel files, Func<bool, Task> close) : ObservableObject
{
    private SetupPlan? _plan;
    internal bool FirstRun { get; private set; }
    private bool _manualSpeech;
    private int _languageIndex;
    private int _speechIndex;
    private int _assistantIndex;

    public RecordingSetupViewModel Devices { get; } = draft;
    public ModelsViewModel Models { get; } = models;
    public string Folder => files.Folder;
    public bool TeamsPaused => teams.Enabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSpeech), nameof(ShowsExtras), nameof(ShowsAudio), nameof(ShowsSummary),
        nameof(Heading), nameof(NextLabel), nameof(CanGoBack), nameof(CanContinue))]
    public partial int Step { get; private set; }

    public bool ShowsSpeech => Step == 0;
    public bool ShowsExtras => Step == 1;
    public bool ShowsAudio => Step == 2;
    public bool ShowsSummary => Step == 3;
    public string Heading => Step switch
    {
        0 => "Taal en transcriptie",
        1 => "Extra functies",
        2 => "Audiobronnen",
        _ => "Installatie"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExitLabel), nameof(CanGoBack), nameof(CanContinue), nameof(NextLabel), nameof(CanEdit))]
    public partial bool Busy { get; private set; }
    public bool CanEdit => !Busy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; private set; }
    public bool HasStatus => !string.IsNullOrEmpty(Status);

    [ObservableProperty]
    public partial bool Downloading { get; private set; }

    [ObservableProperty]
    public partial double Progress { get; private set; }

    public bool CanGoBack => Step > 0 && !Busy;
    public bool CanContinue => !Busy && (!ShowsSpeech || (Models.HasProfile && Models.Speech.CanSelectModel)) &&
        (!ShowsAudio || (!Devices.Discovering && (Devices.UseMicrophone || Devices.UseSystemAudio)));
    public string ExitLabel => Busy ? "Annuleren" : FirstRun ? "Overslaan" : "Sluiten";
    public string NextLabel => !ShowsSummary ? "Verder" : _plan is null ? "Controleren" :
        _plan.DownloadBytes == 0 ? "Toepassen" : "Installeren";
    public string Total => _plan is null ? "—" : SpeechModelOption.FormatSize(_plan.DownloadBytes);

    public int LanguageIndex
    {
        get => _languageIndex;
        set
        {
            if (value is < 0 or > 2 || !SetProperty(ref _languageIndex, value))
                return;
            if (!_manualSpeech || (Speech == SpeechModelCatalog.Parakeet && value != 0))
                RecommendSpeech();
            NotifyAdvice();
        }
    }

    public int SpeechIndex
    {
        get => _speechIndex;
        set
        {
            if (value < 0 || value >= SpeechModelCatalog.Options.Count || !SetProperty(ref _speechIndex, value))
                return;
            _manualSpeech = true;
            if (Speech == SpeechModelCatalog.Parakeet)
                LanguageIndex = 0;
            NotifyAdvice();
        }
    }

    public int AssistantIndex
    {
        get => _assistantIndex;
        set
        {
            if (value >= 0 && value < ModelAdvice.Assistants.Length && SetProperty(ref _assistantIndex, value))
                OnPropertyChanged(nameof(AssistantAdvice));
        }
    }

    private ModelAdvice Advice => ModelAdvice.For(Models.Profile?.MemoryGb ?? 0, Models.Profile?.Threads ?? 0, LanguageIndex == 0);
    private SpeechModelOption Speech => SpeechModelCatalog.Options[SpeechIndex];
    private SpeechModelOption Assistant => ModelAdvice.Assistants[AssistantIndex];
    public string Recommended => Advice.Speech.Name;
    public string Reason => Advice.Reason;
    public bool UsingAdvice => Speech == Advice.Speech;
    public string AssistantAdvice => Assistant == Advice.Assistant ? "Aanbevolen voor deze pc" :
        $"Aanbevolen: {Advice.Assistant.Name}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsAssistant))]
    public partial bool Chat { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsAssistant))]
    public partial bool Grammar { get; set; }

    public bool NeedsAssistant => Chat || Grammar;

    [ObservableProperty]
    public partial bool Speakers { get; set; }

    [ObservableProperty]
    public partial bool Teams { get; set; }

    [ObservableProperty]
    public partial SetupSummaryRow[] Summary { get; private set; } = [];

    internal void Open(bool firstRun)
    {
        FirstRun = firstRun;
        Step = 0;
        Status = null;
        _plan = null;
        _languageIndex = firstRun ? Models.LanguageChoice : (Models.Speech.LanguageIndex + 1) % 3;
        _manualSpeech = !firstRun;
        _speechIndex = firstRun ? SpeechModelCatalog.IndexOf(Advice.Speech) : Models.Speech.SelectedIndex;
        _assistantIndex = firstRun ? Array.IndexOf(ModelAdvice.Assistants, Advice.Assistant) : Models.AssistantIndex;
        Chat = !firstRun && Models.ChatEnabled;
        Grammar = Models.GrammarEnabled;
        Speakers = Models.Speech.Speakers.Enabled;
        Teams = teams.Enabled;
        Devices.ResetDraft();
        OnPropertyChanged(nameof(LanguageIndex));
        OnPropertyChanged(nameof(SpeechIndex));
        OnPropertyChanged(nameof(AssistantIndex));
        OnPropertyChanged(nameof(AssistantAdvice));
        OnPropertyChanged(nameof(TeamsPaused));
        OnPropertyChanged(nameof(ExitLabel));
        OnPropertyChanged(nameof(CanContinue));
        NotifyAdvice();
    }

    internal void ModelsReady()
    {
        if (!_manualSpeech)
            RecommendSpeech();
        if (FirstRun)
            AssistantIndex = Array.IndexOf(ModelAdvice.Assistants, Advice.Assistant);
        OnPropertyChanged(nameof(AssistantAdvice));
        OnPropertyChanged(nameof(CanContinue));
        NotifyAdvice();
    }

    private void NotifyAdvice()
    {
        OnPropertyChanged(nameof(Recommended));
        OnPropertyChanged(nameof(Reason));
        OnPropertyChanged(nameof(UsingAdvice));
    }

    [RelayCommand]
    private void RecommendSpeech()
    {
        _manualSpeech = false;
        SetProperty(ref _speechIndex, SpeechModelCatalog.IndexOf(Advice.Speech), nameof(SpeechIndex));
        NotifyAdvice();
    }

    internal void OnDeviceChoiceChanged() => OnPropertyChanged(nameof(CanContinue));

    [RelayCommand]
    private async Task BackAsync()
    {
        if (!CanGoBack)
            return;
        Busy = true;
        try
        {
            await Devices.StopDeviceWorkAsync();
            Status = null;
            Step--;
        }
        finally { Busy = false; }
    }

    [RelayCommand]
    private async Task ExitAsync()
    {
        if (Busy)
        {
            NextCommand.Cancel();
            return;
        }
        Busy = true;
        try
        {
            await Devices.StopDeviceWorkAsync();
            await close(false);
        }
        finally { Busy = false; }
    }

    internal async Task StopAsync()
    {
        NextCommand.Cancel();
        await Devices.StopDeviceWorkAsync();
        if (NextCommand.ExecutionTask is { } work)
            await work;
    }

    [RelayCommand]
    private async Task NextAsync(CancellationToken token)
    {
        if (!CanContinue)
            return;
        Status = null;
        if (ShowsSpeech)
        {
            Step++;
            return;
        }
        Busy = true;
        try
        {
            if (ShowsExtras)
            {
                await Devices.RefreshDevicesCommand.ExecuteAsync(null);
                token.ThrowIfCancellationRequested();
                Step++;
                return;
            }
            if (ShowsAudio)
            {
                await Devices.Levels.StopAsync();
                _plan = null;
                Summary = [];
                OnPropertyChanged(nameof(Total));
                Step++;
            }
            if (_plan is null)
            {
                Status = "Modelbestanden controleren…";
                _plan = await SetupPlan.CheckAsync(files, Speech, NeedsAssistant ? Assistant : null,
                    Models.ExternalPath(Assistant), Speakers ? SpeakerDiarization.Models : Array.Empty<SpeechModelOption>(), token);
                token.ThrowIfCancellationRequested();
                Summary = BuildSummary(_plan);
                Status = null;
                return;
            }

            var plan = _plan;
            Progress = 0;
            Downloading = plan.DownloadBytes > 0;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromHours(2));
            await plan.InstallAsync(files, (message, fraction) => (Status, Progress) = (message, fraction), timeout.Token);
            Downloading = false;
            Status = $"{Speech.Name} laden…";
            if (!await Models.Speech.PrepareSelectionAsync(Speech, token))
                throw new InvalidDataException("Het transcriptiemodel ontbreekt. Controleer de bestanden opnieuw.");
            if (Speakers)
            {
                await Models.Speech.Speakers.CheckAsync();
                if (!Models.Speech.Speakers.Ready)
                    throw new InvalidDataException("Sprekermodellen ontbreken. Controleer de bestanden opnieuw.");
            }

            // Do not change any selection or opt in to recording until all requested files are ready.
            token.ThrowIfCancellationRequested();
            Models.LanguageChoice = LanguageIndex;
            Models.Speech.SelectForLanguage(Speech, LanguageIndex switch { 1 => 0, 2 => 1, _ => 2 }, prepared: true);
            if (NeedsAssistant)
                Models.SelectAssistant(AssistantIndex, plan.UseExternalAssistant);
            Models.ChatEnabled = Chat;
            Models.GrammarEnabled = Grammar;
            Models.Speech.Speakers.Enabled = Speakers;
            currentDevices.ApplyDevices(Devices);
            teams.Enabled = Teams;
            Status = null;
            await close(true);
        }
        catch (OperationCanceledException)
        {
            Status = token.IsCancellationRequested ? "Geannuleerd. Je instellingen zijn ongewijzigd."
                : "De download duurde te lang. Controleer je verbinding en probeer opnieuw.";
        }
        catch (InsufficientModelStorageException) { Status = $"Maak {Total} vrij of kies kleinere modellen."; }
        catch (InvalidDataException ex) { Status = ex.Message; }
        catch (HttpRequestException) { Status = "Download mislukt. Controleer je verbinding en probeer opnieuw."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Controleer de vrije ruimte en toegang tot de modelmap. Probeer daarna opnieuw.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException or
            NotSupportedException or BadImageFormatException or TypeInitializationException or OutOfMemoryException or ArgumentException)
        {
            Status = $"{Speech.Name} kon niet worden geladen. Ga terug en kies een ander model.";
        }
        finally
        {
            if (Status is not null)
            {
                _plan = null;
                Summary = [];
            }
            Downloading = false;
            Busy = false;
            OnPropertyChanged(nameof(Total));
        }
    }

    private SetupSummaryRow[] BuildSummary(SetupPlan plan)
    {
        string Size(long bytes) => bytes == 0 ? "Beschikbaar" : SpeechModelOption.FormatSize(bytes);
        var rows = new List<SetupSummaryRow>
        {
            new($"Transcriptie · {Models.LanguageChoices[LanguageIndex]}", Speech.Name,
                Size(plan.Missing.Contains(Speech) ? Speech.DownloadBytes : 0))
        };
        if (NeedsAssistant)
            rows.Add(new(Chat && Grammar ? "Chat en grammatica" : Chat ? "Chat" : "Grammatica", Assistant.Name,
                Size(plan.Missing.Contains(Assistant) ? Assistant.DownloadBytes : 0)));
        if (Speakers)
            rows.Add(new("Sprekers", "pyannote en WeSpeaker",
                Size(plan.Missing.Where(SpeakerDiarization.Models.Contains).Sum(item => item.DownloadBytes))));
        if (Teams)
            rows.Add(new("Teams", "Automatisch opnemen", ""));
        if (Devices.UseMicrophone)
            rows.Add(new("Microfoon", Devices.Microphone?.Name ?? "Geen apparaat gekozen", ""));
        if (Devices.UseSystemAudio)
            rows.Add(new("Systeemgeluid", Devices.Output?.Name ?? "Geen apparaat gekozen", ""));
        return rows.ToArray();
    }
}

public sealed record SetupSummaryRow(string Label, string Value, string Download);
