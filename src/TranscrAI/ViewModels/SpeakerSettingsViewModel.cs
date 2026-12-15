using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class SpeakerSettingsViewModel : ObservableObject
{
    internal const string Key = "label-speakers";
    private readonly LocalSpeechModel _model;
    private readonly IPreferences _preferences;

    public SpeakerSettingsViewModel(LocalSpeechModel model, IPreferences preferences)
    {
        _model = model;
        _preferences = preferences;
        Enabled = preferences.Get(Key, false);
    }

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    partial void OnEnabledChanged(bool value) => _preferences.Set(Key, value);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    public partial bool Ready { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "Voor sprekerlabels is een eenmalige download van 33 MB nodig.";

    public async Task CheckAsync()
    {
        try
        {
            foreach (var option in SpeakerDiarization.Models)
                if (!await _model.CheckAsync(option, default))
                {
                    Ready = false;
                    Enabled = false;
                    return;
                }
            Ready = true;
            Status = "Sprekerlabels zijn offline beschikbaar.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Ready = Enabled = false;
            Status = "Kan de sprekermodellen niet lezen. Controleer de opslag.";
        }
    }

    private bool CanInstall() => !Ready;

    [RelayCommand]
    private void CancelInstall() => InstallCommand.Cancel();

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            foreach (var option in SpeakerDiarization.Models)
            {
                var progress = new Progress<string>(message =>
                {
                    if (InstallCommand.IsRunning && !Ready)
                        Status = $"{option.Name} · {message}";
                });
                await _model.InstallAsync(option, progress, timeout.Token);
            }
            await CheckAsync();
            Enabled = Ready;
        }
        catch (OperationCanceledException) { Status = "Download afgebroken. Je kunt opnieuw proberen."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or HttpRequestException)
        {
            Status = "Download mislukt. Controleer je verbinding en vrije opslagruimte.";
        }
    }
}
