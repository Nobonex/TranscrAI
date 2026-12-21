using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using TranscrAI.ViewModels;
using Native = Microsoft.UI.Xaml.Controls;
using WinXaml = Microsoft.UI.Xaml;

namespace TranscrAI.Views;

// Keep the same editor alive across tabs, window resizes and pauses.
public partial class WindowsNotebookView : ContentView
{
    internal const double LiveSplitWidth = 660;
    internal const double SavedSplitWidth = 700;
    private SessionNotesViewModel? _notes;

    public WindowsNotebookView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Resize();
    }

    public View TranscriptContent
    {
        get => TranscriptHost.Content;
        set => TranscriptHost.Content = value;
    }

    public bool IsLiveView { get; set; }

    internal void ShowTimestamp(bool show) => Timestamp.IsVisible = show;
    internal void ShowDocuments(bool show) => Toolbar.IsVisible = !show;

    // MAUI's Windows CollectionView template uses a ScrollViewer, not ItemsView.ScrollView.
    internal static Native.ScrollViewer? TranscriptScroll(CollectionView list)
    {
        return list.Handler?.PlatformView is Native.ItemsView view ? Find(view) : null;

        static Native.ScrollViewer? Find(WinXaml.DependencyObject root)
        {
            if (root is Native.ScrollViewer viewer)
                return viewer;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                if (Find(VisualTreeHelper.GetChild(root, i)) is { } child)
                    return child;
            return null;
        }
    }

    protected override void OnBindingContextChanged()
    {
        if (_notes is not null)
            _notes.PropertyChanged -= OnNotesChanged;
        base.OnBindingContextChanged();
        _notes = BindingContext as SessionNotesViewModel;
        if (_notes is not null)
            _notes.PropertyChanged += OnNotesChanged;
        WritingArea.Bind(_notes);
        Resize();
        LayoutPage();
        if (_notes?.IsNewNote == true)
            FocusNotes();
    }

    private void Resize()
    {
        if (_notes is { IsStandalone: false })
            _notes.CanSplit = Width >= (IsLiveView ? LiveSplitWidth : SavedSplitWidth);
    }

    private void OnNotesChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SessionNotesViewModel.ReadOnly))
            WritingArea.Configure();
        if (args.PropertyName != nameof(SessionNotesViewModel.Page))
            return;
        LayoutPage();
        if (_notes?.ShowsNotes == true)
        {
            WritingArea.Show();
            FocusNotes();
        }
    }

    private void LayoutPage()
    {
        var split = _notes?.IsSplit == true;
        Sheet.SetColumnSpan(TranscriptHost, split ? 1 : 2);
        Sheet.SetColumn(WritingArea, split ? 1 : 0);
        Sheet.SetColumnSpan(WritingArea, split ? 1 : 2);
        TranscriptHost.Margin = new Thickness(0, 0, split ? 16 : 0, 0);
        WritingArea.Margin = new Thickness(split ? 16 : 0, 0, 0, 0);
    }

    internal void FocusNotes()
    {
        // Wait for the newly selected page to become visible and for the
        // invoking button to finish its own focus handling.
        var target = _notes;
        DispatcherQueue.GetForCurrentThread().TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_notes == target && target is { ShowsNotes: true, ReadOnly: false })
                WritingArea.FocusText();
        });
    }

    internal static void StyleTextBox(object? sender, EventArgs e)
    {
        if (sender is not View { Handler.PlatformView: Native.TextBox box })
            return;
        box.BorderThickness = new WinXaml.Thickness(0);
        box.Padding = new WinXaml.Thickness(0, 5, 0, 5);
        var clear = new WinXaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
                     "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = clear;
        box.Resources["TextControlBorderThemeThicknessFocused"] = new WinXaml.Thickness(0);
    }

    private async void InsertTime(object? sender, EventArgs e)
    {
        if (Window?.Page is not MainPage page || page.ViewModel.Switching || _notes is null ||
            page.ViewModel.Capture.Notes != _notes)
            return;
        try { await WritingArea.InsertAsync(_notes, $"[{page.ViewModel.Capture.NoteOffset:hh\\:mm\\:ss}]", timestamp: true); }
        catch (IOException)
        {
            await page.DisplayAlertAsync("Tijd niet ingevoegd", "Controleer het schrijfvlak en probeer opnieuw.", "Sluiten");
        }
    }

    private async void ToggleDictation(object? sender, EventArgs e)
    {
        if (Window?.Page is not MainPage page || _notes is not { } notes)
            return;
        var workspace = page.ViewModel;
        if (notes.Dictating)
        {
            await workspace.Capture.StopDictationAsync();
            if (notes == _notes && !workspace.Switching)
                FocusNotes();
        }
        else if (!workspace.Switching && !workspace.Detail.Busy && await WritingArea.BeginDictationAsync()
                 && notes == _notes && !workspace.Switching && !workspace.Detail.Busy)
        {
            workspace.Detail.ClosePlayback();
            await workspace.Capture.DictateAsync(notes, text => WritingArea.InsertAsync(notes, text));
        }
    }
}
