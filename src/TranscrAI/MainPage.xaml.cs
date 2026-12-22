using TranscrAI.ViewModels;
using Windows.System;

namespace TranscrAI;

public partial class MainPage : ContentPage
{
    internal WorkspaceViewModel ViewModel { get; }
    internal Views.WindowsTitleBar WorkspaceTitleBar { get; }
    internal WinUI.FloatingMenu? FloatingMenu { get; set; }

    public MainPage(WorkspaceViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        viewModel.InitializeWizard();
        BindingContext = viewModel;
        WorkspaceTitleBar = new Views.WindowsTitleBar(MenuColumn) { BindingContext = viewModel };
        // Bind the WinUI repeater when the editor first becomes visible.
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceViewModel.ShowsDetail) && viewModel.ShowsDetail)
                DetailView.BindingContext = viewModel.Detail;
            if (args.PropertyName is nameof(WorkspaceViewModel.Section) or nameof(WorkspaceViewModel.ProjectsVisible))
                LayoutWorkspace(Width);
        };
        viewModel.Detail.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SessionDetailViewModel.Notes))
                DetailView.ResetScroll();
            if (args.PropertyName == nameof(SessionDetailViewModel.ShowsDocuments))
            {
                DetailBook.ShowDocuments(viewModel.Detail.ShowsDocuments);
                LayoutWorkspace(Width);
            }
        };
        viewModel.Detail.SessionUpdated += async () => await viewModel.ReloadSessionsAsync();
        Loaded += AddShortcuts;
        RecordingChat.SourceSelected += async source => await ViewModel.OpenChatSourceAsync(source, DetailView.ShowSource);
        viewModel.Capture.PropertyChanged += async (_, args) =>
        {
            if (args.PropertyName == nameof(RecordingCaptureViewModel.IsRecordingOrFinishing))
            {
                viewModel.RefreshRecordingShortcut();
                viewModel.Sharing.Knowledge.CaptureChanged();
            }
            if (args.PropertyName == nameof(RecordingCaptureViewModel.Notes))
                viewModel.HighlightSession();
            if (args.PropertyName == nameof(RecordingCaptureViewModel.ShowsLive))
                LayoutWorkspace(Width);
            if (args.PropertyName == nameof(RecordingCaptureViewModel.Status) && Window is { } window)
                window.Title = viewModel.Capture.IsTeamsRecording
                    ? $"{viewModel.Capture.Status} · TranscrAI" : "TranscrAI";

            if (args.PropertyName == nameof(RecordingCaptureViewModel.Busy) &&
                !viewModel.Capture.Busy && viewModel.Capture.Phase == RecordingPhase.Finished && !viewModel.Capture.Dictating)
                await viewModel.InitializeSessionsAsync();
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ViewModel.Dictionary.LoadAsync();
        if (!ViewModel.ShowsWizard)
            await ViewModel.InitializeSessionsAsync();
        if (!ViewModel.Models.HasProfile)
            await ViewModel.InitializeModelsAsync();
        else
            await ViewModel.Capture.Model.CheckAsync();
        if (Window is not null && !ViewModel.ShowsWizard)
            ViewModel.Teams.Start();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        NavigationItems.Spacing = height < 580 ? 0 : 4;
        LayoutWorkspace(width);
    }

    private void LayoutWorkspace(double width)
    {
        if (WorkspaceContent is null || ViewModel is null || width <= 0)
            return;

        var menuWidth = width < 1160 ? 200 : 224;
        var padding = width < 1160 ? 24 : width < 1400 ? 32 : 48;
        var columnWidth = Math.Clamp(width * .21, 232, 304);
        // The overview is always reachable through Sessies. Give the manuscript
        // priority over the duplicate list in narrow windows.
        var remaining = width - menuWidth - columnWidth - 2 * padding - 2;
        var list = (ViewModel.ShowsDetail && !ViewModel.Detail.ShowsDocuments && remaining >= 540) ||
            (ViewModel.ShowsRecording && ViewModel.Capture.ShowsLive &&
             remaining >= Views.WindowsNotebookView.LiveSplitWidth);
        MenuColumn.Width = menuWidth;
        var projects = ViewModel.ShowsNotebook && ViewModel.ProjectsVisible;
        SessionsColumn.Width = projects ? Math.Clamp(width * .23, 244, 330) : list ? columnWidth : 0;
        ProjectList.IsVisible = projects;
        SessionList.IsVisible = list;
        WorkspaceContent.Padding = new Thickness(padding, Height < 580 ? 14 : width < 1160 ? 20 : 28);
    }

    private void AddShortcuts(object? sender, EventArgs e)
    {
        if (Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement root)
            return;
        Loaded -= AddShortcuts;
        var newNote = new Microsoft.UI.Xaml.Input.KeyboardAccelerator
        {
            Key = VirtualKey.N, Modifiers = VirtualKeyModifiers.Control
        };
        newNote.Invoked += (_, args) =>
        {
            if (!ViewModel.ShowsWizard && ViewModel.NewNoteCommand.CanExecute(null))
            {
                args.Handled = true;
                ViewModel.NewNoteCommand.Execute(null);
            }
        };
        root.KeyboardAccelerators.Add(newNote);
        var save = new Microsoft.UI.Xaml.Input.KeyboardAccelerator
        {
            Key = VirtualKey.S, Modifiers = VirtualKeyModifiers.Control
        };
        save.Invoked += async (_, args) =>
        {
            if (ViewModel.Switching || !(ViewModel.ShowsNotebook || ViewModel.ShowsRecording || (ViewModel.ShowsDetail && !ViewModel.Detail.ShowsDocuments)))
                return;
            args.Handled = true;
            await SaveCurrentAsync();
        };
        root.KeyboardAccelerators.Add(save);
        var menu = new Microsoft.UI.Xaml.Input.KeyboardAccelerator
        {
            Key = VirtualKey.D, Modifiers = VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift
        };
        menu.Invoked += (_, args) =>
        {
            if (ViewModel.ShowsWizard || !ViewModel.FloatingMenuEnabled)
                return;
            args.Handled = true;
            FloatingMenu?.OpenWithKeyboard();
        };
        root.KeyboardAccelerators.Add(menu);
    }

    private void OpenFloatingMenu(object? sender, EventArgs e) => FloatingMenu?.OpenWithKeyboard();

    internal async Task SaveCurrentAsync()
    {
        await ViewModel.FlushNotesAsync();
        if (ViewModel.ShowsDetail && ViewModel.Detail.HasEdits && ViewModel.Detail.SaveCommand.CanExecute(null))
            await ViewModel.Detail.SaveCommand.ExecuteAsync(null);
    }

    private void StyleTitle(object? sender, EventArgs e) => Views.WindowsNotebookView.StyleTextBox(sender, e);

    private void NoteTitleCompleted(object? sender, EventArgs e) => DetailBook.FocusNotes();

    private void AlignMenuText(object? sender, EventArgs e)
    {
        if (sender is Button { Handler.PlatformView: Microsoft.UI.Xaml.Controls.Button native })
            native.HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left;
    }
}
