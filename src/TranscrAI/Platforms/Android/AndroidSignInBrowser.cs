using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Browser.CustomTabs;

namespace TranscrAI.Services;

internal sealed class AndroidSignInBrowser(Context context, AndroidSignInBrowser.Connection connection) : IDisposable
{
    private bool _bound;

    internal static async Task<AndroidSignInBrowser?> TryOpenAsync(Uri address, CancellationToken token)
    {
        var activity = Platform.CurrentActivity;
        var context = Platform.AppContext;
        if (activity is null || CustomTabsClient.GetPackageName(context, null) is not { } package)
            return null;

        var connection = new Connection();
        var browser = new AndroidSignInBrowser(context, connection);
        var launched = false;
        try
        {
            browser._bound = CustomTabsClient.BindCustomTabsService(context, package, connection);
            if (!browser._bound)
                return null;

            var client = await connection.Client.Task.WaitAsync(TimeSpan.FromSeconds(3), token);
            client?.Warmup(0);
            using var session = client?.NewSession((CustomTabsCallback?)null);
            if (session is null)
                return null;

            token.ThrowIfCancellationRequested();
            using var builder = new CustomTabsIntent.Builder(session);
            using var tab = builder.Build();
            if (tab?.Intent is not { } intent)
                return null;

            // Chromium binds to this service while the tab is visible and raises the app's process priority.
            using var keepAlive = new Intent(context, typeof(AndroidSignInKeepAliveService));
            intent.PutExtra("android.support.customtabs.extra.KEEP_ALIVE", keepAlive);
            AndroidSignInKeepAliveService.SignInPending = true;
            using var url = Android.Net.Uri.Parse(address.AbsoluteUri);
            tab.LaunchUrl(activity, url!);
            launched = true;
            return browser;
        }
        catch (Exception ex) when (ex is TimeoutException or ActivityNotFoundException or Java.Lang.SecurityException)
        {
            return null;
        }
        finally
        {
            if (!launched)
                browser.Dispose();
        }
    }

    public void Dispose()
    {
        AndroidSignInKeepAliveService.SignInPending = false;
        if (_bound)
            context.UnbindService(connection);
        connection.Dispose();
    }

    internal sealed class Connection : CustomTabsServiceConnection
    {
        internal TaskCompletionSource<CustomTabsClient?> Client { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void OnCustomTabsServiceConnected(ComponentName? name, CustomTabsClient? client) => Client.TrySetResult(client);

        public override void OnServiceDisconnected(ComponentName? name) => Client.TrySetResult(null);
    }
}

[Service(Exported = true)]
public sealed class AndroidSignInKeepAliveService : Service
{
    internal static bool SignInPending { get; set; }

    public override IBinder? OnBind(Intent? intent) => SignInPending ? new Binder() : null;
}
