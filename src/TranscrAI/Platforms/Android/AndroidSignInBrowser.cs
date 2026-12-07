using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Browser.CustomTabs;

namespace TranscrAI.Services;

internal sealed class AndroidSignInBrowser(Context context, AndroidSignInBrowser.Connection connection) : IDisposable
{
    private const string LoopbackPermission = "android.permission.USE_LOOPBACK_INTERFACE";
    private bool _bound;

    internal static async Task<AndroidSignInBrowser?> TryOpenAsync(Uri address, CancellationToken token)
    {
        var activity = Platform.CurrentActivity;
        var context = Platform.AppContext;
        using var url = Android.Net.Uri.Parse(address.AbsoluteUri);
        if (activity is null || url is null)
            return null;

        var package = FindPackage(context, url, out var canUseDefaultBrowser);
        if (package is null)
        {
            if (!canUseDefaultBrowser)
                throw new InvalidOperationException("ChatGPT-aanmelding vereist een browser die verbinding met 127.0.0.1 toestaat.");
            return null;
        }

        var browser = new AndroidSignInBrowser(context, new Connection());
        var launched = false;
        try
        {
            using var session = await browser.TryCreateSessionAsync(package, token);

            token.ThrowIfCancellationRequested();
            using var builder = session is null ? new CustomTabsIntent.Builder() : new CustomTabsIntent.Builder(session);
            using var tab = builder.Build();
            var intent = tab?.Intent ?? throw new InvalidOperationException("Het ChatGPT-aanmeldtabblad kon niet worden geopend.");

            // A Custom Tab can launch without a session. Still send it to the browser that supports Custom Tabs.
            intent.SetPackage(package);
            // Chromium binds to this service while the tab is visible and raises the app's process priority.
            using var keepAlive = new Intent(context, typeof(AndroidSignInKeepAliveService));
            intent.PutExtra("android.support.customtabs.extra.KEEP_ALIVE", keepAlive);
            AndroidSignInKeepAliveService.SignInPending = true;
            tab.LaunchUrl(activity, url);
            launched = true;
            return browser;
        }
        catch (Exception ex) when (ex is ActivityNotFoundException or Java.Lang.SecurityException)
        {
            if (!canUseDefaultBrowser)
                throw new InvalidOperationException("Het ChatGPT-aanmeldtabblad kon niet worden geopend.", ex);
            return null;
        }
        finally
        {
            if (!launched)
                browser.Dispose();
        }
    }

    private static string? FindPackage(Context context, Android.Net.Uri address, out bool canUseDefaultBrowser)
    {
        canUseDefaultBrowser = true;
        var packageManager = context.PackageManager;
        if (packageManager is null)
            return null;

        using var browserIntent = new Intent(Intent.ActionView, address).AddCategory(Intent.CategoryBrowsable);
        using var defaultBrowser = ResolveBrowserActivity(packageManager, browserIntent);
        var preferredPackage = defaultBrowser?.ActivityInfo?.PackageName;
        var needsLoopbackPermission = HasLoopbackPermissionRequirement(packageManager);
        canUseDefaultBrowser = CanUseLoopback(preferredPackage);

        // Android can restrict an unqualified HTTPS intent to the default browser's activities.
        using var serviceIntent = new Intent(CustomTabsService.ActionCustomTabsConnection);
        var services = OperatingSystem.IsAndroidVersionAtLeast(33)
            ? packageManager.QueryIntentServices(serviceIntent, PackageManager.ResolveInfoFlags.Of(0))
            : packageManager.QueryIntentServices(serviceIntent, 0);
        var packages = services.Select(service => service.ServiceInfo?.PackageName).OfType<string>()
            .Distinct().OrderByDescending(package => package == preferredPackage);
        foreach (var package in packages)
        {
            if (!CanUseLoopback(package))
                continue;

            browserIntent.SetPackage(package);
            using var browser = ResolveBrowserActivity(packageManager, browserIntent);
            if (browser?.ActivityInfo?.Exported == true)
                return package;
        }

        return null;

        bool CanUseLoopback(string? browserPackage) => !needsLoopbackPermission ||
            (browserPackage is not null && packageManager.CheckPermission(LoopbackPermission, browserPackage) == Permission.Granted);
    }

    private static bool HasLoopbackPermissionRequirement(PackageManager packageManager)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(37))
            return false;

        try
        {
            using var permission = packageManager.GetPermissionInfo(LoopbackPermission, 0);
            return permission is not null;
        }
        catch (PackageManager.NameNotFoundException)
        {
            return false;
        }
    }

    private static ResolveInfo? ResolveBrowserActivity(PackageManager packageManager, Intent browserIntent) =>
        OperatingSystem.IsAndroidVersionAtLeast(33)
            ? packageManager.ResolveActivity(browserIntent, PackageManager.ResolveInfoFlags.Of((long)PackageInfoFlags.MatchDefaultOnly))
            : packageManager.ResolveActivity(browserIntent, PackageInfoFlags.MatchDefaultOnly);

    private async Task<CustomTabsSession?> TryCreateSessionAsync(string package, CancellationToken token)
    {
        try
        {
            _bound = CustomTabsClient.BindCustomTabsService(context, package, connection);
            if (!_bound)
                return null;

            var client = await connection.Client.Task.WaitAsync(TimeSpan.FromSeconds(3), token);
            client?.Warmup(0);
            return client?.NewSession((CustomTabsCallback?)null);
        }
        catch (Exception ex) when (ex is TimeoutException or Java.Lang.SecurityException)
        {
            return null;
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
