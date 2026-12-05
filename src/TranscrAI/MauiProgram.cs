using TranscrAI.Services;
using TranscrAI.ViewModels;

namespace TranscrAI;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>().ConfigureFonts(fonts =>
        {
            fonts.AddFont("OpenSans-Regular.ttf", "OpenSans");
            fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            fonts.AddFont("Caladea-Regular.ttf", "Caladea");
            fonts.AddFont("Caladea-Bold.ttf", "CaladeaBold");
        });

        builder.Services.AddSingleton(Preferences.Default);
        builder.Services.AddSingleton<ThemePreferences>();
        builder.Services.AddSingleton<WindowsAudioDevices>();
        builder.Services.AddSingleton<WindowsAudioCapture>();
        builder.Services.AddSingleton<LocalRecordings>();
        builder.Services.AddTransient<SessionsViewModel>();
        builder.Services.AddTransient<RecordingSetupViewModel>();
        builder.Services.AddTransient<RecordingCaptureViewModel>();
        builder.Services.AddTransient<WorkspaceViewModel>();
        builder.Services.AddTransient<MainPage>();

        return builder.Build();
    }
}
