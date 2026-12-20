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
#if ANDROID
        Resources.Add(new Style(typeof(Button)) { BasedOn = (Style)Resources["SecondaryButton"] });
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
            _ = page.ViewModel.Updates.CheckWhenActiveAsync();
            await page.ViewModel.Capture.Setup.RefreshRecordingAccessAsync();
        };
        window.Stopped += (_, _) => page.ViewModel.Detail.ClosePlayback();
        window.Destroying += (_, _) => page.Detach();
#else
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
            page.ViewModel.Teams.Stop();
            page.ViewModel.Chat.Reset();
            page.ViewModel.Updates.OnClosing();
        };
        window.Stopped += async (_, _) =>
        {
            await page.ViewModel.Capture.Setup.Levels.StopAsync();
            await page.ViewModel.Wizard.Devices.Levels.StopAsync();
        };
        // AppWindow lets us defer closing until the active WAV headers are finalized.
        window.Created += (_, _) =>
        {
            _ = page.ViewModel.Updates.CheckCommand.ExecuteAsync(null);
            if (window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native)
                return;

            var closingConfirmed = false;
            var confirming = false;
            native.AppWindow.Closing += async (_, args) =>
            {
                var capture = page.ViewModel.Capture;
                var checkEdits = page.ViewModel.ShowsDetail && page.ViewModel.Detail.RequiresLeaveCheck;
                var wizard = page.ViewModel.Wizard;
                var stopSetup = wizard.Busy || wizard.Devices.Levels.IsTesting || capture.Setup.Levels.IsTesting;
                if (closingConfirmed || (!capture.HasOpenRecording && !capture.Busy && !checkEdits && !stopSetup))
                    return;

                args.Cancel = true;
                if (confirming || capture.Busy)
                    return;

                confirming = true;
                try
                {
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
                    closingConfirmed = !capture.HasOpenRecording && !capture.Busy;
                    if (closingConfirmed)
                        native.Close();
                }
                finally
                {
                    confirming = false;
                }
            };
        };
#endif
        return window;
    }
}
