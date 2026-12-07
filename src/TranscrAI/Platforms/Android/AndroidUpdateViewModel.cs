using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.ViewModels;

namespace TranscrAI;

public sealed partial class AndroidUpdateViewModel : ObservableObject
{
    private readonly AndroidReleaseFeed _feed;
    private readonly RecordingCaptureViewModel _capture;
    private AndroidRelease? _release;
    private bool _downloaded;
    private const string PrereleasePreference = "Android.IncludePrereleases";
    private bool _includePrereleases = Preferences.Default.Get(PrereleasePreference, false);

    internal AndroidUpdateViewModel(HttpClient http, RecordingCaptureViewModel capture)
    {
        _feed = new AndroidReleaseFeed(http);
        _capture = capture;
        capture.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(capture.HasOpenRecording) or nameof(capture.Busy))
                ApplyCommand.NotifyCanExecuteChanged();
        };
    }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeChannel))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(CheckCommand))]
    public partial bool Busy { get; private set; }

    public bool CanChangeChannel => !Busy;
    public bool IncludePrereleases
    {
        get => _includePrereleases;
        set
        {
            if (Busy || !SetProperty(ref _includePrereleases, value)) return;
            Preferences.Default.Set(PrereleasePreference, value);
            SetRelease(null);
            _ = CheckCommand.ExecuteAsync(null);
        }
    }

    public bool Available => _release is not null;
    public string Notice => _release is { IsRollback: true } stable
        ? $"Terug naar stabiele versie {stable.VersionName}"
        : $"Update naar {_release?.VersionName} beschikbaar";
    public string ActionLabel => _downloaded ? "Update installeren" : "Update downloaden";
    private bool CanCheck() => !Busy;
    private bool CanApply() => Available && !Busy && !_capture.HasOpenRecording && !_capture.Busy;

    private void SetRelease(AndroidRelease? release)
    {
        if (release == _release) return;
        _release = release;
        _downloaded = false;
        OnPropertyChanged(nameof(Available));
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(ActionLabel));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        Busy = true;
        Status = "Zoeken naar updates…";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            SetRelease(await _feed.CheckAsync(AppInfo.VersionString, IncludePrereleases, timeout.Token));
            Status = Available ? Notice : !IncludePrereleases && AppInfo.VersionString.Contains('-')
                ? "Er is nog geen stabiele Android-release beschikbaar."
                : $"Geen update beschikbaar voor versie {AppInfo.VersionString}.";
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            Status = "Controleren op updates is mislukt. Probeer het later opnieuw.";
        }
        finally { Busy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (_release is not { } release || !CanApply()) return;
        Busy = true;
        try
        {
            var path = AndroidUpdateInstaller.ApkPath;
            if (!_downloaded || !File.Exists(path))
            {
                _downloaded = false;
                Status = $"Versie {release.VersionName} downloaden ({release.Size / 1_000_000} MB)…";
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
                await _feed.DownloadAsync(release, path, timeout.Token);
                await Task.Run(() => AndroidUpdateInstaller.Verify(release.VersionName));
                _downloaded = true;
                Status = $"Versie {release.VersionName} staat klaar voor installatie.";
            }
            else
            {
                await AndroidUpdateInstaller.InstallAsync();
                Status = "Bevestig de update in het Android-installatievenster.";
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            Status = ex is InvalidDataException or InvalidOperationException
                ? ex.Message : "Bijwerken is mislukt. Probeer het opnieuw.";
        }
        finally
        {
            OnPropertyChanged(nameof(ActionLabel));
            Busy = false;
        }
    }
}
