using Android.App;
using Android.App.Job;
using Android.Content;
using TranscrAI.Services;
using TranscrAI.ViewModels;

namespace TranscrAI;

[Service(Permission = "android.permission.BIND_JOB_SERVICE", Exported = true)]
public sealed class TransferJob : JobService
{
    private const int Id = 45731;
    private CancellationTokenSource? _active;

    private static JobScheduler Scheduler =>
        (JobScheduler)Platform.AppContext.GetSystemService(Context.JobSchedulerService)!;

    internal static void Cancel()
    {
        try { Scheduler.Cancel(Id); }
        catch (Java.Lang.Exception) { /* A late job will find the empty queue. */ }
    }

    internal static void Schedule()
    {
        var context = Platform.AppContext;
        var scheduler = Scheduler;
        if (scheduler.GetPendingJob(Id) is not null)
            return;
        using var component = new ComponentName(context, Java.Lang.Class.FromType(typeof(TransferJob)));
        // A LAN without Internet must also qualify.
        using var network = TransferNetwork.Request();
        using var job = new JobInfo.Builder(Id, component)
            .SetRequiredNetwork(network)!.SetMinimumLatency(60_000)!
            .SetPersisted(true)!.SetBackoffCriteria(60_000, BackoffPolicy.Exponential)!.Build()!;
        scheduler.Schedule(job);
    }

    public override bool OnStartJob(JobParameters? parameters)
    {
        _active = new();
        _ = RunAsync(parameters!, _active);
        return true;
    }

    private async Task RunAsync(JobParameters parameters, CancellationTokenSource cancellation)
    {
        await Task.Yield();
        var retry = true;
        try
        {
            var transfer = IPlatformApplication.Current!.Services.GetRequiredService<PhoneTransferViewModel>();
            retry = await transfer.DeliverAsync(cancellation.Token);
        }
        finally
        {
            if (_active == cancellation)
            {
                _active = null;
                JobFinished(parameters, retry);
            }
            cancellation.Dispose();
        }
    }

    public override bool OnStopJob(JobParameters? parameters)
    {
        _active?.Cancel();
        _active = null;
        return true;
    }
}
