using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Input;
using TranscrAI.ViewModels;
using AutomationProperties = Microsoft.UI.Xaml.Automation.AutomationProperties;
using Native = Microsoft.UI.Xaml.Controls;
using Point = System.Drawing.Point;
using SolidColorBrush = Microsoft.UI.Xaml.Media.SolidColorBrush;
using VirtualKey = Windows.System.VirtualKey;
using Xaml = Microsoft.UI.Xaml;

namespace TranscrAI.WinUI;

public sealed partial class FloatingMenu : Native.UserControl, IDisposable
{
    private enum View { Closed, Menu, Dictation, Compact }

    private const string LeftKey = "windows.floating-menu.left";
    private const string TopKey = "windows.floating-menu.top";
    private readonly Xaml.Window _owner;
    private readonly WorkspaceViewModel _workspace;
    private readonly IPreferences _preferences;
    private readonly FloatingWindow _button;
    private readonly FloatingWindow _popup;
    private readonly Native.Button _launcher;
    private readonly DispatcherQueueTimer _leave;
    private readonly DispatcherQueueTimer _meter;
    private readonly DisplayAreaWatcher _displays;
    private RecordingCaptureViewModel Capture => _workspace.Capture;
    private QuickDictationViewModel Quick => Capture.Quick;
    private View _view;
    private WorkspaceSection? _recovery;
    private FloatingPlacement _layout;
    private Point? _position;
    private FloatingDrag? _drag;
    private uint _pointerId;
    private bool _dragged;
    private bool _keyboard;
    private bool _reviewOnly;
    private bool _closing;
    private bool _disposed;

    internal FloatingMenu(Xaml.Window owner, WorkspaceViewModel workspace, IPreferences preferences)
    {
        InitializeComponent();
        _owner = owner;
        _workspace = workspace;
        _preferences = preferences;
        if (preferences.ContainsKey(LeftKey) && preferences.ContainsKey(TopKey))
            _position = new Point(preferences.Get(LeftKey, 0), preferences.Get(TopKey, 0));

        _launcher = (Native.Button)((Xaml.DataTemplate)Resources["Launcher"]).LoadContent();
        _button = new FloatingWindow("TranscrAI · Zwevend menu", _launcher, Brush("Surface"), Hide);
        _popup = new FloatingWindow("TranscrAI · Dictaat", this, Brush("Surface"), Dismiss, PopupDeactivated);
        _leave = DispatcherQueue.CreateTimer();
        _leave.Interval = TimeSpan.FromMilliseconds(300);
        _leave.IsRepeating = false;
        _leave.Tick += (_, _) =>
        {
            if (_view == View.Menu && !_keyboard)
                Dismiss();
        };
        _launcher.AddHandler(PointerEnteredEvent, new PointerEventHandler(Enter), true);
        _launcher.AddHandler(PointerExitedEvent, new PointerEventHandler(Leave), true);
        _launcher.Click += (_, _) =>
        {
            if (!_dragged)
                OpenMenu();
        };
        _launcher.AddHandler(PointerPressedEvent, new PointerEventHandler(Pressed), true);
        _launcher.AddHandler(PointerMovedEvent, new PointerEventHandler(Moved), true);
        _launcher.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(Released), true);
        _launcher.AddHandler(PointerCanceledEvent, new PointerEventHandler(Released), true);
        _launcher.AddHandler(PointerReleasedEvent, new PointerEventHandler(Released), true);
        AddHandler(PointerEnteredEvent, new PointerEventHandler(Enter), true);
        AddHandler(PointerExitedEvent, new PointerEventHandler(Leave), true);

        _meter = DispatcherQueue.CreateTimer();
        _meter.Interval = TimeSpan.FromMilliseconds(80);
        _meter.Tick += (_, _) => Sample();
        for (var i = 0; i < 16; i++)
            Levels.Children.Add(new Native.Border
            {
                Background = Brush("Accent"), Width = 2, Height = 2,
                CornerRadius = new Xaml.CornerRadius(1), VerticalAlignment = Xaml.VerticalAlignment.Center
            });

        ApplyTheme();
        Application.Current!.RequestedThemeChanged += ThemeChanged;
        workspace.PropertyChanged += Changed;
        workspace.Detail.PropertyChanged += Changed;
        workspace.Detail.Documents.PropertyChanged += Changed;
        Capture.PropertyChanged += Changed;
        Capture.Model.PropertyChanged += Changed;
        Quick.PropertyChanged += Changed;
        _displays = DisplayArea.CreateWatcher();
        _displays.Added += DisplayChanged;
        _displays.Updated += DisplayChanged;
        _displays.Removed += DisplayChanged;
        _displays.Start();
        Refresh();
    }

    private SolidColorBrush Brush(string key) => (SolidColorBrush)Resources[key];

    private void ApplyTheme()
    {
        var app = Application.Current!;
        var dark = app.RequestedTheme == AppTheme.Dark;
        RequestedTheme = _launcher.RequestedTheme = dark ? Xaml.ElementTheme.Dark : Xaml.ElementTheme.Light;
        foreach (var name in new[] { "Surface", "Ink", "Muted", "Accent", "OnAccent", "Divider", "Tint" })
        {
            var key = dark ? "Dark" + name : name == "OnAccent" ? "LightSurface" : "Light" + name;
            var color = (Color)app.Resources[key];
            Brush(name).Color = Windows.UI.Color.FromArgb(255, (byte)(color.Red * 255), (byte)(color.Green * 255), (byte)(color.Blue * 255));
        }
    }

    private void ThemeChanged(object? sender, AppThemeChangedEventArgs args) => ApplyTheme();

    private void DisplayChanged(DisplayAreaWatcher sender, DisplayArea area) =>
        DispatcherQueue.TryEnqueue(Refresh);

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == Quick)
        {
            if (e.PropertyName == nameof(Quick.Phase))
            {
                if (Quick.Phase == QuickPhase.Idle)
                {
                    _view = View.Closed;
                    Transcript.Text = "";
                }
                else if (Quick.Phase == QuickPhase.Preparing)
                {
                    _view = View.Dictation;
                    Clock.Text = "00:00";
                    foreach (Native.Border bar in Levels.Children)
                        bar.Height = 2;
                }
                else if (Quick.Phase == QuickPhase.Review)
                {
                    _view = View.Dictation;
                    FocusFirst();
                }
                if (Quick.Phase == QuickPhase.Listening)
                    _meter.Start();
                else
                    _meter.Stop();
            }
            else if (e.PropertyName != nameof(Quick.Text) || _view == View.Compact)
                return;
        }
        else if (e.PropertyName is not (nameof(_workspace.FloatingMenuEnabled) or nameof(_workspace.ShowsWizard)
                 or nameof(_workspace.Switching) or nameof(Capture.Busy) or nameof(Capture.Phase)
                 or nameof(Capture.Model.IsReady) or nameof(Capture.Model.IsBusy)))
            return;
        Refresh();
    }

    private bool Enabled => !_closing && !_disposed && _workspace.FloatingMenuEnabled && !_workspace.ShowsWizard;
    private bool CanListen => !Capture.Busy && !Capture.HasOpenRecording && !_workspace.Switching &&
        !_workspace.Detail.Busy && !Capture.Model.IsBusy;

    private void Enter(object sender, PointerRoutedEventArgs args)
    {
        _leave.Stop();
        if (ReferenceEquals(sender, _launcher) && _drag is null && !_dragged)
            OpenMenu();
    }

    private void Leave(object sender, PointerRoutedEventArgs args) => _leave.Start();

    private void OpenMenu()
    {
        if (!Enabled || _view != View.Closed)
            return;
        _view = View.Menu;
        Refresh();
    }

    internal void OpenWithKeyboard()
    {
        if (!Enabled)
            return;
        if (_view == View.Compact)
            ShowResult();
        else
            OpenMenu();
        FocusPopup();
    }

    private void FocusPopup()
    {
        _keyboard = true;
        _popup.Activate();
        FocusFirst();
    }

    private void PopupDeactivated()
    {
        if (!_keyboard)
            return;
        _keyboard = false;
        if (_view == View.Menu)
            Dismiss();
    }

    private void FocusFirst() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_disposed || !_keyboard || _view == View.Closed)
            return;
        var first = Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(_view == View.Menu ? Actions : Panel);
        if (first is Xaml.UIElement control)
            control.Focus(Xaml.FocusState.Keyboard);
    });

    private void Dismiss()
    {
        if (_closing || Quick.Phase == QuickPhase.Copying)
            return;
        var returnFocus = _keyboard;
        _keyboard = false;
        _view = Quick.Active ? View.Compact : View.Closed;
        Refresh();
        if (returnFocus)
            _owner.Activate();
    }

    private void Hide()
    {
        if (!Quick.CanHide)
            return;
        Dismiss();
        _workspace.FloatingMenuEnabled = false;
    }

    private void Refresh()
    {
        if (_disposed || _closing)
            return;
        // Returning from the close dialog can temporarily show just the
        // transcript, without re-enabling a hidden launcher or leaving setup.
        if (Enabled || _view != View.Dictation)
            _reviewOnly = false;
        if (!Enabled && !_reviewOnly)
        {
            _drag = null;
            _dragged = false;
            _view = View.Closed;
            _keyboard = false;
            _button.Hide();
            _popup.Hide();
            return;
        }

        if (_drag is not null && _dragged && _view == View.Closed)
            return;
        _layout = FloatingWindow.Placement(_owner, _position);
        var button = _layout.Button(_position);
        _position ??= button.Location;
        if (_view is View.Closed or View.Menu)
            _button.Show(button, button.Width / 2);
        else
            _button.Hide();
        if (_view == View.Closed)
        {
            _popup.Hide();
            return;
        }

        var menu = _view == View.Menu;
        var compact = _view == View.Compact;
        Actions.Visibility = Show(menu);
        Panel.Visibility = Show(!menu);
        if (menu)
        {
            Listen.Visibility = Show(!Quick.Uncopied);
            Listen.IsEnabled = CanListen;
            ListenLabel.Text = Capture.Model.IsBusy ? "Model laden…" : "Luisteren";
            AutomationProperties.SetName(Listen, ListenLabel.Text);
            Review.Visibility = Show(Quick.Text.Length > 0);
            NewNote.IsEnabled = Recording.IsEnabled = !_workspace.Switching &&
                !_workspace.Detail.Busy && !_workspace.Detail.Documents.Busy;
            RecordingLabel.Text = Capture.RecordingLabel;
            AutomationProperties.SetName(Recording, RecordingLabel.Text);
        }
        else
            ShowDictation(compact);

        var radius = menu ? 10 : 20;
        Sheet.CornerRadius = new Xaml.CornerRadius(radius);
        var available = new Windows.Foundation.Size(_layout.Work.Width / _layout.Scale, _layout.Work.Height / _layout.Scale);
        Sheet.Width = double.NaN;
        if (!menu)
        {
            // Accommodate Windows text scaling independently of monitor DPI.
            Controls.Measure(available);
            var minimum = Controls.DesiredSize.Width + Panel.Padding.Left + Panel.Padding.Right + 2;
            Sheet.Width = Math.Min(available.Width, Math.Max(compact ? 320 : 440, minimum));
        }
        Sheet.Measure(available);
        var bounds = _layout.Panel(button, _layout.Pixels(Sheet.DesiredSize.Width), _layout.Pixels(Sheet.DesiredSize.Height), menu);
        _popup.Show(bounds, _layout.Pixels(radius));
    }

    private static Xaml.Visibility Show(bool visible) => visible ? Xaml.Visibility.Visible : Xaml.Visibility.Collapsed;

    private void ShowDictation(bool compact)
    {
        var available = Quick.Phase == QuickPhase.Review;
        var hasText = Quick.Text.Length > 0;
        Panel.Padding = compact ? new Xaml.Thickness(10, 7, 8, 7) : new Xaml.Thickness(15, 14, 15, 14);
        Preview.Visibility = Show(!compact);
        Scroll.Visibility = Show(hasText || !available);
        Transcript.Foreground = Brush(hasText ? "Ink" : "Muted");
        var text = hasText ? Quick.Text : Quick.Phase switch
        {
            QuickPhase.Preparing => "Microfoon voorbereiden…",
            QuickPhase.Listening => "Ik luister…",
            _ => "Dictaat afronden…"
        };
        if (Transcript.Text != text)
        {
            var follow = Scroll.ScrollableHeight - Scroll.VerticalOffset < 4;
            Transcript.Text = text;
            if (follow)
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    if (!_disposed && _view == View.Dictation)
                        Scroll.ChangeView(null, Scroll.ScrollableHeight, null, true);
                });
        }
        Problem.Text = Quick.Error ?? "";
        Problem.Visibility = Show(Quick.Error is not null);
        Signal.Visibility = Show(Quick.CanStop);
        Progress.Text = Quick.Phase switch
        {
            QuickPhase.Finishing when compact || hasText => "Afronden…",
            QuickPhase.Copying => "Kopiëren…",
            QuickPhase.Review when hasText => Clock.Text,
            _ => ""
        };
        Discard.Visibility = Show(!compact && Quick.Phase != QuickPhase.Finishing);
        Discard.IsEnabled = Quick.Phase != QuickPhase.Copying;
        DiscardIcon.Glyph = available && hasText ? "\uE74D" : "\uE711";
        NameButton(Discard, Quick.Active ? "Dictaat annuleren" : hasText ? "Dictaat wissen" : "Sluiten");
        Stop.Visibility = Show(Quick.CanStop);
        CopyNow.Visibility = Show(!compact && Quick.Phase == QuickPhase.Listening);
        Retry.Visibility = Show(available && !hasText);
        _recovery = !Capture.Model.IsReady ? WorkspaceSection.Models :
            Capture.ManualSetup.Microphone is null ? WorkspaceSection.Recording : null;
        Retry.Content = _recovery switch
        {
            WorkspaceSection.Models => "Modellen openen",
            WorkspaceSection.Recording => "Microfoon kiezen",
            _ => "Opnieuw luisteren"
        };
        Retry.IsEnabled = CanListen;
        Copy.Visibility = Show(hasText && !Quick.Active);
        Copy.IsEnabled = available;
        CopyIcon.Glyph = Quick.Copied ? "\uE73E" : "\uE8C8";
        CopyLabel.Text = Quick.Copied ? "Gekopieerd" : "Kopiëren";
        FoldIcon.Glyph = compact ? "\uE70E" : "\uE70D";
        Fold.IsEnabled = Quick.Phase != QuickPhase.Copying;
        NameButton(Fold, compact ? "Dictaat uitklappen" : "Dictaat inklappen");
    }

    private static void NameButton(Native.Button button, string name)
    {
        AutomationProperties.SetName(button, name);
        Native.ToolTipService.SetToolTip(button, name);
    }

    private void Sample()
    {
        var elapsed = Capture.DictationTime;
        var showHours = elapsed.TotalHours >= 1;
        var resize = showHours && Clock.Text.Length == 5;
        Clock.Text = elapsed.ToString(showHours ? @"hh\:mm\:ss" : @"mm\:ss");
        if (resize)
            Refresh();
        for (var i = 1; i < Levels.Children.Count; i++)
            ((Native.Border)Levels.Children[i - 1]).Height = ((Native.Border)Levels.Children[i]).Height;
        ((Native.Border)Levels.Children[^1]).Height = 2 + 20 * Math.Sqrt(Math.Clamp(Capture.DictationLevel, 0, 1));
    }

    private async void StartListening(object sender, Xaml.RoutedEventArgs args)
    {
        if (!Enabled || !CanListen || Quick.Uncopied)
            return;
        _workspace.Detail.ClosePlayback();
        var work = Capture.ListenAsync();
        FocusFirst();
        await work;
    }

    private void RetryListening(object sender, Xaml.RoutedEventArgs args)
    {
        if (_recovery is { } section)
            OpenWorkspace(section);
        else
            StartListening(sender, args);
    }

    private void OpenResult(object sender, Xaml.RoutedEventArgs args) => ShowResult();

    internal void ShowResult()
    {
        _view = View.Dictation;
        Refresh();
        FocusFirst();
    }

    private async void StopListening(object sender, Xaml.RoutedEventArgs args)
    {
        if (Quick.CanStop)
            await Capture.StopDictationAsync();
    }

    private async void CopyDictation(object sender, Xaml.RoutedEventArgs args)
    {
        if (Quick.CanStop)
            await Capture.StopDictationAsync(QuickStop.Copy);
        else
            await Quick.CopyAsync();
    }

    private async void DiscardDictation(object sender, Xaml.RoutedEventArgs args)
    {
        if (Quick.CanStop)
            await Capture.StopDictationAsync(QuickStop.Discard);
        else
            Quick.Clear();
        if (Quick.Phase == QuickPhase.Idle)
            Dismiss();
    }

    private void TogglePanel(object sender, Xaml.RoutedEventArgs args)
    {
        if (_view == View.Compact)
            ShowResult();
        else
            Dismiss();
    }

    private void HideMenu(object sender, Xaml.RoutedEventArgs args) => Hide();
    private void OpenNote(object sender, Xaml.RoutedEventArgs args) => OpenWorkspace(null);
    private void OpenRecording(object sender, Xaml.RoutedEventArgs args) => OpenWorkspace(WorkspaceSection.Recording);

    private void OpenWorkspace(WorkspaceSection? section)
    {
        Dismiss();
        ActivateWorkspace();
        if (section is null)
            _workspace.NewNoteCommand.Execute(null);
        else
            _workspace.NavigateCommand.Execute(section);
    }

    private void ActivateWorkspace()
    {
        if (_owner.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        _owner.Activate();
    }

    // These topmost windows otherwise remain interactive in front of the
    // workspace's modal dialogs, including a close request from the taskbar.
    internal void BeginClose()
    {
        _closing = true;
        _drag = null;
        _dragged = false;
        _keyboard = false;
        _leave.Stop();
        if (_view == View.Menu)
            _view = View.Closed;
        _popup.Hide();
        _button.Hide();
    }

    internal async Task<bool> ConfirmDiscardAsync()
    {
        ActivateWorkspace();
        var dialog = new Native.ContentDialog
        {
            XamlRoot = _owner.Content.XamlRoot, RequestedTheme = RequestedTheme,
            Title = "Dictaat wissen?", Content = "Je hebt de tekst nog niet gekopieerd.",
            PrimaryButtonText = "Wissen en sluiten", CloseButtonText = "Terug naar dictaat",
            DefaultButton = Native.ContentDialogButton.Close
        };
        try { return await dialog.ShowAsync() == Native.ContentDialogResult.Primary; }
        // A different dialog can already be open in the workspace.
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    internal void CancelClose(bool review)
    {
        _closing = false;
        if (review)
        {
            _reviewOnly = !Enabled;
            ShowResult();
            FocusPopup();
        }
        else
            Refresh();
    }

    private void OnKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Escape)
        {
            args.Handled = true;
            Dismiss();
        }
        else if (_view == View.Dictation && Scroll.ScrollableHeight > 0 &&
                 args.Key is VirtualKey.Home or VirtualKey.End or VirtualKey.PageUp or VirtualKey.PageDown)
        {
            var offset = args.Key switch
            {
                VirtualKey.Home => 0,
                VirtualKey.End => Scroll.ScrollableHeight,
                VirtualKey.PageUp => Scroll.VerticalOffset - Scroll.ViewportHeight,
                _ => Scroll.VerticalOffset + Scroll.ViewportHeight
            };
            Scroll.ChangeView(null, Math.Clamp(offset, 0, Scroll.ScrollableHeight), null, true);
            args.Handled = true;
        }
        else if (_view == View.Menu && args.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.Home or VirtualKey.End)
        {
            var items = Actions.Children.OfType<Native.Button>()
                .Where(b => b.Visibility == Xaml.Visibility.Visible && b.IsEnabled).ToList();
            if (items.Count == 0)
                return;
            var current = items.FindIndex(b => b.FocusState != Xaml.FocusState.Unfocused);
            var next = args.Key switch
            {
                VirtualKey.Home => 0,
                VirtualKey.End => items.Count - 1,
                VirtualKey.Up => current <= 0 ? items.Count - 1 : current - 1,
                _ => (current + 1) % items.Count
            };
            args.Handled = items[next].Focus(Xaml.FocusState.Keyboard);
        }
    }

    private Point LocalToScreen(Windows.Foundation.Point local)
    {
        return new Point(_button.Bounds.X + _layout.Pixels(local.X), _button.Bounds.Y + _layout.Pixels(local.Y));
    }

    private void Pressed(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(_launcher);
        if (_drag is not null || !point.Properties.IsLeftButtonPressed)
            return;
        // Button captures the pressing pointer before this handled-event listener.
        _pointerId = point.PointerId;
        _drag = new FloatingDrag(LocalToScreen(point.Position), _button.Bounds);
        _dragged = false;
    }

    private void Moved(object sender, PointerRoutedEventArgs args)
    {
        if (_drag is not { } drag || args.Pointer.PointerId != _pointerId)
            return;
        var point = args.GetCurrentPoint(_launcher);
        if (FloatingWindow.ScreenPointer(point) is { } cursor)
            Drag(drag, cursor);
        else if (point.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse)
            Drag(drag, LocalToScreen(point.Position));
    }

    private void Drag(FloatingDrag drag, Point cursor)
    {
        if (!_dragged)
        {
            if (Math.Abs(cursor.X - drag.Start.X) + Math.Abs(cursor.Y - drag.Start.Y) < _layout.Pixels(5))
                return;
            _dragged = true;
            _keyboard = false;
            _view = View.Closed;
            _leave.Stop();
            _popup.Hide();
        }
        _layout = FloatingWindow.Placement(_owner, cursor);
        var button = drag.At(cursor, _layout);
        _button.Show(button, button.Width / 2);
    }

    private void Released(object sender, PointerRoutedEventArgs args)
    {
        if (_drag is not { } drag || args.Pointer.PointerId != _pointerId)
            return;
        _drag = null;
        if (_dragged)
        {
            var point = args.GetCurrentPoint(_launcher);
            if (!point.Properties.IsLeftButtonPressed && FloatingWindow.ScreenPointer(point) is { } cursor)
                Drag(drag, cursor);
            var button = _layout.Button(_button.Bounds.Location);
            _position = button.Location;
            _button.Show(button, button.Width / 2);
            _preferences.Set(LeftKey, button.Left);
            _preferences.Set(TopKey, button.Top);
            // Suppress a Click raised by this pointer release only.
            DispatcherQueue.TryEnqueue(() => _dragged = false);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _displays.Stop();
        _displays.Added -= DisplayChanged;
        _displays.Updated -= DisplayChanged;
        _displays.Removed -= DisplayChanged;
        _meter.Stop();
        _leave.Stop();
        Application.Current!.RequestedThemeChanged -= ThemeChanged;
        _workspace.PropertyChanged -= Changed;
        _workspace.Detail.PropertyChanged -= Changed;
        _workspace.Detail.Documents.PropertyChanged -= Changed;
        Capture.PropertyChanged -= Changed;
        Capture.Model.PropertyChanged -= Changed;
        Quick.PropertyChanged -= Changed;
        _popup.Close();
        _button.Close();
    }
}
