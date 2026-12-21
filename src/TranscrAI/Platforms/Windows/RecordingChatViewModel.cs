using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class RecordingChatViewModel : ObservableObject
{
    private TranscriptDocument? _document;
    private readonly NotebookStore? _library;
    private readonly KnowledgeBase? _knowledge;
    private readonly Func<string?>? _activeFolder;
    private LibraryScope _scope = new();
    public ModelsViewModel Models { get; }
    public ObservableCollection<RecordingAnswer> Turns { get; } = [];

    internal RecordingChatViewModel(ModelsViewModel models, NotebookStore? library = null, Func<string?>? activeFolder = null,
        KnowledgeBase? knowledge = null)
    {
        Models = models;
        _library = library;
        _knowledge = knowledge;
        _activeFolder = activeFolder;
        Title = DefaultTitle;
        models.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Models.AssistantReady) or nameof(Models.AssistantBusy))
                AskCommand.NotifyCanExecuteChanged();
            if (e.PropertyName == nameof(Models.ChatEnabled) && !Models.ChatEnabled)
                Reset();
        };
    }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string ScopeLabel { get; private set; } = "Alle bronnen";

    public bool IsLibrary => _library is not null;
    public bool IsRecording => !IsLibrary;
    public string Placeholder => IsLibrary ? "Stel een vraag…" : "Vraag over de opname…";
    private string DefaultTitle => IsLibrary ? "Notities en opnames" : "";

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
    public bool HasContent => IsLibrary || _document?.Segments.Any(segment => !string.IsNullOrWhiteSpace(segment.Text)) == true;

    [RelayCommand]
    private async Task ChooseScopeAsync()
    {
        if (_library is null || Busy)
            return;
        try
        {
            var index = await _library.ReadIndexAsync();
            var projects = index.Projects.OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToDictionary(p => $"Project: {p.Title}");
            var page = Application.Current!.Windows.First().Page!;
            var choice = await page.DisplayActionSheetAsync("Bronnen", "Annuleren", null,
                ["Alle bronnen", "Alleen notities", "Alleen opnames", .. projects.Keys]);
            LibraryScope? scope = choice switch
            {
                "Alle bronnen" => new(),
                "Alleen notities" => new(Recordings: false),
                "Alleen opnames" => new(Notes: false),
                not null when projects.TryGetValue(choice, out var project) => new(ProjectId: project.Id),
                _ => null
            };
            if (scope is null || Busy)
                return;
            if (_scope != scope)
                Clear();
            _scope = scope;
            ScopeLabel = choice!;
            Title = scope.ProjectId is not null ? projects[choice!].Title :
                !scope.Recordings ? "Notities" : !scope.Notes ? "Opnames" : DefaultTitle;
        }
        catch (Exception ex) when (ex is NotebookException || NotebookStore.IsStorageError(ex))
        {
            Status = "Projecten niet geladen. Controleer het projectbestand en probeer opnieuw.";
        }
    }

    internal void Open(TranscriptDocument document)
    {
        if (ReferenceEquals(document, _document))
            return;
        Reset();
        _document = document;
        Title = document.Title;
        if (!HasContent)
            Status = "Leeg transcript";
        OnPropertyChanged(nameof(HasContent));
        AskCommand.NotifyCanExecuteChanged();
    }

    internal void Reset()
    {
        Cancel();
        _document = null;
        _scope = new();
        ScopeLabel = "Alle bronnen";
        Title = DefaultTitle;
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
        if (!CanAsk())
            return;
        var document = _document;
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
            RecordingAnswer answer;
            if (_library is { } library)
            {
                Status = "Bronnen zoeken…";
                var input = new LibraryQuestions(question, history);
                var active = _activeFolder?.Invoke();
                var scope = _scope;
                try
                {
                    await Task.Run(async () =>
                    {
                        if (_knowledge is { Enabled: true } knowledge)
                        {
                            try
                            {
                                var sources = new KnowledgeScope(scope.ProjectId, scope.Notes, scope.Recordings,
                                    SharedOnly: false, ActiveFolder: active);
                                input.Prefer(await knowledge.SearchAsync(question, sources, 32, "hybrid", 0, token));
                            }
                            // The optional index must not disable ordinary chat or mark Qwen invalid.
                            catch (Exception ex) when (KnowledgeBase.IsUnavailable(ex)) { }
                        }
                        await input.SearchAsync(library, scope, active, token);
                    }, token);
                    token.ThrowIfCancellationRequested();
                }
                catch (Exception ex) when (ex is NotebookException || NotebookStore.IsStorageError(ex))
                {
                    if (!token.IsCancellationRequested)
                        Status = ex is NotebookException ? ex.Message : "Bronnen niet geladen. Controleer de bestanden en probeer opnieuw.";
                    return;
                }
                if (!input.HasContent)
                {
                    Status = "Geen leesbare tekst in de gekozen bronnen.";
                    return;
                }
                Status = "Modelbestand controleren…";
                answer = await Task.Run(() => LocalAssistant.AnswerAsync(path, model, question, input.Prepare, progress, token), token);
            }
            else
                answer = await Task.Run(() => LocalAssistant.AnswerAsync(path, model, document!.Segments,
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
                Status = "Gestopt";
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
