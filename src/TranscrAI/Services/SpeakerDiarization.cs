using NAudio.Wave;

namespace TranscrAI.Services;

internal static class SpeakerDiarization
{
    // Clustering is quadratic in the number of segments. Bound both that working set
    // and the PCM passed to the native engine, even for an hours-long meeting.
    internal const int MaxSeconds = 300;
    private const int Rate = SpeechWindow.SampleRate;

    private static readonly SpeechModelOption Segmentation = new("pyannote-3", "pyannote 3.0",
        "Spraaksegmentatie", "CNRS · MIT", "speakers-pyannote-3",
        "https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/resolve/9403a6902bb58e3d5ae8c7e77c3422de279db2e0/",
        new SpeechModelFile("model.onnx", 5_992_913,
            "220AD67CA923BEF2FA91F2390C786097BF305BCEB5E261D4AF67B38E938E1079"));

    private static readonly SpeechModelOption Embedding = new("wespeaker-resnet34-lm", "WeSpeaker ResNet34-LM",
        "Sprekers onderscheiden", "WeSpeaker · CC BY 4.0", "speakers-wespeaker",
        "https://huggingface.co/csukuangfj/speaker-embedding-models/resolve/7829dca2f727a909e19d85983779c16db91a8f98/",
        new SpeechModelFile("wespeaker_en_voxceleb_resnet34_LM.onnx", 26_530_589,
            "CE2C5DB3FB2C438F1D58DE35577C951BC27EA0D41EF74968DE4A480A1A59E39B"));

    internal static IReadOnlyList<SpeechModelOption> Models { get; } = Array.AsReadOnly(new[] { Segmentation, Embedding });

    // Times are relative to the beginning of this file. Match voices only if
    // a source actually spans more than one file or block.
    internal static IEnumerable<SpeakerTurn> AnalyzeTrack(string file, LocalSpeechModel model, CancellationToken token,
        SpeakerContinuity? continuity = null, bool multipleFiles = false)
    {
        token.ThrowIfCancellationRequested();
        using var reader = new WaveFileReader(file);
        var format = reader.WaveFormat;
        var bytesPerSecond = format.SampleRate * (long)format.BlockAlign;
        if (format.SampleRate <= 0 || format.BlockAlign <= 0 || bytesPerSecond > 16 * 1024 * 1024)
            throw new InvalidDataException("Ongeldig audioformaat voor sprekerherkenning.");

        var buffer = new byte[bytesPerSecond];
        var speakerBase = 0;
        using var engine = Open(model);
        using var embedding = continuity is not null && (multipleFiles || reader.Length > MaxSeconds * bytesPerSecond)
            ? SpeakerEmbedding.Open(ModelPath(model, Embedding)) : null;
        while (reader.Position < reader.Length)
        {
            var offset = TimeSpan.FromSeconds((double)reader.Position / bytesPerSecond);
            var remaining = Math.Min(reader.Length - reader.Position, MaxSeconds * bytesPerSecond);
            var samples = new float[(int)(remaining / format.BlockAlign * Rate / format.SampleRate)];
            var written = 0;
            while (remaining > 0)
            {
                token.ThrowIfCancellationRequested();
                var size = (int)Math.Min(remaining, buffer.Length);
                if (size % format.BlockAlign != 0)
                    throw new InvalidDataException("Onvolledig audiofragment voor sprekerherkenning.");
                reader.ReadExactly(buffer, 0, size);
                var part = SpeechAudio.ToMono16k(buffer.AsSpan(0, size), format);
                part.CopyTo(samples, written);
                written += part.Length;
                remaining -= size;
            }

            var turns = engine.Process(samples, token);
            if (continuity is not null)
                AlignChanges(turns, samples);
            if (embedding is not null)
                continuity!.Match(turns, samples, embedding.Extract, token);
            foreach (var turn in turns)
                yield return new SpeakerTurn(offset + turn.Start, offset + turn.End, speakerBase + turn.Speaker);
            if (embedding is null && turns.Length != 0)
                speakerBase += turns.Max(turn => turn.Speaker);
        }
    }

    // A sliding diarization window can put a hand-off in the middle of a word.
    // Only move adjacent, non-overlapping turns to a unique, deep pause with
    // audible speech on both sides. Leave short replies and overlaps intact.
    internal static void AlignChanges(SpeakerTurn[] turns, float[] samples)
    {
        const int frame = Rate / 100;
        var margin = TimeSpan.FromSeconds(1.4);
        for (var i = 1; i < turns.Length; i++)
        {
            var left = turns[i - 1];
            var right = turns[i];
            var gap = right.Start - left.End;
            if (left.Speaker == right.Speaker || gap < TimeSpan.Zero || gap.TotalSeconds > .15 ||
                left.End - left.Start < margin || right.End - right.Start < margin ||
                (i > 1 && turns[i - 2].End > left.Start) ||
                (i + 1 < turns.Length && turns[i + 1].Start < right.End))
                continue;
            var center = left.End + gap / 2;
            var start = (int)((center - margin).TotalSeconds * Rate);
            var span = samples.AsSpan(start, 280 * frame);
            // Estimate the noise threshold from both voices, so that a quiet
            // speaker does not count as a pause after a loud one.
            static double Power(ReadOnlySpan<float> audio)
            {
                double sum = 0;
                foreach (var sample in audio)
                    sum += sample * sample;
                return sum / audio.Length;
            }
            var quiet = Math.Min(Power(span[..(30 * frame)]), Power(span[^(30 * frame)..])) / 100;
            if (quiet < 1e-10)
                continue;
            int run = 0, pause = -1;
            for (var j = 0; j < 280; j++)
            {
                if (Power(span.Slice(j * frame, frame)) <= quiet)
                {
                    run++;
                    continue;
                }
                if (run >= 22 && j - run >= 15 && j <= 265)
                {
                    if (pause != -1)
                    {
                        pause = -1;
                        break;
                    }
                    pause = j - run / 2;
                }
                run = 0;
            }
            if (pause < 0 || Math.Abs(140 - pause) > 105)
                continue;
            var boundary = TimeSpan.FromSeconds((start + pause * frame) / (double)Rate);
            turns[i - 1] = left with { End = boundary };
            turns[i] = right with { Start = boundary };
        }
    }

    internal static SpeakerTurn[] Analyze(float[] samples, LocalSpeechModel model, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (samples.Length > MaxSeconds * Rate)
            throw new ArgumentOutOfRangeException(nameof(samples));
        using var engine = Open(model);
        return engine.Process(samples, token);
    }

    private static string ModelPath(LocalSpeechModel model, SpeechModelOption option) =>
        Path.Combine(model.ModelFolder(option), option.Files[0].Name);

    private static SpeakerDiarizer Open(LocalSpeechModel model) =>
        SpeakerDiarizer.Open(ModelPath(model, Segmentation), ModelPath(model, Embedding));
}
