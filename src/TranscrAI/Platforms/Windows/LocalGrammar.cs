using System.Text;
using LLama;

namespace TranscrAI.Services;

internal static class LocalGrammar
{
    internal static async Task<GrammarResult> CorrectAsync(string path, SpeechModelOption model,
        TranscriptSegment[] input, string language, Vocabulary vocabulary, IProgress<string> progress,
        CancellationToken token)
    {
        const int context = 4096;
        await using var file = await LocalAssistant.OpenVerifiedAsync(path, model, token);
        token.ThrowIfCancellationRequested();
        progress.Report("Lokaal model laden…");
        var settings = LocalAssistant.Settings(path, context);
        using var weights = await LLamaWeights.LoadFromFileAsync(settings, token);
        return await TranscriptGrammar.CorrectAsync(input, language, vocabulary, Generate, progress, token);

        Task<string> Generate(string prompt, CancellationToken cancellation)
        {
            var length = weights.Tokenize(prompt, true, true, Encoding.UTF8).Length;
            var budget = length + 64;
            return length + budget > context - 16 ? Task.FromResult("") :
                LocalAssistant.GenerateAsync(weights, settings, prompt, budget, cancellation);
        }
    }
}
