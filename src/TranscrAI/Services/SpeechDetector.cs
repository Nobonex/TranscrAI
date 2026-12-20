using Microsoft.ML.OnnxRuntime;

namespace TranscrAI.Services;

// LocalTranscription serializes inference. Only the model is shared across tracks.
internal sealed class SpeechDetector : IDisposable
{
    private const int Context = 64;
    private static readonly string[] Inputs = ["input", "state", "sr"];
    private static readonly string[] Outputs = ["output", "stateN"];
    private readonly InferenceSession _session;

    // Silero VAD v6, 16 kHz: 32 ms of new audio, the preceding 4 ms and two
    // recurrent state vectors. Keep these across live reads, never across files.
    internal sealed class State
    {
        internal readonly float[] Input = new float[Context + SpeechWindow.FrameSize];
        internal readonly float[] Memory = new float[2 * 128];
        internal float Peak;
    }

    internal SpeechDetector(byte[] model)
    {
        using var options = new SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 };
        _session = new InferenceSession(model, options);
        try
        {
            // Validate the model's input and output tensors before capture starts.
            Span<float> score = stackalloc float[1];
            Measure(new State(), new float[SpeechWindow.FrameSize], score);
            if (score[0] is not (>= 0 and <= 1))
                throw new InvalidOperationException("Ongeldig resultaat van de lokale spraakdetectie.");
        }
        catch
        {
            _session.Dispose();
            throw;
        }
    }

    internal void Measure(State state, ReadOnlySpan<float> samples, Span<float> probabilities)
    {
        // Bind once per batch, including the output buffers, instead of allocating
        // tensors for every frame. Only the final frame of a closed WAV is padded.
        var next = new float[state.Memory.Length];
        var score = new float[1];
        using var input = OrtValue.CreateTensorValueFromMemory<float>(state.Input, [1, state.Input.Length]);
        using var memory = OrtValue.CreateTensorValueFromMemory<float>(state.Memory, [2, 1, 128]);
        using var rate = OrtValue.CreateTensorValueFromMemory<long>([SpeechWindow.SampleRate], []);
        using var output = OrtValue.CreateTensorValueFromMemory<float>(score, [1, 1]);
        using var updated = OrtValue.CreateTensorValueFromMemory<float>(next, [2, 1, 128]);
        OrtValue[] inputs = [input, memory, rate];
        OrtValue[] outputs = [output, updated];
        using var run = new RunOptions();
        foreach (ref var probability in probabilities)
        {
            var frame = state.Input.AsSpan(Context);
            var count = Math.Min(frame.Length, samples.Length);
            samples[..count].CopyTo(frame);
            samples = samples[count..];
            frame[count..].Clear();

            // A loud voice must not set the threshold for the rest of the meeting.
            // Boost only the detector input and let the peak decay between words.
            state.Peak *= .9f;
            foreach (var value in frame)
                state.Peak = Math.Max(state.Peak, Math.Abs(value));
            var gain = state.Peak == 0 ? 1f : Math.Clamp(.07f / state.Peak, 1f, 64f);
            foreach (ref var value in frame)
                value *= gain;

            _session.Run(run, Inputs, inputs, Outputs, outputs);
            probability = score[0];
            next.CopyTo(state.Memory, 0);
            frame[^Context..].CopyTo(state.Input);
        }
    }

    public void Dispose() => _session.Dispose();
}
