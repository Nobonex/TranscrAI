using System.Diagnostics;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed partial class AudioLevelTest(IAudioCapture capture) : ObservableObject
{
    private CancellationTokenSource? _stop;
    private Task _test = Task.CompletedTask;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionLabel))]
    public partial bool IsTesting { get; private set; }

    public string ActionLabel => IsTesting ? "Test stoppen" : "Geluid testen";

    [ObservableProperty]
    public partial double Microphone { get; private set; }

    [ObservableProperty]
    public partial double Output { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; private set; }
    public bool HasStatus => !string.IsNullOrEmpty(Status);

    internal void Clear()
    {
        if (!IsTesting)
            Status = null;
    }

    internal Task ToggleAsync(RecordingSource[] sources)
    {
        if (IsTesting)
            return StopAsync();
        if (sources.Length == 0)
            return Task.CompletedTask;
        return _test = MeasureAsync(sources);
    }

    internal Task StopAsync()
    {
        _stop?.Cancel();
        return _test;
    }

    private async Task MeasureAsync(RecordingSource[] sources)
    {
        using var stop = _stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        IsTesting = true;
        Status = "Apparaten openen…";
        try
        {
            // A null folder opens the WASAPI clients without creating a session or WAV files.
            using var interval = await capture.StartAsync(sources, null, 0, Stopwatch.GetTimestamp());
            var signal = new bool[sources.Length];
            CaptureResult result;
            try
            {
                if (await interval.Started.WaitAsync(stop.Token))
                {
                    Status = "Niveaus meten…";
                    while (!interval.Completion.IsCompleted && !stop.IsCancellationRequested)
                    {
                        for (var i = 0; i < sources.Length; i++)
                        {
                            var level = interval.GetLevel(i);
                            signal[i] |= level > 0.001;
                            if (sources[i].IsSystemAudio)
                                Output = level;
                            else
                                Microphone = level;
                        }
                        await Task.Delay(80, stop.Token);
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally { result = await interval.StopAsync(); }

            var silent = sources.Where((_, i) => !signal[i]).Select(source => source.Label.ToLowerInvariant());
            Status = result.Error is not null ? $"{result.Error} Controleer de apparaten en probeer opnieuw."
                : signal.All(value => value) ? "Geluid gedetecteerd."
                : $"Geen signaal: {string.Join(" en ", silent)}. Controleer het volume of kies een ander apparaat.";
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or
            IOException or ArgumentException or NotSupportedException)
        {
            Status = "Geluidstest mislukt. Controleer de toegang tot de gekozen apparaten.";
        }
        finally
        {
            _stop = null;
            Microphone = Output = 0;
            IsTesting = false;
        }
    }
}
