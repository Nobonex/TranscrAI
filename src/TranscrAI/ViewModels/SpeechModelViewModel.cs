using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class SpeechModelViewModel(LocalSpeechModel model) : ObservableObject
{
    public string Folder => model.Folder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsModel))]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    public partial string? Status { get; private set; }

    public bool NeedsModel => !IsReady;

    public async Task CheckAsync()
    {
        try { await model.CheckAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Status = "De modelmap is niet toegankelijk.";
            return;
        }
        IsReady = model.IsReady;
        Status = IsReady ? "Whisper small is gereed." : "Whisper small · 190 MB · Nederlands en Engels";
    }

    [RelayCommand]
    private async Task DownloadAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        var updates = new Progress<string>(message => Status = message);
        Status = "Download voorbereiden…";
        try
        {
            await model.InstallAsync(updates, timeout.Token);
            Status = "Whisper small is gereed.";
        }
        catch (OperationCanceledException)
        {
            Status = cancellationToken.IsCancellationRequested ? "Download geannuleerd." : "Download duurde te lang. Probeer opnieuw.";
        }
        catch (HttpRequestException)
        {
            Status = "Modeldownload mislukt. Controleer je verbinding en probeer opnieuw.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Status = "Model opslaan of controleren mislukt. Controleer vrije schijfruimte en toegang tot de modelmap.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or TypeInitializationException)
        {
            Status = "Whisper kon niet worden geladen op deze Windows-installatie.";
        }
        finally { IsReady = model.IsReady; }
    }

    [RelayCommand]
    private void CancelDownload() => DownloadCommand.Cancel();
}
