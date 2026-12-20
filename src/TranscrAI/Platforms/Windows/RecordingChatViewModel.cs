using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class RecordingChatViewModel : ObservableObject
{
    private TranscriptDocument? _document;
    public ModelsViewModel Models { get; }
    public ObservableCollection<RecordingAnswer> Turns { get; } = [];

    internal RecordingChatViewModel(ModelsViewModel models)
    {
        Models = models;
        models.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Models.AssistantReady) or nameof(Models.AssistantBusy))
                AskCommand.NotifyCanExecuteChanged();
        };
    }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    public partial string? Question { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Idle), nameof(ShowExamples))]
    public partial bool Busy { get; private set; }

    public bool HasStatus => !string.IsNullOrEmpty(Status);
    public bool HasAnswers => Turns.Count != 0;
    public bool ShowExamples => !HasAnswers && Idle;
    public bool Idle => !Busy;
    public bool HasContent => _document?.Segments.Any(segment => !string.IsNullOrWhiteSpace(segment.Text)) == true;

    internal void Open(TranscriptDocument document)
    {
        if (ReferenceEquals(document, _document))
            return;
        Reset();
        _document = document;
        Title = document.Title;
        if (!HasContent)
            Status = "Het transcript is leeg. Voeg eerst een passage toe.";
        OnPropertyChanged(nameof(HasContent));
        AskCommand.NotifyCanExecuteChanged();
    }

    internal void Reset()
    {
        Cancel();
        _document = null;
        Title = "";
        Clear();
        OnPropertyChanged(nameof(HasContent));
        AskCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void Clear()
    {
        Turns.Clear();
        Question = Status = null;
        OnPropertyChanged(nameof(HasAnswers));
        OnPropertyChanged(nameof(ShowExamples));
    }

    [RelayCommand]
    private void Suggest(string text) => Question = text;

    [RelayCommand]
    internal void Cancel() => AskCommand.Cancel();

    private bool CanAsk() => Models.AssistantReady && !Models.AssistantBusy &&
        !string.IsNullOrWhiteSpace(Question) && HasContent;

    [RelayCommand(CanExecute = nameof(CanAsk))]
    private async Task AskAsync(CancellationToken token)
    {
        if (!CanAsk() || _document is not { } document)
            return;
        Busy = Models.AssistantBusy = true;
        var question = Question!.Trim();
        var history = Turns.TakeLast(3).ToArray();
        var path = Models.ModelPath;
        var model = Models.Assistant;
        Status = "Modelbestand controleren…";
        var progress = new Progress<string>(message =>
        {
            if (Busy && !token.IsCancellationRequested && ReferenceEquals(document, _document))
                Status = message;
        });
        try
        {
            var answer = await Task.Run(() => LocalAssistant.AnswerAsync(path, model, document.Segments,
                question, history, progress, token), token);
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(document, _document))
                return;
            Turns.Add(answer);
            OnPropertyChanged(nameof(HasAnswers));
            Question = Status = null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (ReferenceEquals(document, _document))
                Status = "Gestopt. Je kunt je vraag aanpassen of opnieuw stellen.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Models.MarkInvalid();
            if (ReferenceEquals(document, _document))
                Status = null;
        }
        catch (Exception ex) when (ex is LLama.Exceptions.RuntimeError or InvalidOperationException or
            ArgumentException or NotSupportedException or DllNotFoundException or EntryPointNotFoundException or
            BadImageFormatException or TypeInitializationException or OutOfMemoryException)
        {
            if (ReferenceEquals(document, _document))
                Status = "Antwoorden lukt niet. Probeer een kortere vraag of kies een kleiner model onder Modellen.";
        }
        finally { Busy = Models.AssistantBusy = false; }
    }
}
