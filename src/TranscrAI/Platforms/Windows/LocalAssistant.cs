using System.Security.Cryptography;
using System.Text;
using LLama;
using LLama.Common;
using LLama.Sampling;

namespace TranscrAI.Services;

internal static class LocalAssistant
{
    // Hold the read handle until llama.cpp is done: an external file can change after selection.
    internal static async Task<FileStream> OpenVerifiedAsync(string path, SpeechModelOption model, CancellationToken token)
    {
        var file = model.Files[0];
        var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            if (input.Length != file.Bytes || Convert.ToHexString(await SHA256.HashDataAsync(input, token)) != file.Sha256)
                throw new InvalidDataException($"Het bestand komt niet overeen met {file.Name} van bartowski.");
            return input;
        }
        catch { await input.DisposeAsync(); throw; }
    }

    internal static Task<RecordingAnswer> AnswerAsync(string path, SpeechModelOption model,
        TranscriptSegment[] transcript, string question, RecordingAnswer[] history,
        IProgress<string> progress, CancellationToken token) =>
        AnswerAsync(path, model, question, budget => RecordingQuestions.Prepare(transcript, question, history, budget, token),
            progress, token);

    internal static async Task<RecordingAnswer> AnswerAsync(string path, SpeechModelOption model,
        string question, Func<int, RecordingQuestions> prepare,
        IProgress<string> progress, CancellationToken token)
    {
        const int context = 8192, maxOutput = 640;
        await using var file = await OpenVerifiedAsync(path, model, token);
        token.ThrowIfCancellationRequested();
        progress.Report("Lokaal model laden…");
        var settings = Settings(path, context);
        using var weights = await LLamaWeights.LoadFromFileAsync(settings, token);
        // Count real tokens before decoding. Never let the model evict instructions or sources.
        var budget = 16000;
        var input = prepare(budget);
        while (weights.Tokenize(input.Prompt, true, true, Encoding.UTF8).Length > context - maxOutput - 16)
        {
            if (budget <= 1000)
                throw new ArgumentException("De vraag is te lang voor het lokale model.");
            budget /= 2;
            input = prepare(budget);
        }
        progress.Report(input.Partial ? "Geselecteerde passages lezen…" : "Bronnen lezen…");
        var reply = await GenerateAsync(weights, settings, input.Prompt, maxOutput, token,
            () => progress.Report("Antwoord schrijven…"));
        return input.Resolve(question, reply);
    }

    internal static ModelParams Settings(string path, uint context)
    {
        var threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        return new ModelParams(path)
        {
            ContextSize = context, GpuLayerCount = 0, Threads = threads, BatchThreads = threads
        };
    }

    internal static async Task<string> GenerateAsync(LLamaWeights weights, ModelParams settings,
        string prompt, int maxOutput, CancellationToken token, Action? started = null)
    {
        var executor = new StatelessExecutor(weights, settings) { ApplyTemplate = false };
        using var sampling = new DefaultSamplingPipeline { Temperature = 0 };
        var options = new InferenceParams { MaxTokens = maxOutput, SamplingPipeline = sampling };
        var reply = new StringBuilder();
        await foreach (var piece in executor.InferAsync(prompt, options, token))
        {
            if (reply.Length == 0)
                started?.Invoke();
            reply.Append(piece);
        }
        token.ThrowIfCancellationRequested();
        return reply.ToString();
    }
}
