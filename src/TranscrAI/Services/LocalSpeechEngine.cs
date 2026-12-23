using Whisper.net;

namespace TranscrAI.Services;

internal abstract class LocalSpeechEngine : IDisposable
{
    protected static int Threads => Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    public static LocalSpeechEngine Load(SpeechModelOption option, string folder, CancellationToken token)
    {
#if WINDOWS || ANDROID
        if (option == SpeechModelCatalog.Voxtral)
            return new VoxtralEngine(Path.Combine(folder, option.Files[0].Name), token);
#endif
        return option.IsParakeet ? new ParakeetEngine(folder) : new WhisperEngine(option, folder);
    }

    public static void CheckRuntime(SpeechModelOption option)
    {
#if WINDOWS || ANDROID
        if (option == SpeechModelCatalog.Voxtral)
        {
            VoxtralEngine.CheckRuntime();
            return;
        }
#endif
        if (option.IsParakeet)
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

    public abstract Task RecognizeAsync(ReadOnlyMemory<float> samples, string language, Vocabulary vocabulary,
        Action<TimeSpan, TimeSpan, string> publish, CancellationToken token, long trackId = 0,
        bool conversation = false);

    public virtual string FinishTrack(long trackId, CancellationToken token) => "";

    public abstract void Dispose();

    private sealed class WhisperEngine : LocalSpeechEngine
    {
        private readonly WhisperFactory _factory;
        private readonly bool _useShortContext;

        public WhisperEngine(SpeechModelOption option, string folder)
        {
            _useShortContext = OperatingSystem.IsAndroid() || option == SpeechModelCatalog.Large ||
                option == SpeechModelCatalog.Turbo || option == SpeechModelCatalog.Medium;
            _factory = WhisperFactory.FromPath(Path.Combine(folder, option.Files[0].Name));
            try { _ = _factory.CreateBuilder(); }
            catch (WhisperModelLoadException ex)
            {
                _factory.Dispose();
                throw new InvalidOperationException($"{option.Name} kon niet worden geladen.", ex);
            }
        }

        public override async Task RecognizeAsync(ReadOnlyMemory<float> samples, string language, Vocabulary vocabulary,
            Action<TimeSpan, TimeSpan, string> publish, CancellationToken token, long trackId = 0,
            bool conversation = false)
        {
            if (language is not ("nl" or "en" or "auto"))
                throw new InvalidOperationException("Kies een geldige transcriptietaal.");
            List<(TimeSpan Start, TimeSpan End, string Text)> segments;
            try
            {
                segments = await DecodeAsync(samples, language, retry: false, token, vocabulary.WhisperPrompt);
                // Short, quiet input can make Whisper repeat the hints as speech.
                if (vocabulary.WhisperPrompt is not null &&
                    vocabulary.LooksLikeEcho(string.Join(" ", segments.Select(s => s.Text.Trim()))))
                    segments = await DecodeAsync(samples, language, retry: false, token);
            }
            catch (WhisperProcessingException ex)
            {
                throw new InvalidOperationException("Whisper kon dit audiofragment niet transcriberen.", ex);
            }
            if (!conversation && language == "nl" && segments.Any(s => DutchTranscript.LooksEnglish(s.Text)))
            {
                var original = string.Join(" ", segments.Select(s => s.Text));
                // Retry only suspicious windows. Full encoder context and beam search are
                // deliberately more expensive, especially on Android.
                try
                {
                    var retry = await DecodeAsync(samples, language, retry: true, token);
                    if (DutchTranscript.PreferRetry(original, string.Join(" ", retry.Select(s => s.Text))))
                        segments = retry;
                }
                catch (WhisperProcessingException) { /* Keep the first pass for manual review. */ }
            }
            foreach (var segment in segments)
                publish(segment.Start, segment.End, segment.Text);
        }

        private async Task<List<(TimeSpan Start, TimeSpan End, string Text)>> DecodeAsync(
            ReadOnlyMemory<float> samples, string language, bool retry, CancellationToken token, string? prompt = null)
        {
            // Independent windows can belong to different sources or even different recordings.
            var builder = _factory.CreateBuilder().WithNoContext().WithThreads(Threads);
            if (language == "auto")
                builder.WithLanguageDetection();
            else
                builder.WithLanguage(language);
            if (prompt is not null)
                builder.WithPrompt(prompt);
            if (retry)
            {
                builder.WithPrompt("Nederlandstalig gesprek.").WithTemperature(0).WithTemperatureInc(0);
                builder.WithBeamSearchSamplingStrategy(strategy => strategy.WithBeamSize(4));
            }
            // 512 encoder positions cover only 10.24 seconds. Leave headroom for
            // the end of a word and use Whisper's full context for longer passages.
            else if (_useShortContext && samples.Length <= 6 * LocalTranscription.SampleRate)
                builder.WithAudioContextSize(512);

            var result = new List<(TimeSpan, TimeSpan, string)>();
            using var processor = builder.Build();
            await foreach (var segment in processor.ProcessAsync(samples, token))
                result.Add((segment.Start, segment.End, segment.Text));
            return result;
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

        public override Task RecognizeAsync(ReadOnlyMemory<float> samples, string language, Vocabulary vocabulary,
            Action<TimeSpan, TimeSpan, string> publish, CancellationToken token, long trackId = 0,
            bool conversation = false)
        {
            token.ThrowIfCancellationRequested();
            if (language != "auto")
                throw new InvalidOperationException("Kies Whisper voor een vaste transcriptietaal.");
            using var stream = _recognizer.CreateStream();
            stream.AcceptWaveform(LocalTranscription.SampleRate, PrepareWaveform(samples.Span));
            _recognizer.Decode(stream);
            token.ThrowIfCancellationRequested();
            var result = stream.Result;
            var duration = TimeSpan.FromSeconds((double)samples.Length / LocalTranscription.SampleRate);
            ParakeetPassages.Publish(result.Text, result.Tokens, result.Timestamps, duration, publish, conversation);
            return Task.CompletedTask;
        }

        private static float[] PrepareWaveform(ReadOnlySpan<float> samples)
        {
            var waveform = samples.ToArray();
            var peak = 0f;
            foreach (var sample in waveform)
                peak = Math.Max(peak, Math.Abs(sample));

            // The Parakeet frontend loses accuracy on very quiet inputs.
            const float targetPeak = .2f;
            if (peak is > 0 and < targetPeak)
            {
                var gain = Math.Min(targetPeak / peak, 8);
                for (var index = 0; index < waveform.Length; index++)
                    waveform[index] *= gain;
            }
            return waveform;
        }

        public override void Dispose() => _recognizer.Dispose();
    }
}
