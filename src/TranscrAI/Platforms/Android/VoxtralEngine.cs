namespace TranscrAI.Services;

// The APK contains a self-contained CPU library for each supported ABI.
internal sealed class VoxtralEngine : LocalSpeechEngine
{
    private readonly VoxtralRuntime _runtime;

    internal static void CheckRuntime() => VoxtralRuntime.CheckRuntime();

    internal VoxtralEngine(string model, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        _runtime = new VoxtralRuntime(model);
    }

    public override Task RecognizeAsync(ReadOnlyMemory<float> samples, string language, Vocabulary vocabulary,
        Action<TimeSpan, TimeSpan, string> publish, CancellationToken token, long trackId = 0,
        bool conversation = false)
    {
        token.ThrowIfCancellationRequested();
        if (language != "auto")
            throw new InvalidOperationException("Voxtral herkent de taal automatisch.");
        var text = _runtime.Process(trackId, samples.Span);
        token.ThrowIfCancellationRequested();
        publish(TimeSpan.Zero, TimeSpan.FromSeconds((double)samples.Length / SpeechWindow.SampleRate), text);
        return Task.CompletedTask;
    }

    public override string FinishTrack(long trackId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return _runtime.Process(trackId, default);
    }

    public override void Dispose() => _runtime.Dispose();
}
