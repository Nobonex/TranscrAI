using Whisper.net;

namespace TranscrAI.Services;

internal abstract class LocalSpeechEngine : IDisposable
{
    protected static int Threads => Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    public static LocalSpeechEngine Load(SpeechModelOption option, string folder) =>
        option == SpeechModelCatalog.Parakeet ? new ParakeetEngine(folder) : new WhisperEngine(option, folder);

    public static void CheckRuntime(SpeechModelOption option)
    {
        if (option == SpeechModelCatalog.Parakeet)
        {
            ParakeetRecognizer.CheckRuntime();
            return;
        }

        try { _ = WhisperFactory.GetRuntimeInfo(); }
        catch (Exception ex)
        {
            // Whisper.net also throws a plain Exception when its native loader fails.
            throw new InvalidOperationException("De lokale Whisper-engine is niet beschikbaar op dit apparaat.", ex);
        }
    }

    public abstract Task RecognizeAsync(float[] samples, int length, string language,
        Action<TimeSpan, string> publish, CancellationToken token);

    public abstract void Dispose();

    private sealed class WhisperEngine : LocalSpeechEngine
    {
        private readonly WhisperFactory _factory;
        private readonly bool _useShortContext;

        public WhisperEngine(SpeechModelOption option, string folder)
        {
            _useShortContext = OperatingSystem.IsAndroid() || option == SpeechModelCatalog.Large;
            _factory = WhisperFactory.FromPath(Path.Combine(folder, option.Files[0].Name));
            try { _ = _factory.CreateBuilder(); }
            catch (WhisperModelLoadException ex)
            {
                _factory.Dispose();
                throw new InvalidOperationException($"{option.Name} kon niet worden geladen.", ex);
            }
        }

        public override async Task RecognizeAsync(float[] samples, int length, string language,
            Action<TimeSpan, string> publish, CancellationToken token)
        {
            var builder = _factory.CreateBuilder().WithLanguage(language).WithThreads(Threads);
            // The input is at most seven seconds. Keep ten seconds of encoder context
            // on mobile and for large-v3, where encoding the full 30s is expensive.
            if (_useShortContext)
                builder.WithAudioContextSize(512);

            try
            {
                using var processor = builder.Build();
                await foreach (var segment in processor.ProcessAsync(samples.AsMemory(0, length), token))
                    publish(segment.Start, segment.Text);
            }
            catch (WhisperProcessingException ex)
            {
                throw new InvalidOperationException("Whisper kon dit audiofragment niet transcriberen.", ex);
            }
        }

        public override void Dispose() => _factory.Dispose();
    }

    private sealed class ParakeetEngine : LocalSpeechEngine
    {
        private readonly ParakeetRecognizer _recognizer;

        public ParakeetEngine(string folder)
        {
            _recognizer = ParakeetRecognizer.Load(folder, Threads);
        }

        public override Task RecognizeAsync(float[] samples, int length, string language,
            Action<TimeSpan, string> publish, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using var stream = _recognizer.CreateStream();
            // Parakeet transcribes the spoken language directly. The selected language
            // is still kept in the session for editing and document defaults.
            stream.AcceptWaveform(LocalTranscription.SampleRate, PrepareWaveform(samples, length));
            _recognizer.Decode(stream);
            token.ThrowIfCancellationRequested();
            var result = stream.Result;
            var seconds = result.Timestamps is { Length: > 0 } times && float.IsFinite(times[0])
                ? Math.Clamp(times[0], 0, (float)length / LocalTranscription.SampleRate) : 0;
            publish(TimeSpan.FromSeconds(seconds), result.Text);
            return Task.CompletedTask;
        }

        private static float[] PrepareWaveform(float[] samples, int length)
        {
            var waveform = length == samples.Length ? samples : samples[..length];
            var peak = 0f;
            foreach (var sample in waveform)
                peak = Math.Max(peak, Math.Abs(sample));

            // The Parakeet frontend loses accuracy on very quiet inputs.
            const float targetPeak = .2f;
            if (peak is > 0 and < targetPeak)
            {
                if (waveform == samples)
                    waveform = (float[])samples.Clone();
                var gain = Math.Min(targetPeak / peak, 8);
                for (var index = 0; index < waveform.Length; index++)
                    waveform[index] *= gain;
            }
            return waveform;
        }

        public override void Dispose() => _recognizer.Dispose();
    }
}
