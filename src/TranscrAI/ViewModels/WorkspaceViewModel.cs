using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class WorkspaceViewModel(
    ThemePreferences theme, RecordingCaptureViewModel capture, SessionsViewModel sessions) : ObservableObject
{
    public RecordingCaptureViewModel Capture { get; } = capture;
    public SessionsViewModel Sessions { get; } = sessions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSessions), nameof(ShowsRecording), nameof(ShowsSettings))]
    public partial WorkspaceSection Section { get; set; }

    public bool ShowsSessions => Section == WorkspaceSection.Sessions;
    public bool ShowsRecording => Section == WorkspaceSection.Recording;
    public bool ShowsSettings => Section == WorkspaceSection.Settings;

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
        Section = section;
        if (section == WorkspaceSection.Sessions)
            await ReloadSessionsAsync();

        if (section != WorkspaceSection.Recording)
            return;

        if (Capture.ShowsNewRecording)
            Capture.NewRecordingCommand.Execute(null);

        if (Capture.ShowsSetup && Capture.Setup.RefreshDevicesCommand.CanExecute(null))
            await Capture.Setup.RefreshDevicesCommand.ExecuteAsync(null);
    }

    public Task ReloadSessionsAsync()
    {
        var activeFolder = Capture.HasOpenRecording ? Capture.Folder : null;
        return Sessions.ReloadCommand.CanExecute(activeFolder)
            ? Sessions.ReloadCommand.ExecuteAsync(activeFolder)
            : Task.CompletedTask;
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
    Settings
}
