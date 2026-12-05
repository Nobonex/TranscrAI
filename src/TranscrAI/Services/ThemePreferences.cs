namespace TranscrAI.Services;

public sealed class ThemePreferences(IPreferences preferences)
{
    private const string Key = "appearance.theme";

    public AppTheme SavedTheme => preferences.Get(Key, "") switch
    {
        nameof(AppTheme.Light) => AppTheme.Light,
        nameof(AppTheme.Dark) => AppTheme.Dark,
        _ => AppTheme.Unspecified
    };

    public void Apply(AppTheme theme)
    {
        preferences.Set(Key, theme.ToString());
        Application.Current!.UserAppTheme = theme;
    }

    public void Toggle() =>
        Apply(Application.Current!.RequestedTheme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark);
}
