using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class WorkspaceViewModel(
    ThemePreferences theme, RecordingCaptureViewModel capture, SessionsViewModel sessions,
#if WINDOWS
    IPreferences preferences, LocalSpeechModel files,
#endif
    SessionDetailViewModel detail) : ObservableObject
{
    public RecordingCaptureViewModel Capture { get; } = capture;
#if WINDOWS
    public TeamsRecordingViewModel Teams { get; } = new(capture, preferences, WindowsTeamsMonitor.WatchAsync);
    public WindowsUpdateViewModel Updates { get; } = new(preferences, Velopack.Locators.VelopackLocator.Current);
    public ModelsViewModel Models { get; } = new(capture.Model, files, preferences);
    public DictionaryViewModel Dictionary => Detail.Dictionary;
    public RecordingChatViewModel Chat => field ??= new(Models);
    public bool ShowsChat => Section == WorkspaceSection.Chat;
    public bool ShowsModels => Section == WorkspaceSection.Models;
    public bool ShowsDictionary => Section == WorkspaceSection.Dictionary;
    public bool ShowsAccounts => Section == WorkspaceSection.Accounts;

    internal async Task InitializeModelsAsync()
    {
        if (!preferences.Get("advice.presented", false))
        {
            if (ShowsSessions && !Capture.HasOpenRecording && !Capture.Model.IsReady)
                Section = WorkspaceSection.Models;
            preferences.Set("advice.presented", true);
        }
        await Models.InitializeAsync();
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
    }

    [RelayCommand]
    private async Task OpenChatAsync(SavedSessionRow? row)
    {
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
    public bool ShowsRecordingShortcut => !ShowsRecording && Capture.HasOpenRecording;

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
    private async Task NavigateAsync(WorkspaceSection section)
    {
        if (ShowsDetail && section != WorkspaceSection.SessionDetail)
        {
            if (!await Detail.TryLeaveAsync())
                return;
            Detail.ClosePlayback();
        }
        Section = section;
        if (section == WorkspaceSection.Sessions)
            await ReloadSessionsAsync();
        if (section is WorkspaceSection.Settings or WorkspaceSection.Accounts)
            await Connections.ReloadAsync();

        if (section != WorkspaceSection.Recording)
            return;

        if (Capture.NewRecordingCommand.CanExecute(null))
            Capture.NewRecordingCommand.Execute(null);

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
        return Sessions.ReloadCommand.CanExecute(activeFolder)
            ? Sessions.ReloadCommand.ExecuteAsync(activeFolder)
            : Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenSessionAsync(SavedSessionRow? row) =>
        row is null ? Task.CompletedTask : LoadSessionAsync(row.Recording);

    private async Task LoadSessionAsync(LocalRecording session)
    {
        if (Detail.Busy || Detail.Documents.Busy)
            return;
        await Detail.LoadAsync(session);
        Section = WorkspaceSection.SessionDetail;
    }

    [RelayCommand]
    private async Task OpenLatestTranscriptAsync()
    {
        if (!Capture.TranscriptSaved || Capture.Busy || Capture.Folder is not { } folder ||
            !File.Exists(Path.Combine(folder, "transcript.json")))
            return;
        await LoadSessionAsync(new LocalRecording(Capture.SessionTitle!, DateTimeOffset.Now, Capture.Duration, "Transcript", folder));
    }

    [RelayCommand]
    private async Task DeleteSessionAsync()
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
    Dictionary
}
