namespace TranscrAI.Services;

// Check the actual files before quoting a download size. Chat and grammar share
// one model, and either of the two speaker models can already be installed.
internal sealed record SetupPlan(SpeechModelOption[] Missing, bool UseExternalAssistant)
{
    public long DownloadBytes => Missing.Sum(item => item.DownloadBytes);

    internal static async Task<SetupPlan> CheckAsync(LocalSpeechModel files, SpeechModelOption speech,
        SpeechModelOption? assistant, string? externalPath, IReadOnlyList<SpeechModelOption> speakers,
        CancellationToken token)
    {
        var missing = new List<SpeechModelOption>();
        if (!await files.CheckAsync(speech, token))
            missing.Add(speech);
        var external = false;
        if (assistant is not null)
        {
            if (!string.IsNullOrEmpty(externalPath))
            {
                try { external = await LocalSpeechModel.FileIsValidAsync(externalPath, assistant.Files[0], token); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (!external && !await files.CheckAsync(assistant, token))
                missing.Add(assistant);
        }
        foreach (var speaker in speakers)
            if (!await files.CheckAsync(speaker, token))
                missing.Add(speaker);
        return new(missing.ToArray(), external);
    }

    internal async Task InstallAsync(LocalSpeechModel files, Action<string, double> update, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var total = DownloadBytes;
        files.RequireSpace(total);
        long finished = 0;
        foreach (var model in Missing)
        {
            var start = finished;
            var fraction = (double)start / total;
            var current = true;
            var bytes = new Progress<long>(received =>
            {
                if (current)
                    fraction = (double)(start + received) / total;
            });
            var status = new Progress<string>(message =>
            {
                if (current && !token.IsCancellationRequested)
                    update($"{model.Name} · {message}", fraction);
            });
            update($"{model.Name} · Download voorbereiden…", fraction);
            try { await files.InstallAsync(model, status, token, bytes); }
            finally { current = false; }
            finished += model.DownloadBytes;
            update($"{model.Name} · Geïnstalleerd", (double)finished / total);
        }
    }
}
