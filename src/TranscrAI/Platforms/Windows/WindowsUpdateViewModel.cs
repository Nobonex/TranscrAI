using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace TranscrAI.ViewModels;

public sealed partial class WindowsUpdateViewModel(
    IPreferences preferences, IVelopackLocator locator, IFileDownloader? downloader = null) : ObservableObject
{
    private const string Repository = "https://github.com/Nobonex/TranscrAI";
    private const string ChannelKey = "windows.updates.prereleases";
    private bool _includePrereleases = preferences.Get(ChannelKey, false);
    private (UpdateManager Manager, VelopackAsset Package)? _pending;
    private bool _closing;

    public bool IsInstalled => locator.CurrentlyInstalledVersion is not null;
    public string VersionLabel => IsInstalled ? $"Geïnstalleerd: {locator.CurrentlyInstalledVersion}" : "Lokale build";

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeChannel))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial bool Busy { get; private set; }

    public bool CanChangeChannel => IsInstalled && !Busy;
    public bool IncludePrereleases
    {
        get => _includePrereleases;
        set
        {
            if (!CanChangeChannel || !SetProperty(ref _includePrereleases, value)) return;
            preferences.Set(ChannelKey, value);
            _pending = null;
            _ = CheckCommand.ExecuteAsync(null);
        }
    }

    private bool CanCheck() => CanChangeChannel && _pending is null && !_closing;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync(CancellationToken token)
    {
        if (locator.CurrentlyInstalledVersion is not { } current)
        {
            Status = "Automatische updates zijn alleen beschikbaar in een Velopack-installatie.";
            return;
        }
        if (!CanCheck()) return;

        Busy = true;
        Status = "Zoeken naar updates…";
        try
        {
            var source = new GithubSource(Repository, null, IncludePrereleases, downloader);
            // Only roll back a prerelease after an explicit switch back to stable.
            var options = new UpdateOptions
            {
                AllowVersionDowngrade = current.IsPrerelease && !IncludePrereleases && preferences.ContainsKey(ChannelKey)
            };
            var manager = new UpdateManager(source, options, locator);
            var update = await Task.Run(manager.CheckForUpdatesAsync, token)
                .WaitAsync(TimeSpan.FromSeconds(30), token);
            if (update is null)
            {
                Status = "Geen update beschikbaar.";
                return;
            }

            var package = update.TargetFullRelease;
            if (package.PackageId != locator.AppId || (!IncludePrereleases && package.Version.IsPrerelease))
                throw new InvalidDataException("Het updatepakket hoort niet bij deze installatie of dit kanaal.");

            Status = $"Versie {package.Version} downloaden…";
            await Task.Run(() => manager.DownloadUpdatesAsync(update, cancelToken: token), token);
            token.ThrowIfCancellationRequested();
            _pending = (manager, package);
            Status = update.IsDowngrade
                ? $"Bij afsluiten ga je terug naar stabiele versie {package.Version}."
                : $"Versie {package.Version} wordt bij afsluiten geïnstalleerd.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            Status = "Bijwerken is mislukt. Controleer je verbinding en probeer het opnieuw.";
        }
        finally { Busy = false; }
    }

    internal void OnClosing()
    {
        if (_closing) return;
        _closing = true;
        CheckCommand.Cancel();
        if (_pending is not { } ready) return;

        try
        {
            // Window.Destroying runs only after any recording has finished saving.
            ready.Manager.WaitExitThenApplyUpdates(ready.Package, silent: true, restart: false);
        }
        catch (Exception ex)
        {
            // If Update.exe could not start, retry on the next launch.
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }
}
