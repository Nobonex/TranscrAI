using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media.Projection;
using Android.OS;

namespace TranscrAI;

[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeMicrophone | ForegroundService.TypeMediaProjection)]
public sealed class RecordingService : Service
{
    private const string Channel = "recording";
    private static TaskCompletionSource<RecordingService>? _pending;
    private ProjectionCallback? _callback;
    private MediaProjection? _projection;
    private int _stopped;

    internal bool IsStopped => Volatile.Read(ref _stopped) != 0;
    internal bool IncludesMicrophone { get; private set; }
    internal MediaProjection? Projection => _projection;

    internal static async Task<RecordingService> StartAsync(bool microphone, Intent? consent)
    {
        var context = Platform.AppContext;
        using var request = new Intent(context, typeof(RecordingService));
        request.PutExtra("microphone", microphone);
        request.PutExtra("projection", consent);
        var started = new TaskCompletionSource<RecordingService>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _pending, started, null) is not null)
            throw new InvalidOperationException("Er wordt al een opname gestart.");
        try
        {
            context.StartForegroundService(request);
            return await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or TimeoutException)
        {
            context.StopService(request);
            throw new InvalidOperationException("Android kon de opname niet starten. Open TranscrAI en probeer opnieuw.", ex);
        }
        finally
        {
            Interlocked.CompareExchange(ref _pending, null, started);
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent is null || _pending is not { Task.IsCompleted: false } pending)
        {
            StopSelf(startId);
            return StartCommandResult.NotSticky;
        }

        try
        {
            ReleaseProjection();
            Interlocked.Exchange(ref _stopped, 0);
            IncludesMicrophone = intent.GetBooleanExtra("microphone", false);
            using var consent = ReadConsent(intent);
            var type = IncludesMicrophone && OperatingSystem.IsAndroidVersionAtLeast(30) ? ForegroundService.TypeMicrophone : 0;
            if (consent is not null)
                type |= ForegroundService.TypeMediaProjection;
            using var manager = (NotificationManager)GetSystemService(NotificationService)!;
            using var channel = new NotificationChannel(Channel, "Opname", NotificationImportance.Low);
            manager.CreateNotificationChannel(channel);
            using var launch = new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.SingleTop);
            using var target = PendingIntent.GetActivity(this, 0, launch, PendingIntentFlags.Immutable);
            using var builder = new Notification.Builder(this, Channel);
            using var notification = builder.SetContentTitle("TranscrAI · opnamesessie")
                .SetContentText("Tik om de opname te openen.")
                .SetSmallIcon(global::Android.Resource.Drawable.IcButtonSpeakNow)
                .SetContentIntent(target).SetOngoing(true).Build();
            StartForeground(1, notification, type);

            if (consent is not null)
            {
                using var projections = (MediaProjectionManager)GetSystemService(MediaProjectionService)!;
                _projection = projections.GetMediaProjection((int)Result.Ok, consent)
                    ?? throw new InvalidOperationException("Android heeft geen toegang tot app-audio gegeven.");
                _callback = new ProjectionCallback(this);
                using var handler = new Handler(Looper.MainLooper!);
                _projection.RegisterCallback(_callback, handler);
            }
            if (!pending.TrySetResult(this))
                StopSelf();
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or InvalidOperationException)
        {
            pending.TrySetException(new InvalidOperationException("De audiotoegang is niet beschikbaar. Controleer de Android-toestemming.", ex));
            StopSelf();
        }
        return StartCommandResult.NotSticky;
    }

    private static Intent? ReadConsent(Intent request)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            return request.GetParcelableExtra("projection", Java.Lang.Class.FromType(typeof(Intent))) as Intent;
        return request.GetParcelableExtra("projection") as Intent;
    }

    internal void Close()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
            StopSelf();
    }

    public override void OnDestroy()
    {
        Interlocked.Exchange(ref _stopped, 1);
        ReleaseProjection();
        base.OnDestroy();
    }

    private void ReleaseProjection()
    {
        var projection = _projection;
        var callback = _callback;
        _projection = null;
        _callback = null;
        if (projection is null || callback is null)
            return;

        // Android may already have queued OnStop. Leave its Java peer valid until dispatch.
        callback.Detach();
        projection.UnregisterCallback(callback);
        projection.Stop();
        projection.Dispose();
    }

    private sealed class ProjectionCallback(RecordingService service) : MediaProjection.Callback
    {
        private RecordingService? _service = service;
        public void Detach() => _service = null;
        public override void OnStop() => _service?.Close();
    }
}
