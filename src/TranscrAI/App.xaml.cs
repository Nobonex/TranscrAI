using TranscrAI.Services;
#if ANDROID
using AndroidSpecific = Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;
#endif

namespace TranscrAI;

public partial class App : Application
{
    private readonly ThemePreferences _theme;
    private readonly IServiceProvider _services;

    public App(ThemePreferences theme, IServiceProvider services)
    {
        InitializeComponent();
        Resources.Add(new Style(typeof(Button)) { BasedOn = (Style)Resources["SecondaryButton"] });
#if ANDROID
        AndroidSpecific.Application.SetWindowSoftInputModeAdjust(this, AndroidSpecific.WindowSoftInputModeAdjust.Resize);
#endif
        _theme = theme;
        _services = services;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        UserAppTheme = _theme.SavedTheme;
        var page = _services.GetRequiredService<MainPage>();
#if ANDROID
        var window = new Window(page) { Title = "TranscrAI" };
        window.Resumed += async (_, _) =>
        {
            _ = page.ViewModel.Transfer.DeliverAsync();
            _ = page.ViewModel.Updates.CheckWhenActiveAsync();
            await page.ViewModel.Capture.Setup.RefreshRecordingAccessAsync();
        };
        window.Stopped += (_, _) => page.ViewModel.Detail.ClosePlayback();
        window.Destroying += (_, _) => page.Detach();
#else
        var tray = _services.GetRequiredService<WinUI.SystemTray>();
        var window = new Window(page)
        {
            Title = "TranscrAI",
            TitleBar = page.WorkspaceTitleBar,
            Width = 1280,
            Height = 880,
            MinimumWidth = 860,
            MinimumHeight = 600
        };
        window.Destroying += (_, _) =>
        {
            tray.RemoveIcon();
            page.ViewModel.Transfer.Close();
            page.FloatingMenu?.Dispose();
            page.ViewModel.Teams.Stop();
            page.ViewModel.Sharing.Knowledge.Close();
            page.ViewModel.Chat.Reset();
            page.ViewModel.LibraryChat.Reset();
            page.ViewModel.Updates.OnClosing();
        };
        window.Deactivated += async (_, _) => await page.ViewModel.FlushNotesAsync();
        window.Stopped += async (_, _) =>
        {
            await page.ViewModel.Capture.Setup.Levels.StopAsync();
            await page.ViewModel.Wizard.Devices.Levels.StopAsync();
        };
        // AppWindow lets us defer closing until the active WAV headers are finalized.
        window.Created += (_, _) =>
        {
            _ = Task.Run(() => NoteDictation.RemoveAbandoned(FileSystem.CacheDirectory));
            page.ViewModel.Transfer.SessionsChanged += () => _ = page.ViewModel.ReloadSessionsAsync();
            _ = page.ViewModel.Transfer.StartAsync();
            page.ViewModel.Sharing.Knowledge.Start();
            _ = page.ViewModel.Updates.CheckCommand.ExecuteAsync(null);
            if (window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native)
                return;

            page.FloatingMenu = new WinUI.FloatingMenu(native, page.ViewModel,
                _services.GetRequiredService<IPreferences>(), () => tray.Open(native));
            var closingConfirmed = false;
            var confirming = false;
            native.AppWindow.Closing += async (_, args) =>
            {
                if (!closingConfirmed && !confirming && !tray.Exiting && page.ViewModel.MinimizeToTray)
                {
                    args.Cancel = true;
                    tray.Hide(native);
                    return;
                }

                var capture = page.ViewModel.Capture;
                var checkEdits = page.ViewModel.ShowsDetail && page.ViewModel.Detail.RequiresLeaveCheck;
                // Include changes still in the WebView message queue.
                var checkNotes = capture.Notes?.IsDirty == true || capture.Dictating || capture.Quick.Uncopied ||
                    (page.ViewModel.ShowsRecording && capture.Notes?.ReadEditorAsync is not null) ||
                    (page.ViewModel.ShowsNotebook && page.ViewModel.Book.Current is not null);
                var wizard = page.ViewModel.Wizard;
                var stopSetup = wizard.Busy || wizard.Devices.Levels.IsTesting || capture.Setup.Levels.IsTesting;
                if (closingConfirmed || (!confirming && !capture.HasOpenRecording && !capture.Busy && capture.Quick.CanHide &&
                    !checkEdits && !checkNotes && !stopSetup))
                    return;

                args.Cancel = true;
                if (confirming || page.ViewModel.Switching || (capture.Busy && !capture.Dictating))
                    return;

                confirming = true;
                var review = false;
                page.FloatingMenu.BeginClose();
                try
                {
                    if (capture.Dictating)
                        await capture.StopDictationAsync();
                    await capture.Quick.PendingCopy;
                    if (capture.Quick.Uncopied && !await page.FloatingMenu.ConfirmDiscardAsync())
                    {
                        review = true;
                        return;
                    }
                    if (stopSetup)
                    {
                        await wizard.StopAsync();
                        await capture.Setup.Levels.StopAsync();
                    }
                    var activeFolder = capture.HasOpenRecording ? capture.Folder : null;
                    if (activeFolder is not null && !await page.DisplayAlertAsync("Opname stoppen?", "Stop de opname voordat je TranscrAI sluit.",
                            "Stoppen en sluiten", "Doorgaan"))
                        return;

                    if (checkEdits && !await page.ViewModel.Detail.TryLeaveAsync())
                        return;
                    if (activeFolder is not null && capture.HasOpenRecording && capture.Folder == activeFolder)
                        await capture.StopForCloseAsync();
                    // Final transcription can take a while. Include notes typed
                    // while waiting for it and keep the editor open on write errors.
                    closingConfirmed = await page.ViewModel.FlushNotesAsync() && !capture.HasOpenRecording && !capture.Busy;
                    if (closingConfirmed)
                        native.Close();
                }
                finally
                {
                    confirming = false;
                    if (!closingConfirmed)
                        page.FloatingMenu.CancelClose(review);
                }
            };
        };
#endif
        return window;
    }
}
