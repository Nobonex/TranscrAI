using Android.App;
using Android.Content;
using Android.Content.PM;

namespace TranscrAI;

[Activity(Theme = "@style/Maui.MainTheme.NoActionBar", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
        ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.KeyboardHidden)]
public sealed class MainActivity : MauiAppCompatActivity
{
    private const int RequestCode = 701;
    private TaskCompletionSource<Intent?>? _result;

    internal async Task<Intent?> RequestAsync(Intent intent)
    {
        if (_result is not null)
            throw new InvalidOperationException("Rond eerst de geopende Android-keuze af.");
        var result = new TaskCompletionSource<Intent?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _result = result;
        try
        {
#pragma warning disable CS0618 // The Activity result is delivered below; neither request survives process death.
            StartActivityForResult(intent, RequestCode);
#pragma warning restore CS0618
            return await result.Task;
        }
        finally
        {
            _result = null;
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == RequestCode)
            _result?.TrySetResult(resultCode == Result.Ok ? data : null);
    }

    protected override void OnDestroy()
    {
        _result?.TrySetResult(null);
        base.OnDestroy();
    }
}
