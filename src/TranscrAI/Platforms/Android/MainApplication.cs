using Android.App;
using Android.Content.Res;
using Android.Runtime;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;

namespace TranscrAI;

[Application]
public sealed class MainApplication(nint handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp()
    {
        // Android keeps the initial theme's radio glyph when the app theme changes.
        // Refresh both states with the theme-bound title, including on first display.
        RadioButtonHandler.Mapper.AppendToMapping(nameof(RadioButton.TextColor), static (handler, _) =>
        {
            if (handler.PlatformView is not Android.Widget.RadioButton button || App.Current is not { } app)
                return;

            var dark = app.RequestedTheme == AppTheme.Dark;
            var accent = (Color)app.Resources[dark ? "DarkAccent" : "LightAccent"];
            var muted = (Color)app.Resources[dark ? "DarkMuted" : "LightMuted"];
            button.ButtonTintList = new ColorStateList([[Android.Resource.Attribute.StateChecked], []],
                [accent.ToPlatform().ToArgb(), muted.ToPlatform().ToArgb()]);
        });
        return MauiProgram.CreateMauiApp();
    }
}
