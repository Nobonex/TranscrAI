using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class WorkspaceViewModel(
    ThemePreferences theme, RecordingCaptureViewModel capture, SessionsViewModel sessions,
#if WINDOWS
    IPreferences preferences, RecordingSetupViewModel setupDraft, LocalSpeechModel files,
#elif ANDROID
    AndroidUpdateViewModel updates,
#endif
    SessionDetailViewModel detail) : ObservableObject
{
    public RecordingCaptureViewModel Capture { get; } = capture;
#if WINDOWS
    public TeamsRecordingViewModel Teams { get; } = new(capture, preferences, WindowsTeamsMonitor.WatchAsync);
    public WindowsUpdateViewModel Updates { get; } = new(preferences, Velopack.Locators.VelopackLocator.Current);
    public ModelsViewModel Models => Capture.Models;
    public DictionaryViewModel Dictionary => Detail.Dictionary;
    public RecordingChatViewModel Chat => field ??= new(Models);
    public bool ShowsChat => Section == WorkspaceSection.Chat;
    public bool ShowsModels => Section == WorkspaceSection.Models;
    public bool ShowsDictionary => Section == WorkspaceSection.Dictionary;
    public bool ShowsAccounts => Section == WorkspaceSection.Accounts;
    public bool ShowsWizard => Section == WorkspaceSection.Setup;
    public bool ShowsNavigation => !ShowsWizard;

    private const string FloatingMenuKey = "windows.floating-menu.enabled";

    public bool FloatingMenuEnabled
    {
        get;
        set
        {
            // Keep the stop control reachable even if a toggle arrives late.
            if (!value && !Capture.Quick.CanHide)
                return;
            if (SetProperty(ref field, value))
                preferences.Set(FloatingMenuKey, value);
        }
    } = preferences.Get(FloatingMenuKey, true);

    public SetupWizardViewModel Wizard => field ??= new(Models, Teams, Capture.ManualSetup, setupDraft, files, FinishWizardAsync);

    internal void InitializeWizard()
    {
        setupDraft.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RecordingSetupViewModel.UseMicrophone) or nameof(RecordingSetupViewModel.UseSystemAudio)
                or nameof(RecordingSetupViewModel.Discovering))
                Wizard.OnDeviceChoiceChanged();
        };
        if (!Models.HasCompletedSetup)
        {
            Wizard.Open(firstRun: true);
            Section = WorkspaceSection.Setup;
        }
    }

    internal async Task InitializeModelsAsync()
    {
        await Task.WhenAll(Models.InitializeAsync(), Capture.Model.CheckAsync());
        if (ShowsWizard)
            Wizard.ModelsReady();
    }

    [RelayCommand]
    private void OpenWizard()
    {
        if (!ShowsSettings || !Models.HasProfile || Models.AssistantBusy || !Models.Speech.CanSelectModel ||
            Models.Speech.Speakers.InstallCommand.IsRunning || Capture.Busy || Capture.HasOpenRecording)
            return;
        Teams.PauseForSetup();
        Wizard.Open(firstRun: false);
        Section = WorkspaceSection.Setup;
    }

    private async Task FinishWizardAsync(bool applied)
    {
        preferences.Set("setup.completed", true);
        Section = !Wizard.FirstRun ? WorkspaceSection.Settings :
            applied ? WorkspaceSection.Recording : WorkspaceSection.Sessions;
        if (Models.HasProfile)
            Teams.Start();
        await ReloadSessionsAsync();
    }

    partial void OnSectionChanged(WorkspaceSection oldValue, WorkspaceSection newValue)
    {
        if (oldValue == WorkspaceSection.Chat)
            Chat.Cancel();
        if (newValue is not (WorkspaceSection.SessionDetail or WorkspaceSection.Chat))
            Chat.Reset();
        OnPropertyChanged(nameof(ShowsChat));
        OnPropertyChanged(nameof(ShowsModels));
        OnPropertyChanged(nameof(ShowsDictionary));
        OnPropertyChanged(nameof(ShowsAccounts));
        if (oldValue == WorkspaceSection.Notebook)
            Book.Close();
        OnPropertyChanged(nameof(ShowsNotebook));
        OnPropertyChanged(nameof(ShowsWizard));
        OnPropertyChanged(nameof(ShowsNavigation));
        SelectNotes();
    }

    [RelayCommand]
    private Task OpenChatAsync(SavedSessionRow? row) => SwitchAsync(() => OpenChatCoreAsync(row));

    private async Task OpenChatCoreAsync(SavedSessionRow? row)
    {
        if (!Models.ChatEnabled || ShowsWizard)
            return;
        var origin = Section;
        if (row is not null)
        {
            if (!ShowsSessions || Detail.Busy || Detail.Documents.Busy)
                return;
            // Go directly to chat. Showing and immediately hiding the transcript
            // interrupts initialisation of the WinUI CollectionView.
            await Detail.LoadAsync(row.Recording);
        }
        else if (!ShowsDetail)
            return;
        var document = await Detail.PrepareChatAsync();
        if (Section != origin)
            return;
        if (document is null)
        {
            Section = WorkspaceSection.SessionDetail;
            return;
        }
        Chat.Open(document);
        Section = WorkspaceSection.Chat;
    }
#elif ANDROID
    public AndroidUpdateViewModel Updates { get; } = updates;
#endif
    public SessionsViewModel Sessions { get; } = sessions;
    public SessionDetailViewModel Detail { get; } = detail;
    public OpenAiSettingsViewModel Connections => Detail.Documents.Settings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSessions), nameof(ShowsRecording), nameof(ShowsSettings), nameof(ShowsDetail), nameof(SessionsSelected), nameof(ShowsRecordingShortcut))]
    public partial WorkspaceSection Section { get; set; }

    public bool ShowsSessions => Section == WorkspaceSection.Sessions;
    public bool ShowsRecording => Section == WorkspaceSection.Recording;
    public bool ShowsSettings => Section == WorkspaceSection.Settings;
    public bool ShowsDetail => Section == WorkspaceSection.SessionDetail;
    public bool SessionsSelected => ShowsSessions || ShowsDetail || Section == WorkspaceSection.Chat;
    public bool ShowsRecordingShortcut => !ShowsRecording && Capture.IsRecordingOrFinishing;

    internal void RefreshRecordingShortcut() => OnPropertyChanged(nameof(ShowsRecordingShortcut));

    public string[] Themes { get; } = ["Systeem", "Licht", "Donker"];

    public int ThemeIndex
    {
        get => theme.SavedTheme switch
        {
            AppTheme.Light => 1,
            AppTheme.Dark => 2,
            _ => 0
        };
        set
        {
            if (value is < 0 or > 2 || value == ThemeIndex)
                return;

            theme.Apply(value switch
            {
                1 => AppTheme.Light,
                2 => AppTheme.Dark,
                _ => AppTheme.Unspecified
            });
            OnPropertyChanged();
        }
    }

    [RelayCommand]
#if WINDOWS
    private Task NavigateAsync(WorkspaceSection section) => SwitchAsync(() => NavigateCoreAsync(section));

    private async Task NavigateCoreAsync(WorkspaceSection section)
#else
    private async Task NavigateAsync(WorkspaceSection section)
#endif
    {
#if WINDOWS
        if (ShowsRecording)
        {
            if (section == WorkspaceSection.Recording && !Capture.ShowsNewRecording)
                return;
            if (!await LeaveRecordingAsync())
                return;
        }
#endif
        if (ShowsDetail && section != WorkspaceSection.SessionDetail)
        {
            if (!await Detail.TryLeaveAsync())
                return;
            Detail.ClosePlayback();
        }
        Section = section;
#if WINDOWS
        if (ShowsNotebook)
            await Book.ReloadAsync(ActiveFolder);
        if (ShowsAccounts)
            await Sharing.ReloadAsync();
#endif
        if (section == WorkspaceSection.Sessions)
            await ReloadSessionsAsync();
        if (section == WorkspaceSection.Accounts || (OperatingSystem.IsAndroid() && section == WorkspaceSection.Settings))
            await Connections.ReloadAsync();

        if (section != WorkspaceSection.Recording)
            return;

        if (Capture.NewRecordingCommand.CanExecute(null))
            Capture.NewRecordingCommand.Execute(null);

#if WINDOWS
        if (Capture.Dictating)
            return;
#endif
        if (Capture.ShowsSetup && Capture.Setup.RefreshDevicesCommand.CanExecute(null))
            await Capture.Setup.RefreshDevicesCommand.ExecuteAsync(null);
#if ANDROID
        if (ShowsRecording && Capture.ShowsSetup)
            await Capture.Setup.PrepareRecordingAccessAsync();
#endif
    }

    public Task ReloadSessionsAsync()
    {
        var activeFolder = Capture.HasOpenRecording || Capture.Busy ? Capture.Folder : null;
#if WINDOWS
        if (Capture.Dictating)
            activeFolder = null;
#endif
        return Sessions.ReloadCommand.CanExecute(activeFolder)
            ? Sessions.ReloadCommand.ExecuteAsync(activeFolder)
            : Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenSessionAsync(SavedSessionRow? row) =>
        row is null ? Task.CompletedTask : LoadSessionAsync(row.Recording);

#if WINDOWS
    private Task LoadSessionAsync(LocalRecording session) => SwitchAsync(() => LoadSessionCoreAsync(session));

    private async Task LoadSessionCoreAsync(LocalRecording session)
#else
    private async Task LoadSessionAsync(LocalRecording session)
#endif
    {
#if WINDOWS
        if (ShowsDetail && Detail.Notes is { } current && current.Folder == session.Folder &&
            current.IsStandalone == session.IsNote)
        {
            ShowMatchingNotes();
            return;
        }
        if ((Capture.IsRecordingOrFinishing && Capture.Folder == session.Folder) || !await CanOpenSessionAsync())
            return;
        if (session.IsNote && await Book.ReloadAsync(ActiveFolder, NotebookStore.Id(session.Folder)))
        {
            Book.Search = null;
            Section = WorkspaceSection.Notebook;
            return;
        }
#else
        if (Detail.Busy || Detail.Documents.Busy)
            return;
#endif
        var origin = Section;
        await Detail.LoadAsync(session);
        if (Section == origin)
            Section = WorkspaceSection.SessionDetail;
#if WINDOWS
        SelectNotes();
        ShowMatchingNotes();
#endif
    }

    [RelayCommand]
    private async Task OpenLatestTranscriptAsync()
    {
        if (!Capture.TranscriptSaved || Capture.Busy || Capture.Folder is not { } folder ||
            !File.Exists(Path.Combine(folder, "transcript.json")))
            return;
        var createdAt = DateTimeOffset.Now;
#if WINDOWS
        createdAt = Capture.CreatedAt;
#endif
        await LoadSessionAsync(new LocalRecording(Capture.SessionTitle!, createdAt, Capture.Duration, "Transcript", folder));
    }

    [RelayCommand]
#if WINDOWS
    private Task DeleteSessionAsync() => SwitchAsync(DeleteSessionCoreAsync);

    private async Task DeleteSessionCoreAsync()
#else
    private async Task DeleteSessionAsync()
#endif
    {
        if (await Detail.DeleteAsync())
        {
            // The folder has already been deleted. Do not autosave edits to it.
            Section = WorkspaceSection.Sessions;
            await ReloadSessionsAsync();
        }
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        theme.Toggle();
        OnPropertyChanged(nameof(ThemeIndex));
    }
}

public enum WorkspaceSection
{
    Sessions,
    Recording,
    Settings,
    SessionDetail,
    Models,
    Accounts,
    Chat,
    Dictionary,
    Setup,
    Notebook
}
