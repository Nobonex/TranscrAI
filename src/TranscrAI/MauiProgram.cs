using Microsoft.Maui.LifecycleEvents;
using TranscrAI.Services;
using TranscrAI.ViewModels;
#if ANDROID
using ZXing.Net.Maui.Controls;
#endif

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
#if ANDROID
        builder.UseBarcodeReader();
        builder.Services.AddSingleton<PhoneTransferViewModel>();
        builder.Services.AddSingleton<IAudioDevices, AndroidAudioDevices>();
        builder.Services.AddSingleton<IAudioCapture, AndroidAudioCapture>();
        // The foreground service outlives a recreated activity. Its controls and
        // the updater must keep observing the same recording across windows.
        builder.Services.AddSingleton<RecordingCaptureViewModel>();
        builder.Services.AddSingleton(services => new AndroidUpdateViewModel(
            services.GetRequiredService<HttpClient>(), services.GetRequiredService<RecordingCaptureViewModel>()));
#else
        var tray = new WinUI.SystemTray();
        builder.Services.AddSingleton(tray);
        builder.ConfigureLifecycleEvents(events => events.AddWindows(windows =>
            windows.OnPlatformMessage(tray.OnPlatformMessage)));
        builder.Services.AddSingleton(_ => new PersonalDictionary(Path.Combine(FileSystem.AppDataDirectory, "woordenboek.json")));
        builder.Services.AddSingleton<ModelsViewModel>();
        builder.Services.AddSingleton<WindowsAudioDevices>();
        builder.Services.AddSingleton<WindowsAudioCapture>();
        builder.Services.AddTransient<RecordingCaptureViewModel>();
        builder.Services.AddSingleton<IAudioDevices>(services => services.GetRequiredService<WindowsAudioDevices>());
        builder.Services.AddSingleton<IAudioCapture>(services => services.GetRequiredService<WindowsAudioCapture>());
#endif
        builder.Services.AddSingleton<LocalRecordings>();
        builder.Services.AddSingleton(new HttpClient());
        builder.Services.AddSingleton<LocalSpeechModel>();
        builder.Services.AddSingleton<LocalTranscription>();
        builder.Services.AddSingleton<TranscriptAnalysis>();
        builder.Services.AddTransient<SpeechModelViewModel>();
        builder.Services.AddSingleton(SecureStorage.Default);
        builder.Services.AddKeyedSingleton("OpenAI", (_, _) => new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false
        }));
        builder.Services.AddSingleton(services => new OpenAiConnections(
            services.GetRequiredKeyedService<HttpClient>("OpenAI"), services.GetRequiredService<ISecureStorage>(), Launcher.Default));
        builder.Services.AddSingleton(services => new DocumentWorkflow(
            services.GetRequiredKeyedService<HttpClient>("OpenAI"), services.GetRequiredService<OpenAiConnections>()));
        builder.Services.AddSingleton<DocumentExport>();
        builder.Services.AddTransient<OpenAiSettingsViewModel>();
        builder.Services.AddTransient<DocumentViewModel>();
        builder.Services.AddTransient<SessionDetailViewModel>();
        builder.Services.AddTransient<SessionsViewModel>();
        builder.Services.AddTransient<RecordingSetupViewModel>();
        builder.Services.AddTransient<WorkspaceViewModel>();
        builder.Services.AddTransient<MainPage>();

        return builder.Build();
    }
}
