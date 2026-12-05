using TranscrAI.Services;

namespace TranscrAI;

public partial class App : Application
{
    private readonly ThemePreferences _theme;
    private readonly IServiceProvider _services;

    public App(ThemePreferences theme, IServiceProvider services)
    {
        InitializeComponent();
        _theme = theme;
        _services = services;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        UserAppTheme = _theme.SavedTheme;
        return new Window(_services.GetRequiredService<MainPage>())
        {
            Title = "TranscrAI",
            Width = 1280,
            Height = 880,
            MinimumWidth = 860,
            MinimumHeight = 600
        };
    }
}
