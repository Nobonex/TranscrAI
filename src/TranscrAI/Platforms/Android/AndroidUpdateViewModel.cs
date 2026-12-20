using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.ViewModels;

namespace TranscrAI;

public sealed partial class AndroidUpdateViewModel : ObservableObject
{
    private enum DownloadMode { Automatic, Manual, VerifyOnly }

    private readonly AndroidReleaseFeed _feed;
    private readonly RecordingCaptureViewModel _capture;
    private readonly TimeProvider _clock;
    private DateTimeOffset _nextCheck;
    private AndroidRelease? _release;
    private const string PrereleasePreference = "Android.IncludePrereleases";
    private bool _includePrereleases = Preferences.Default.Get(PrereleasePreference, false);

    internal AndroidUpdateViewModel(HttpClient http, RecordingCaptureViewModel capture, TimeProvider? clock = null)
    {
        _feed = new AndroidReleaseFeed(http);
        _capture = capture;
        _clock = clock ?? TimeProvider.System;
        capture.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(capture.HasOpenRecording) or nameof(capture.Busy))
            {
                OnPropertyChanged(nameof(CanChangeChannel));
                CheckCommand.NotifyCanExecuteChanged();
                ApplyCommand.NotifyCanExecuteChanged();
                if (!RecordingIdle)
                {
                    CheckCommand.Cancel();
                    ApplyCommand.Cancel();
                }
            }
        };
    }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeChannel))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(CheckCommand))]
    public partial bool Busy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Notice), nameof(ActionLabel))]
    public partial bool Downloaded { get; private set; }

    public string VersionLabel => $"Geïnstalleerd: {AppInfo.VersionString}";
    public bool CanChangeChannel => CanCheck();
    public bool IncludePrereleases
    {
        get => _includePrereleases;
        set
        {
            if (!CanChangeChannel || !SetProperty(ref _includePrereleases, value)) return;
            Preferences.Default.Set(PrereleasePreference, value);
            SetRelease(null);
            _ = CheckCommand.ExecuteAsync(null);
        }
    }

    public bool Available => _release is not null;
    public string Notice => _release is { IsRollback: true } stable
        ? $"Terug naar stabiele versie {stable.VersionName}"
        : Downloaded ? $"Versie {_release?.VersionName} staat klaar voor installatie."
        : $"Update naar {_release?.VersionName} beschikbaar";
    public string ActionLabel => Downloaded ? "Update installeren" : "Update downloaden";
    private bool RecordingIdle => !_capture.HasOpenRecording && !_capture.Busy;
    private bool CanCheck() => !Busy && RecordingIdle;
    private bool CanApply() => Available && CanCheck();

    internal Task CheckWhenActiveAsync() =>
        CanCheck() && _clock.GetUtcNow() >= _nextCheck
            ? CheckCommand.ExecuteAsync(null)
            : Task.CompletedTask;

    private void SetRelease(AndroidRelease? release)
    {
        if (release == _release) return;
        _release = release;
        Downloaded = false;
        OnPropertyChanged(nameof(Available));
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(ActionLabel));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync(CancellationToken token)
    {
        if (!CanCheck()) return;
        Busy = true;
        var interval = TimeSpan.FromMinutes(15);
        Status = "Zoeken naar updates…";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var available = await _feed.CheckAsync(AppInfo.VersionString, IncludePrereleases, timeout.Token);
            token.ThrowIfCancellationRequested();
            SetRelease(available);
            if (_release is { } release)
            {
                Status = Notice;
                await PrepareAsync(release, DownloadMode.Automatic, token);
                if (!Available) return;
            }
            else
            {
                Status = !IncludePrereleases && AppInfo.VersionString.Contains('-')
                    ? "Er is nog geen stabiele Android-release beschikbaar."
                    : "Geen update beschikbaar.";
                var path = AndroidUpdateInstaller.ApkPath;
                if (File.Exists(path)) File.Delete(path);
            }
            interval = TimeSpan.FromHours(6);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = Available ? Notice : "Updatecontrole onderbroken.";
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            Status = ex is InvalidDataException ? ex.Message
                : "Controleren op updates is mislukt. Probeer het later opnieuw.";
        }
        finally
        {
            _nextCheck = _clock.GetUtcNow().Add(interval);
            Busy = false;
        }
    }

    private async Task PrepareAsync(AndroidRelease release, DownloadMode mode, CancellationToken token)
    {
        var path = AndroidUpdateInstaller.ApkPath;
        Downloaded = false;
        if (!await AndroidReleaseFeed.MatchesAsync(release, path, token))
        {
            if (File.Exists(path)) File.Delete(path);
            if (mode == DownloadMode.VerifyOnly || (mode == DownloadMode.Automatic && release.IsRollback))
            {
                Status = Notice;
                return;
            }
            Status = $"Versie {release.VersionName} downloaden ({release.Size / 1_000_000} MB)…";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(30));
            if (!await _feed.DownloadAsync(release, path,
                () => mode == DownloadMode.Manual || AndroidUpdateInstaller.IsUnmetered, timeout.Token))
            {
                Status = Notice;
                return;
            }
        }
        var error = await Task.Run(() => AndroidUpdateInstaller.GetValidationError(release.VersionName), token);
        if (error is not null)
        {
            // A test install and the public release can have different signing keys.
            // Don't offer a download again until the feed is checked afresh.
            SetRelease(null);
            File.Delete(path);
            Status = error;
            return;
        }
        token.ThrowIfCancellationRequested();
        Downloaded = true;
        Status = Notice;
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync(CancellationToken token)
    {
        if (_release is not { } release || !CanApply()) return;
        Busy = true;
        try
        {
            var install = Downloaded;
            // Permission may open Android settings. Recheck the file after returning.
            if (install)
                await AndroidUpdateInstaller.RequestPermissionAsync();
            token.ThrowIfCancellationRequested();
            await PrepareAsync(release, install ? DownloadMode.VerifyOnly : DownloadMode.Manual, token);
            if (install && Downloaded && RecordingIdle && !token.IsCancellationRequested)
            {
                AndroidUpdateInstaller.Install();
                Status = "Bevestig de update in het Android-installatievenster.";
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Status = Notice; }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            Status = ex is InvalidDataException or InvalidOperationException
                ? ex.Message : "Bijwerken is mislukt. Probeer het opnieuw.";
        }
        finally { Busy = false; }
    }
}
