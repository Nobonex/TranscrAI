using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public partial class DocumentViewModel(DocumentWorkflow workflow, DocumentExport export, LocalRecordings recordings,
    OpenAiSettingsViewModel settings) : ObservableObject
{
    private TranscriptDocument? _transcript;
    private string? _folder;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPdf))]
    public partial string? PdfPath { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWord))]
    public partial string? WordPath { get; private set; }

    public bool HasPdf => PdfPath is not null;
    public bool HasWord => WordPath is not null;
    public bool CanOpenFolder => !OperatingSystem.IsAndroid() && ExportFolder is not null;

#if ANDROID
    private AndroidExportFolder? _androidFolder;
    private bool _viewedEvidence;
#endif
    private DocumentPreview? _preview;
    private int _modelCatalogVersion;

    public OpenAiSettingsViewModel Settings { get; } = settings;
    public WorkflowChoice[] Workflows => DocumentWorkflow.Choices;
    public string[] Languages { get; } = ["Nederlands", "Engels"];
    public ObservableCollection<EditableSection> Sections { get; } = [];
    public ObservableCollection<EditableAction> Actions { get; } = [];
    public string[] ConnectionTypes { get; } = ["ChatGPT-abonnement", "OpenAI API-sleutel"];
    public string SourceText => _transcript is null ? "" : DocumentWorkflow.Input(_transcript);
    public string RouteLabel => Route == OpenAiRoute.ApiKey ? $"{Settings.KeyLabel} · Afrekening via OpenAI Platform" :
        $"ChatGPT-abonnement · {(Settings.Account is { Connected: true } account ? account.Label : "niet gekoppeld")}";
    public bool ShowsChatGptConnection => Route == OpenAiRoute.ChatGpt && !RouteConnected;
    public bool ShowsKeyConnection => Route == OpenAiRoute.ApiKey && !RouteConnected;
    public bool ShowsChatGptUsage => Route == OpenAiRoute.ChatGpt && RouteConnected;
    public bool RouteConnected => Route == OpenAiRoute.ChatGpt ? Settings.Account?.Connected == true : Settings.HasKey;
    public bool HasModels => Models is { Length: > 0 };
    public OpenAiRoute Route => RouteIndex == 1 ? OpenAiRoute.ApiKey : OpenAiRoute.ChatGpt;
    public bool ShowsReasoningChoices => ReasoningChoices.Length > 0;
    public bool CanChooseReasoning => !Busy && ShowsReasoningChoices;
    public bool HasDraftReasoning => Draft?.ReasoningEffort is not null;
    public string? DraftReasoningLabel => Draft is { ReasoningEffort: { } effort } draft
        ? $"{draft.Model} · {(draft.Route == OpenAiRoute.ApiKey ? ConnectionTypes[1] : ConnectionTypes[0])} · Redeneerniveau: {ReasoningLabel(effort)}"
        : null;
    public bool RequiresChartReview => Draft?.Content.Chart is not null;
    public bool HasVisualizations => RequiresChartReview || Draft?.Content.Tables.Length > 0;
    public bool HasDraft => Draft is not null;
    public bool ShowsSetup => Draft is null && !ShowsSourceText;
    public bool ShowsPreview => HasDraft && !Editing && !ShowsExport;
    public bool ShowsDraftActions => ShowsPreview && (!OperatingSystem.IsAndroid() || !ShowsChartSources);
    public bool ShowsPage => HasDraft && !ShowsExport;
    public bool ShowsPrintPage => ShowsPage && (OperatingSystem.IsAndroid() ? !Editing && !ShowsChartSources : !Editing || CanSplitEditor);
    public bool IsApproved => Draft?.Approved == true && !IsOlderTranscript;
    public bool ShowsMobileEvidence => OperatingSystem.IsAndroid() && ShowsPreview && ShowsChartSources;
    public bool ShowsDesktopEvidence => !OperatingSystem.IsAndroid() && ShowsPreview && (IsOlderTranscript || ShowsChartSources);
    public bool HasSavedDrafts => Drafts is { Length: > 0 };
    public bool HasSeveralPages => PreviewPages.Length > 1;
    public bool CanGoBack => PageIndex > 0;
    public bool CanGoForward => PageIndex + 1 < PreviewPages.Length;
    public ImageSource? PreviewPage => PreviewPages.ElementAtOrDefault(PageIndex)?.Image;
    public bool IsOlderTranscript => Draft is not null &&
        (Draft.ReviewedAgainstRevision ?? Draft.TranscriptRevision) != _transcript?.Revision;
    public string Evidence
    {
        get
        {
            if (Draft is not { } draft)
                return "";
            List<string> evidence = [];
            if (draft.Content.Chart is { } chart)
            {
                evidence.Add(chart.Title);
                evidence.AddRange(chart.Points.Select((point, index) =>
                    $"{point.Label}: {point.Value}\n{SourceOrMissing(draft.ChartSources, index)}"));
            }
            for (var index = 0; index < draft.Content.Tables.Length; index++)
            {
                var table = draft.Content.Tables[index];
                var sources = draft.TableSources?.ElementAtOrDefault(index);
                evidence.Add(table.Title);
                evidence.AddRange(table.Rows.Select((row, rowIndex) =>
                    $"{string.Join(" · ", row)}\n{SourceOrMissing(sources, rowIndex)}"));
            }
            return string.Join("\n\n", evidence);
        }
    }

    private static string SourceOrMissing(string[]? sources, int index) =>
        sources?.ElementAtOrDefault(index) is { Length: > 0 } source ? source : "Geen geldige bron voor deze waarde.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RouteLabel), nameof(RouteConnected), nameof(ShowsChatGptConnection), nameof(ShowsKeyConnection), nameof(ShowsChatGptUsage))]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand), nameof(LoadModelsCommand))]
    public partial int RouteIndex { get; set; }

    [ObservableProperty]
    public partial int LanguageIndex { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand))]
    public partial WorkflowChoice? SelectedWorkflow { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModels))]
    public partial OpenAiModel[]? Models { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand))]
    public partial OpenAiModel? Model { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsReasoningChoices), nameof(CanChooseReasoning))]
    public partial ReasoningChoice[] ReasoningChoices { get; private set; } = [];

    [ObservableProperty]
    public partial ReasoningChoice? SelectedReasoning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedDrafts))]
    public partial DocumentDraft[]? Drafts { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenDraftCommand))]
    public partial DocumentDraft? SelectedDraft { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDraft), nameof(IsApproved), nameof(RequiresChartReview), nameof(HasVisualizations), nameof(Evidence), nameof(IsOlderTranscript),
        nameof(ShowsSetup), nameof(ShowsPreview), nameof(ShowsDraftActions), nameof(ShowsPage), nameof(ShowsPrintPage),
        nameof(ShowsMobileEvidence), nameof(ShowsDesktopEvidence), nameof(HasDraftReasoning), nameof(DraftReasoningLabel))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand), nameof(ExportCommand), nameof(RemoveChartCommand), nameof(ShowExportCommand))]
    public partial DocumentDraft? Draft { get; private set; }

    [ObservableProperty]
    public partial string? EditTitle { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSeveralPages), nameof(PageIndex), nameof(CanGoBack), nameof(CanGoForward), nameof(PreviewPage))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand), nameof(ExportCommand), nameof(ShowExportCommand))]
    public partial DocumentPreviewPage[] PreviewPages { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack), nameof(CanGoForward), nameof(PreviewPage))]
    public partial int PageIndex { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand), nameof(ExportCommand), nameof(ShowExportCommand))]
    public partial bool PreviewFailed { get; private set; }

    [ObservableProperty]
    public partial double PageHeight { get; private set; } = 640;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSetup))]
    public partial bool ShowsSourceText { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDraftActions), nameof(ShowsPrintPage), nameof(ShowsMobileEvidence), nameof(ShowsDesktopEvidence))]
    public partial bool ShowsChartSources { get; private set; }

    [ObservableProperty]
    public partial bool EnlargedPage { get; private set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPrintPage))]
    public partial bool CanSplitEditor { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPreview), nameof(ShowsDraftActions), nameof(ShowsPrintPage),
        nameof(ShowsMobileEvidence), nameof(ShowsDesktopEvidence))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand), nameof(ShowExportCommand), nameof(ApproveCommand))]
    public partial bool Editing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPreview), nameof(ShowsDraftActions), nameof(ShowsPage), nameof(ShowsPrintPage),
        nameof(ShowsMobileEvidence), nameof(ShowsDesktopEvidence))]
    public partial bool ShowsExport { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChooseReasoning))]
    [NotifyCanExecuteChangedFor(nameof(GenerateCommand), nameof(ApproveCommand), nameof(OpenDraftCommand),
        nameof(ExportCommand), nameof(RemoveChartCommand), nameof(ShowExportCommand),
        nameof(LoadModelsCommand))]
    public partial bool Busy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsStatus))]
    public partial string? Status { get; private set; }

    public bool ShowsStatus => !string.IsNullOrWhiteSpace(Status);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenFolder))]
    public partial string? ExportFolder { get; private set; }

    [ObservableProperty]
    public partial string? ExportName { get; set; }

    partial void OnExportFolderChanged(string? value) => PdfPath = WordPath = null;
    partial void OnExportNameChanged(string? value) => PdfPath = WordPath = null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial bool ExportWord { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial bool ExportPdf { get; set; }

    [ObservableProperty]
    public partial bool Overwrite { get; set; }

    public async Task LoadAsync(string folder, TranscriptDocument transcript)
    {
        _folder = folder;
        _transcript = transcript;
        PdfPath = WordPath = null;
        ExportName = null;
        ExportFolder = null;
#if ANDROID
        _androidFolder = null;
#endif
        ExportWord = ExportPdf = true;
        Overwrite = false;
        Editing = false;
        ShowsExport = false;
        await ClearPreviewAsync();
        Draft = SelectedDraft = null;
        ClearModels();
        Status = null;
        LanguageIndex = transcript.Language == "en" ? 1 : 0;
        SelectedWorkflow = Workflows[0];
        Settings.PropertyChanged -= ConnectionChanged;
        Settings.PropertyChanged += ConnectionChanged;
        await Settings.ReloadAsync();
        ConnectionChanged(this, new(nameof(Settings.Account)));
        OnPropertyChanged(nameof(SourceText));
        await RunAsync(async _ =>
        {
            Drafts = await recordings.LoadDraftsAsync(folder);
            SelectedDraft = Drafts.FirstOrDefault();
        }, default);
    }

    partial void OnRouteIndexChanged(int value) => ClearModels();

    partial void OnModelChanged(OpenAiModel? value)
    {
        SelectedReasoning = null;
        string[] efforts = value is null ? [] : DocumentWorkflow.ReasoningEffortsFor(Route, value);
        ReasoningChoices = efforts.Length == 0 ? [] :
            [new(null, "Standaard van het model"), .. efforts.Select(effort => new ReasoningChoice(effort, ReasoningLabel(effort)))];
        SelectedReasoning = ReasoningChoices.FirstOrDefault();
    }

    private static string ReasoningLabel(string effort) => effort switch
    {
        "none" => "Uit",
        "minimal" => "Minimaal",
        "low" => "Laag",
        "medium" => "Gemiddeld",
        "high" => "Hoog",
        "xhigh" => "Extra hoog",
        "max" => "Maximaal",
        _ => effort
    };

    private void ClearModels()
    {
        _modelCatalogVersion++;
        Model = null;
        Models = [];
    }

    private void ConnectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(OpenAiSettingsViewModel.Account) or nameof(OpenAiSettingsViewModel.KeyLabel)))
            return;
        ClearModels();
        OnPropertyChanged(nameof(RouteLabel));
        OnPropertyChanged(nameof(RouteConnected));
        OnPropertyChanged(nameof(ShowsChatGptConnection));
        OnPropertyChanged(nameof(ShowsKeyConnection));
        OnPropertyChanged(nameof(ShowsChatGptUsage));
        LoadModelsCommand.NotifyCanExecuteChanged();
        GenerateCommand.NotifyCanExecuteChanged();
    }

    private bool CanGenerate() => !Busy && RouteConnected && _transcript is not null && Model is not null && SelectedWorkflow is not null;
    private bool CanLoadModels() => !Busy && RouteConnected;
    private bool CanApprove() => !Busy && !Editing && PreviewPage is not null && !PreviewFailed &&
        Draft is not null && DocumentExport.CanRenderChart(Draft);
    private bool CanOpenDraft() => !Busy && SelectedDraft is not null;
    private bool CanExport() => !Busy && Draft is { Approved: true } draft && PreviewPage is not null && !PreviewFailed && !Editing &&
        (draft.ReviewedAgainstRevision ?? draft.TranscriptRevision) == _transcript?.Revision;
    private bool CanSaveExport() => CanExport() && (ExportWord || ExportPdf);
    private bool CanRemoveChart() => !Busy && RequiresChartReview;

    [RelayCommand]
    private async Task BackToDocumentsAsync()
    {
        if (Busy)
            return;
        Editing = false;
        ShowsExport = false;
        Draft = null;
        Status = null;
        await ClearPreviewAsync();
    }

    public async Task<bool> ConfirmLeaveAsync()
    {
        if (Busy)
        {
            Status = "Wacht tot de bewerking klaar is of annuleer deze.";
            return false;
        }
        if (Editing && Draft is { Content: var original })
        {
            var changed = EditTitle != original.Title ||
                !Sections.Select(s => new DocumentSection(s.Heading, s.Text)).SequenceEqual(original.Sections) ||
                !Actions.Select(a => (a.Text, a.Owner, a.Deadline))
                    .SequenceEqual(original.Actions.Select(a => (a.Text, a.Owner ?? "", a.Deadline ?? "")));
            if (changed && !await Application.Current!.Windows.First().Page!.DisplayAlertAsync(
                    "Wijzigingen verwerpen?", "Je wijzigingen aan dit document zijn nog niet opgeslagen.",
                    "Wijzigingen verwerpen", "Terug naar bewerken"))
                return false;
            Editing = false;
        }
        return true;
    }

    [RelayCommand]
    private async Task CancelEditAsync() => await ConfirmLeaveAsync();

    [RelayCommand(CanExecute = nameof(CanExport))]
    private void ShowExport() => ShowsExport = true;

    [RelayCommand]
    private void CloseExport() => ShowsExport = false;

    [RelayCommand]
    private void ToggleChartSources()
    {
        ShowsChartSources = !ShowsChartSources;
#if ANDROID
        _viewedEvidence |= ShowsChartSources;
#endif
    }

    [RelayCommand]
    private void ToggleSourceText() => ShowsSourceText = !ShowsSourceText;

    public void SetPage(int index)
    {
        if ((uint)index < PreviewPages.Length)
            PageIndex = index;
    }

    public void ResizePreview(double width, double height, bool toggle = false)
    {
        if (toggle)
            EnlargedPage = !EnlargedPage;
        if (width > 0 && height > 0)
        {
            var fullWidth = Math.Min(1200, width * 297 / 210);
            PageHeight = EnlargedPage ? fullWidth : Math.Min(fullWidth, Math.Max(120, height - 12));
        }
    }

    [RelayCommand]
    private Task RetryPreviewAsync() => RunAsync(async token =>
    {
        if (Editing || Draft is not { } draft)
            return;
        await SetDraftAsync(draft, token);
        Status = "Voorbeeld opnieuw geladen.";
    }, default);

    private ImageSource PageImage(DocumentPreview preview, int index) => ImageSource.FromStream(async token =>
    {
        try { return new MemoryStream(await preview.RenderAsync(index, token), writable: false); }
        catch (OperationCanceledException) { return Stream.Null; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or
            System.Runtime.InteropServices.COMException)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_preview != preview || token.IsCancellationRequested)
                    return;
                PreviewFailed = true;
                Status = $"Pagina {index + 1} kon niet worden weergegeven. Laad het voorbeeld opnieuw.";
            });
            return Stream.Null;
        }
    });

    [RelayCommand(CanExecute = nameof(CanLoadModels))]
    private Task LoadModelsAsync(CancellationToken token) => RunAsync(async deadline =>
    {
        var route = Route;
        var client = Settings.Account?.ClientId;
        var catalogVersion = _modelCatalogVersion;
        var models = await workflow.ListModelsAsync(route, client, deadline);
        if (catalogVersion != _modelCatalogVersion || !RouteConnected)
            return;
        Model = null;
        Models = models;
        Model = models.FirstOrDefault();
        OnPropertyChanged(nameof(RouteLabel));
        Status = models.Length == 0 ? "Deze koppeling heeft geen beschikbare tekstmodellen." : "Modellen geladen.";
    }, token, refreshConnectionOnFailure: true);

    [RelayCommand(CanExecute = nameof(CanGenerate))]
    private Task GenerateAsync(CancellationToken token) => RunAsync(async deadline =>
    {
        Status = "Concept genereren…";
        var draft = await workflow.GenerateAsync(_transcript!, SelectedWorkflow!, LanguageIndex == 1 ? "en" : "nl",
            Route, Settings.Account?.ClientId, Model!, deadline, SelectedReasoning?.Effort);
        await StoreAndOpenAsync(draft, deadline);
        Status = DocumentExport.CanRenderChart(draft) ? "Concept klaar voor controle." :
            "De grafiek bevat een waarde zonder geldige bron. Verwijder de grafiek of genereer een nieuw concept.";
    }, token, refreshConnectionOnFailure: true);

    [RelayCommand]
    private void CancelGeneration() => GenerateCommand.Cancel();

    [RelayCommand(CanExecute = nameof(CanOpenDraft))]
    private Task OpenDraftAsync() => RunAsync(async token =>
    {
        await SetDraftAsync(SelectedDraft!, token);
        Status = OperatingSystem.IsWindows() ? null : IsApproved ? "Goedgekeurd. Je kunt het document nu exporteren."
            : "Controleer het concept en keur het goed om te exporteren.";
    }, default);

    [RelayCommand]
    private void Edit()
    {
        if (Draft is null || Busy)
            return;
        FillEditors(Draft);
        if (OperatingSystem.IsWindows())
            Status = null;
        Editing = true;
        ExportCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void AddAction() => Actions.Add(new EditableAction("", "", ""));

    [RelayCommand]
    private void RemoveAction(EditableAction action) => Actions.Remove(action);

    [RelayCommand]
    private Task SaveEditsAsync() => RunAsync(async token =>
    {
        var draft = Draft!;
        var content = draft.Content with
        {
            Title = EditTitle?.Trim() ?? "",
            Sections = Sections.Select(section => new DocumentSection(section.Heading, section.Text)).ToArray(),
            Actions = Actions.Where(action => !string.IsNullOrWhiteSpace(action.Text))
                .Select(action => new DocumentAction(action.Text, Optional(action.Owner), Optional(action.Deadline))).ToArray()
        };
        if (!DocumentWorkflow.Validate(content))
            throw new InvalidOperationException("Vul een documenttitel en koppen in en controleer de tekstlengte.");
        await StoreAndOpenAsync(draft with { Content = content, Approved = false }, token);
        Status = "Wijzigingen opgeslagen. Controleer het document opnieuw.";
    }, default);

    [RelayCommand(CanExecute = nameof(CanRemoveChart))]
    private Task RemoveChartAsync() => RunAsync(async token =>
    {
        var draft = Draft!;
        await StoreAndOpenAsync(draft with { Content = draft.Content with { Chart = null }, Approved = false, ChartSources = [] }, token);
        Status = "Grafiek verwijderd.";
    }, default);

    [RelayCommand(CanExecute = nameof(CanApprove))]
    private Task ApproveAsync() => RunAsync(async token =>
    {
        if (Editing)
            throw new InvalidOperationException("Sla de bewerkingen eerst op.");
#if ANDROID
        if (HasVisualizations && !_viewedEvidence)
        {
            ShowsChartSources = true;
            _viewedEvidence = true;
            Status = "Controleer de bronwaarden en bevestig daarna het concept.";
            return;
        }
#endif
        var current = Draft!;
        var transcript = _transcript!;
        if (IsOlderTranscript && (DocumentWorkflow.ChartEvidence(current.Content.Chart, transcript).Any(string.IsNullOrEmpty) ||
            current.Content.Tables.Any(table => !DocumentWorkflow.HasTableEvidence(table, transcript))))
            throw new InvalidOperationException("Bronwaarden zijn gewijzigd. Verwijder de grafiek of maak een nieuw concept.");
        var draft = current with { Approved = true, ReviewedAgainstRevision = transcript.Revision };
        await StoreAndOpenAsync(draft, token);
        Status = OperatingSystem.IsWindows() ? null : "Goedgekeurd. Je kunt het document nu exporteren.";
    }, default);

    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
#if ANDROID
        await RunAsync(async _ =>
        {
            try
            {
                if (await AndroidExportFolder.ChooseAsync() is { } folder)
                {
                    _androidFolder = folder;
                    ExportFolder = folder.Name;
                }
            }
            catch (Java.Lang.Exception) { Status = "De Android-bestandskiezer kon niet worden geopend."; }
        }, default);
#else
        var window = Application.Current!.Windows.First().Handler?.PlatformView as Microsoft.UI.Xaml.Window;
        if (window is null)
            return;
        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
            ExportFolder = folder.Path;
#endif
    }

    [RelayCommand(CanExecute = nameof(CanSaveExport))]
    private Task ExportAsync() => RunAsync(async token =>
    {
        var name = ExportName?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.Contains('\\') || name.EndsWith('.') || ExportFolder is null)
            throw new InvalidOperationException("Kies een geldige bestandsnaam en een doelmap.");
        var statuses = new List<string>();
        if (ExportWord)
            await ExportOneAsync(".docx", name, statuses, token);
        if (ExportPdf)
            await ExportOneAsync(".pdf", name, statuses, token);
        Status = statuses.Count == 0 ? "Kies Word, PDF of beide." : string.Join("\n", statuses);
    }, default);

    private async Task ExportOneAsync(string extension, string name, List<string> statuses, CancellationToken token)
    {
        var label = extension == ".pdf" ? "PDF" : "Word";
#if WINDOWS
        var path = Path.Combine(ExportFolder!, name + extension);
#endif
        try
        {
#if ANDROID
            var path = await _androidFolder!.SaveAsync(export, Draft!, name + extension, Overwrite, token);
#else
            await export.WriteAsync(Draft!, path, Overwrite, token);
#endif
            statuses.Add($"{label}: opgeslagen");
            if (extension == ".pdf")
            {
                PdfPath = path;
                ExportPdf = false;
            }
            else
            {
                WordPath = path;
                ExportWord = false;
            }
        }
#if ANDROID
        catch (InvalidOperationException ex) { statuses.Add($"{label}: {ex.Message}"); }
        catch (Exception ex) when (ex is Java.Lang.Exception or IOException or UnauthorizedAccessException or ArgumentException)
        { statuses.Add($"{label}: opslaan mislukt. Controleer de doelmap en de toegang."); }
#else
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            statuses.Add(File.Exists(path) && !Overwrite ? $"{label}: bestaat al. Kies een andere naam of bevestig overschrijven."
                : $"{label}: opslaan mislukt. Controleer de doelmap en of het bestand is geopend.");
        }
#endif
    }

    [RelayCommand]
    private Task OpenWordAsync() => OpenFileAsync(WordPath, ".docx");

    [RelayCommand]
    private Task OpenPdfAsync() => OpenFileAsync(PdfPath, ".pdf");

    [RelayCommand]
    private Task ShareWordAsync() => OpenFileAsync(WordPath, ".docx", share: true);

    [RelayCommand]
    private Task SharePdfAsync() => OpenFileAsync(PdfPath, ".pdf", share: true);

    [RelayCommand]
    private async Task OpenExportFolderAsync()
    {
        if (ExportFolder is not null && !await recordings.OpenFolderAsync(ExportFolder))
            Status = "De exportmap kon niet worden geopend.";
    }

    private Task OpenFileAsync(string? path, string extension, bool share = false)
    {
#if ANDROID
        if (path is not null)
        {
            try { AndroidExportFolder.Open(path, share, extension); }
            catch (Java.Lang.Exception) { Status = "Het exportbestand kon niet worden geopend."; }
        }
        return Task.CompletedTask;
#else
        return OpenWindowsFileAsync(path);
#endif
    }

#if WINDOWS
    private async Task OpenWindowsFileAsync(string? path)
    {
        if (path is not null)
        {
            try { await Launcher.Default.OpenAsync(new OpenFileRequest(Path.GetFileName(path), new ReadOnlyFile(path))); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Status = "Het exportbestand kon niet worden geopend.";
            }
        }
    }
#endif

    private async Task StoreAndOpenAsync(DocumentDraft draft, CancellationToken token)
    {
        await recordings.SaveDraftAsync(_folder!, draft);
        Drafts = await recordings.LoadDraftsAsync(_folder!);
        SelectedDraft = Drafts.FirstOrDefault(item => item.Id == draft.Id);
        if (Draft?.Id == draft.Id && Draft.Content == draft.Content && !PreviewFailed)
        {
            // Approval changes only the review status. Keep the current reading position.
            Draft = draft;
            return;
        }
        await SetDraftAsync(draft, token);
    }

    private async Task SetDraftAsync(DocumentDraft draft, CancellationToken token)
    {
        if (Draft?.Id != draft.Id || Draft.Content != draft.Content)
        {
            PdfPath = WordPath = null;
            ExportWord = ExportPdf = true;
            ExportName = string.Concat(draft.Content.Title.Select(character =>
                Path.GetInvalidFileNameChars().Contains(character) ? '_' : character)).TrimEnd(' ', '.');
        }
        await ClearPreviewAsync();
        Draft = draft;
        Editing = false;
        ShowsExport = false;
        FillEditors(draft);
        try
        {
            var preview = _preview = await export.PreviewAsync(draft, token);
            if (preview.PageCount == 0)
                throw new InvalidOperationException("Het afdrukvoorbeeld heeft geen pagina’s.");
            // Keep approval disabled until the first page has actually rendered. The
            // virtualized list requests later pages only when they come into view.
            var firstBytes = await preview.RenderAsync(0, token);
            PreviewPages = Enumerable.Range(0, preview.PageCount).Select(index =>
                new DocumentPreviewPage($"Pagina {index + 1} van {preview.PageCount}", index == 0
                    ? ImageSource.FromStream(() => new MemoryStream(firstBytes, writable: false))
                    : PageImage(preview, index))).ToArray();
        }
        catch
        {
            await ClearPreviewAsync();
            PreviewFailed = true;
            throw;
        }
    }

    private async Task ClearPreviewAsync()
    {
#if ANDROID
        _viewedEvidence = false;
#endif
        var previous = _preview;
        _preview = null;
        PreviewPages = [];
        PageIndex = 0;
        PreviewFailed = false;
        ShowsSourceText = ShowsChartSources = false;
        if (previous is not null)
            await previous.DisposeAsync();
    }

    private void FillEditors(DocumentDraft draft)
    {
        EditTitle = draft.Content.Title;
        Sections.Clear();
        foreach (var section in draft.Content.Sections)
            Sections.Add(new EditableSection(section.Heading, section.Text));
        Actions.Clear();
        foreach (var action in draft.Content.Actions)
            Actions.Add(new EditableAction(action.Text, action.Owner ?? "", action.Deadline ?? ""));
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, CancellationToken token, bool refreshConnectionOnFailure = false)
    {
        if (Busy)
            return;
        Busy = true;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        try { await action(deadline.Token); }
        catch (OperationCanceledException) { Status = token.IsCancellationRequested ? "Geannuleerd." : "De bewerking duurde te lang."; }
        catch (InvalidOperationException ex)
        {
            Status = ex.Message;
            if (refreshConnectionOnFailure)
                await Settings.ReloadAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or UnauthorizedAccessException
            or ArgumentException or KeyNotFoundException or FormatException or System.Runtime.InteropServices.COMException)
        { Status = "De bewerking kon niet worden voltooid. Het bestaande transcript en de concepten blijven behouden."; }
        finally { Busy = false; }
    }

    private static string? Optional(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

public sealed record DocumentPreviewPage(string Label, ImageSource Image)
{
    public override string ToString() => Label;
}

public sealed record ReasoningChoice(string? Effort, string Label)
{
    public override string ToString() => Label;
}

public sealed class EditableSection(string heading, string text)
{
    public string Heading { get; set; } = heading;
    public string Text { get; set; } = text;
}

public sealed class EditableAction(string text, string owner, string deadline)
{
    public string Text { get; set; } = text;
    public string Owner { get; set; } = owner;
    public string Deadline { get; set; } = deadline;
}
