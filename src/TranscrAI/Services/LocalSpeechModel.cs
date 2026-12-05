using System.Security.Cryptography;
using Whisper.net;

namespace TranscrAI.Services;

public sealed class LocalSpeechModel(HttpClient http)
{
    private const int Size = 190085487;
    private const string Sha256 = "AE85E4A935D7A567BD102FE55AFC16BB595BDB618E11B2FC7591BC08120411BB";
    private const string Url = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small-q5_1.bin";
    private readonly SemaphoreSlim _installation = new(1, 1);
    private volatile bool _ready;

    public string Folder => Path.Combine(FileSystem.AppDataDirectory, "Models");
    public string ModelPath => Path.Combine(Folder, "ggml-small-q5_1.bin");
    public bool IsReady => _ready;

    public async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        await _installation.WaitAsync(cancellationToken);
        try { _ready = await IsValidAsync(ModelPath, cancellationToken); }
        finally { _installation.Release(); }
    }

    public async Task InstallAsync(IProgress<string> progress, CancellationToken cancellationToken)
    {
        await _installation.WaitAsync(cancellationToken);
        var partial = ModelPath + "." + Guid.NewGuid().ToString("N") + ".download";
        try
        {
            Directory.CreateDirectory(Folder);
            if (await IsValidAsync(ModelPath, cancellationToken))
            {
                _ready = true;
                return;
            }

            _ready = false;
            using var response = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using (var destination = File.Create(partial))
            {
                var buffer = new byte[128 * 1024];
                long reported = -1;
                int count;
                while ((count = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (destination.Length + count > Size)
                        throw new InvalidDataException("Het modelbestand is groter dan verwacht.");
                    await destination.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    var downloaded = destination.Length / 1_000_000;
                    if (downloaded != reported)
                    {
                        progress.Report($"Downloaden: {downloaded} van {Size / 1_000_000} MB");
                        reported = downloaded;
                    }
                }
            }

            progress.Report("Model controleren…");
            if (!await IsValidAsync(partial, cancellationToken))
                throw new InvalidDataException("De download komt niet overeen met het verwachte model.");

            progress.Report("Model laden…");
            await Task.Run(() =>
            {
                using var factory = WhisperFactory.FromPath(partial);
                using var processor = factory.CreateBuilder().WithLanguage("nl").Build();
            }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(partial, ModelPath, overwrite: true);
            _ready = true;
        }
        finally
        {
            try { File.Delete(partial); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _installation.Release();
        }
    }

    private static async Task<bool> IsValidAsync(string file, CancellationToken cancellationToken)
    {
        if (!File.Exists(file) || new FileInfo(file).Length != Size)
            return false;
        await using var stream = File.OpenRead(file);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash) == Sha256;
    }
}
