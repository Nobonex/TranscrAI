using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed record InstalledModel(SpeechModelOption? Model, long Bytes, string? ExternalPath = null)
{
    public string Name => Model?.Name ?? "Sprekerherkenning";
    public string Action => ExternalPath is null ? "Verwijderen" : "Loskoppelen";
    public string Description => $"{Name} {Action.ToLowerInvariant()}";
    public string Details => ExternalPath is not null ? "Gekoppeld bestand" :
        SpeechModelOption.FormatSize(Bytes) +
        (Bytes == (Model?.DownloadBytes ?? SpeakerDiarization.Models.Sum(m => m.DownloadBytes)) ? "" : " · Onvolledig");
}

public sealed partial class InstalledModelsViewModel : ObservableObject
{
    private readonly SpeechModelViewModel _speech;
    private readonly LocalSpeechModel _files;
#if WINDOWS
    private readonly ModelsViewModel _models;

    internal InstalledModelsViewModel(SpeechModelViewModel speech, LocalSpeechModel files, ModelsViewModel models)
#else
    internal InstalledModelsViewModel(SpeechModelViewModel speech, LocalSpeechModel files)
#endif
    {
        _speech = speech;
        _files = files;
#if WINDOWS
        _models = models;
        models.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(models.AssistantBusy))
                UpdateAvailability();
        };
#endif
        speech.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(speech.CanSelectModel))
                UpdateAvailability();
        };
        speech.Speakers.InstallCommand.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(speech.Speakers.InstallCommand.IsRunning))
                UpdateAvailability();
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems))]
    public partial InstalledModel[] Items { get; private set; } = [];

    public bool HasItems => Items.Length != 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }

    public bool HasError => Error is not null;

    private bool CanRemove()
    {
#if WINDOWS
        if (_models.AssistantBusy)
            return false;
#endif
        return _speech.CanSelectModel && !_speech.Speakers.InstallCommand.IsRunning;
    }

    private void UpdateAvailability()
    {
        RemoveCommand.NotifyCanExecuteChanged();
        if (CanRemove())
            Refresh();
    }

    internal void Refresh()
    {
        var items = ListModels().ToArray();
        if (!Items.SequenceEqual(items))
            Items = items;
    }

    private IEnumerable<InstalledModel> ListModels()
    {
        foreach (var option in SpeechModelCatalog.Options)
            if (_files.InstalledBytes(new[] { option }) is long bytes)
                yield return new(option, bytes);
#if WINDOWS
        foreach (var option in ModelAdvice.Assistants)
        {
            var link = _models.ExternalPath(option);
            if (link is not null)
                yield return new(option, 0, link);
            var local = Path.Combine(_files.Folder, option.Files[0].Name);
            if (!string.Equals(link, local, StringComparison.OrdinalIgnoreCase) && _files.InstalledBytes(new[] { option }) is long bytes)
                yield return new(option, bytes);
        }
#endif
        if (_files.InstalledBytes(SpeakerDiarization.Models) is long speakerBytes)
            yield return new(null, speakerBytes);
    }

    private string Consequence(InstalledModel item)
    {
        if (item.Model is null)
            return "Beide sprekermodellen worden verwijderd. Bestaande sprekerlabels blijven bewaard.";
        if (item.Model == _speech.SelectedModel)
            return "Kies of download daarna een transcriptiemodel om weer op te nemen. Bestaande opnames en transcripties blijven bewaard.";
#if WINDOWS
        var message = item.ExternalPath is not null ? "Het GGUF-bestand blijft op je pc." :
            "Je kunt het model later opnieuw downloaden.";
        if (item.Model == _models.Assistant)
        {
            if (item.ExternalPath is not null && _models.HasLocalAssistant(item.Model))
                return message + " TranscrAI gebruikt daarna de lokale kopie.";
            if (item.ExternalPath is not null || _models.ExternalPath(item.Model) is null)
                return message + " Chat en automatische grammaticacorrectie worden uitgeschakeld.";
        }
        return message;
#else
        return "Je kunt het model later opnieuw downloaden.";
#endif
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync(InstalledModel item)
    {
        if (!CanRemove() || !Items.Contains(item))
            return;
        Error = null;
        var message = Consequence(item);
        if (!await Application.Current!.Windows.First().Page!.DisplayAlertAsync(
            $"{item.Description}?", message, item.Action, "Annuleren"))
            return;

        // A Teams call or a download can start while the confirmation is open.
        Refresh();
        if (!CanRemove() || !Items.Contains(item) || message != Consequence(item))
        {
            Error = "De modelkeuze is gewijzigd of in gebruik. Probeer het opnieuw.";
            return;
        }
        try
        {
            if (item.Model is null)
            {
                try { _files.Remove(SpeakerDiarization.Models); }
                finally { await _speech.Speakers.CheckAsync(); }
            }
#if WINDOWS
            else if (ModelAdvice.Assistants.Contains(item.Model))
                _models.RemoveAssistant(item.Model, item.ExternalPath is not null);
#endif
            else
                await _speech.RemoveAsync(item.Model);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"{item.Name} kon niet worden verwijderd. Controleer de toegang tot de modelmap en probeer opnieuw.";
        }
        finally { Refresh(); }
    }
}
