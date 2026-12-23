using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class WorkspaceViewModel(
    ThemePreferences theme, RecordingCaptureViewModel capture, SessionsViewModel sessions,
#if WINDOWS
    IPreferences preferences, RecordingSetupViewModel setupDraft, LocalSpeechModel files, ISecureStorage storage,
#elif ANDROID
    AndroidUpdateViewModel updates, PhoneTransferViewModel transfer,
#endif
    SessionDetailViewModel detail) : ObservableObject
{
    public RecordingCaptureViewModel Capture { get; } = capture;
#if WINDOWS
    public WindowsTransferViewModel Transfer { get; } = new(storage);
    public TeamsRecordingViewModel Teams { get; } = new(capture, preferences, WindowsTeamsMonitor.WatchAsync);
    public WindowsUpdateViewModel Updates { get; } = new(preferences, Velopack.Locators.VelopackLocator.Current);
    public ModelsViewModel Models => Capture.Models;
    public DictionaryViewModel Dictionary => Detail.Dictionary;
    public RecordingChatViewModel Chat => field ??= new(Models);
    public RecordingChatViewModel LibraryChat => field ??= new(Models, new NotebookStore(FileSystem.AppDataDirectory),
        () => ActiveFolder, Sharing.Knowledge.Index);
    public RecordingChatViewModel ActiveChat => ShowsLibraryChat ? LibraryChat : Chat;
    public bool ShowsLibraryChat => Section == WorkspaceSection.LibraryChat;
    public bool ShowsChat => Section is WorkspaceSection.Chat or WorkspaceSection.LibraryChat;
    public bool ShowsModels => Section == WorkspaceSection.Models;
    public bool ShowsDictionary => Section == WorkspaceSection.Dictionary;
    public bool ShowsAccounts => Section == WorkspaceSection.Accounts;
    public bool ShowsWizard => Section == WorkspaceSection.Setup;
    public bool ShowsNavigation => !ShowsWizard;

    private const string FloatingMenuKey = "windows.floating-menu.enabled";
    private const string MinimizeToTrayKey = "windows.minimize-to-tray";

    public bool MinimizeToTray
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                preferences.Set(MinimizeToTrayKey, value);
        }
    } = preferences.Get(MinimizeToTrayKey, false);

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
        if (Models.Profile is { } profile)
            Sharing.Knowledge.Recommend(profile.MemoryGb, profile.Threads);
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
        await InitializeSessionsAsync();
    }

    partial void OnSectionChanged(WorkspaceSection oldValue, WorkspaceSection newValue)
    {
        if (oldValue == WorkspaceSection.Accounts)
            Transfer.CancelInvite();
        if (oldValue == WorkspaceSection.Chat)
            Chat.Cancel();
        if (oldValue == WorkspaceSection.LibraryChat)
            LibraryChat.Cancel();
        if (newValue is not (WorkspaceSection.SessionDetail or WorkspaceSection.Chat))
            Chat.Reset();
        OnPropertyChanged(nameof(ActiveChat));
        OnPropertyChanged(nameof(ShowsLibraryChat));
        OnPropertyChanged(nameof(ShowsChat));
        OnPropertyChanged(nameof(ShowsModels));
        OnPropertyChanged(nameof(ShowsDictionary));
        OnPropertyChanged(nameof(ShowsAccounts));
        if (oldValue == WorkspaceSection.Notebook)
            Book.Close();
        OnPropertyChanged(nameof(ShowsNotebook));
        OnPropertyChanged(nameof(ShowsWizard));
        OnPropertyChanged(nameof(ShowsNavigation));
        HighlightSession();
    }

    [RelayCommand]
    private Task OpenChatAsync() => SwitchAsync(async () =>
    {
        if (!Models.ChatEnabled || !ShowsDetail)
            return;
        var document = await Detail.PrepareChatAsync();
        if (document is null)
            return;
        Chat.Open(document);
        Section = WorkspaceSection.Chat;
    });

    internal Task OpenChatSourceAsync(RecordingSourceLink source, Action<int> showPassage) => SwitchAsync(async () =>
    {
        if (!ShowsChat)
            return;
        if (!ShowsLibraryChat)
        {
            Section = WorkspaceSection.SessionDetail;
            showPassage(source.Number);
            return;
        }
        if (source.FolderId is not { } id)
            return;
        if (source.Passage is not { } number)
        {
            Book.Search = null;
            Section = WorkspaceSection.Notebook;
            await Book.ReloadAsync(ActiveFolder, id);
            return;
        }
        Sessions.Search = null;
        await ReloadSessionsAsync();
        var row = Sessions.VisibleSessions.FirstOrDefault(r => NotebookStore.Id(r.Recording.Folder) == id);
        if (row is { HasTranscript: true })
        {
            await LoadSessionCoreAsync(row.Recording);
            // A re-transcription or edit since the answer may have changed the order.
            if (ShowsDetail && Detail.Notes?.Id == id &&
                Detail.Passages.Where(p => !string.IsNullOrWhiteSpace(p.Text)).ElementAtOrDefault(number - 1) is { } passage &&
                passage.Offset == source.Offset && passage.Text.Contains(source.Text, StringComparison.Ordinal))
            {
                showPassage(number);
                return;
            }
        }
        await Application.Current!.Windows.First().Page!.DisplayAlertAsync("Passage niet gevonden",
            "De opname is gewijzigd of verwijderd. Stel de vraag opnieuw.", "Sluiten");
    });

    internal Task InitializeSessionsAsync() => ShowsSessions
        ? SwitchAsync(ShowSessionsAsync) : ReloadSessionsAsync();

    [RelayCommand]
    private Task OpenReceivedSessionAsync() => SwitchAsync(async () =>
    {
        if (Transfer.ReceivedFolder is not { } folder)
            return;
        Sessions.Search = null;
        await ReloadSessionsAsync();
        if (Sessions.VisibleSessions.FirstOrDefault(row => row.Recording.Folder == folder) is { } received)
            await LoadSessionCoreAsync(received.Recording);
        else if (Transfer.ReceivedFolder == folder)
            Transfer.ClearReceipt("Sessie niet gevonden. Verstuur of importeer de sessie opnieuw.");
    });

    private async Task ShowSessionsAsync()
    {
        Section = WorkspaceSection.Sessions;
        Sessions.Search = null;
        await ReloadSessionsAsync();
        if (ShowsSessions && Sessions.VisibleSessions.FirstOrDefault() is { } first)
            await LoadSessionCoreAsync(first.Recording);
    }
#elif ANDROID
    public AndroidUpdateViewModel Updates { get; } = updates;
    public PhoneTransferViewModel Transfer { get; } = transfer;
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
        if (section == WorkspaceSection.LibraryChat && !Models.ChatEnabled)
            return;
        if (section == WorkspaceSection.Sessions && ShowsDetail && !Detail.ShowsDocuments && Detail.Notes?.IsStandalone == false)
        {
            Sessions.Search = null;
            await ReloadSessionsAsync();
            return;
        }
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
#if WINDOWS
        if (section == WorkspaceSection.Sessions)
        {
            await ShowSessionsAsync();
            return;
        }
#endif
        Section = section;
#if WINDOWS
        if (ShowsModels)
            Models.InstalledModels.Refresh();
        if (ShowsDictionary)
            await Dictionary.LoadAsync();
        if (ShowsNotebook)
            await Book.ReloadAsync(ActiveFolder);
        if (ShowsAccounts)
            await Sharing.ReloadAsync();
#else
        if (section == WorkspaceSection.Settings)
            Capture.Model.InstalledModels.Refresh();
        if (section == WorkspaceSection.Sessions)
            await ReloadSessionsAsync();
#endif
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
        if (session.IsNote || (ShowsDetail && !Detail.ShowsDocuments && Detail.Notes?.Folder == session.Folder))
            return;
        if ((Capture.IsRecordingOrFinishing && Capture.Folder == session.Folder) || !await CanOpenSessionAsync())
            return;
#else
        if (Detail.Busy || Detail.Documents.Busy)
            return;
#endif
        var origin = Section;
        await Detail.LoadAsync(session);
        if (Section == origin)
            Section = WorkspaceSection.SessionDetail;
#if WINDOWS
        HighlightSession();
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
#if WINDOWS
            if (Detail.Notes?.Folder == Transfer.ReceivedFolder && Transfer.CanOpenReceived)
                Transfer.ClearReceipt();
            await ShowSessionsAsync();
#else
            Section = WorkspaceSection.Sessions;
            await ReloadSessionsAsync();
#endif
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
    Notebook,
    LibraryChat
}
