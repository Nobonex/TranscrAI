using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace TranscrAI.Services;

[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeShortService)]
public sealed class AndroidSignInForegroundService : Service
{
    private const string Channel = "chatgpt-sign-in";
    private static TaskCompletionSource<bool>? _pending;

    internal static async Task<IDisposable?> TryStartAsync(CancellationToken token)
    {
        var context = Platform.AppContext;
        using var request = new Intent(context, typeof(AndroidSignInForegroundService));
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _pending, started, null) is not null)
            return null;

        var requested = false;
        var active = false;
        try
        {
            token.ThrowIfCancellationRequested();
            requested = context.StartForegroundService(request) is not null;
            active = requested && await started.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            return active ? new Lease(context) : null;
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or TimeoutException)
        {
            return null;
        }
        finally
        {
            Interlocked.CompareExchange(ref _pending, null, started);
            if (requested && !active)
                context.StopService(request);
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (_pending is not { Task.IsCompleted: false } pending)
        {
            StopSelf(startId);
            return StartCommandResult.NotSticky;
        }

        try
        {
            using var manager = (NotificationManager)GetSystemService(NotificationService)!;
            using var channel = new NotificationChannel(Channel, "ChatGPT-aanmelding", NotificationImportance.Low);
            manager.CreateNotificationChannel(channel);
            using var launch = new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.SingleTop);
            using var target = PendingIntent.GetActivity(this, 1, launch, PendingIntentFlags.Immutable);
            using var builder = new Notification.Builder(this, Channel);
            using var notification = builder.SetContentTitle("TranscrAI wacht op ChatGPT")
                .SetContentText("Tik om terug te gaan naar TranscrAI.")
                .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
                .SetContentIntent(target).SetOngoing(true).Build();
            var serviceType = OperatingSystem.IsAndroidVersionAtLeast(34) ? ForegroundService.TypeShortService : ForegroundService.TypeNone;
            StartForeground(2, notification, serviceType);
            pending.TrySetResult(true);
        }
        catch (Java.Lang.Exception)
        {
            pending.TrySetResult(false);
            StopSelf(startId);
        }
        return StartCommandResult.NotSticky;
    }

    public override void OnTimeout(int startId) => StopSelf(startId);

    private sealed class Lease(Context context) : IDisposable
    {
        public void Dispose()
        {
            using var request = new Intent(context, typeof(AndroidSignInForegroundService));
            context.StopService(request);
        }
    }
}
