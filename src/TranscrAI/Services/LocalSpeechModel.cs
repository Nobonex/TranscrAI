using System.Security.Cryptography;

namespace TranscrAI.Services;

public sealed class LocalSpeechModel(HttpClient http)
{
    private readonly SemaphoreSlim _installation = new(1, 1);

    public string Folder => Path.Combine(FileSystem.AppDataDirectory, "Models");
    internal string ModelFolder(SpeechModelOption option) =>
        option.Subfolder is null ? Folder : Path.Combine(Folder, option.Subfolder);

    internal async Task<bool> CheckAsync(SpeechModelOption option, CancellationToken cancellationToken)
    {
        await _installation.WaitAsync(cancellationToken);
        try { return await AreFilesValidAsync(option, ModelFolder(option), cancellationToken); }
        finally { _installation.Release(); }
    }

    public async Task InstallAsync(SpeechModelOption option, IProgress<string> progress,
        CancellationToken cancellationToken)
    {
        var staging = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".download");
        await _installation.WaitAsync(cancellationToken);
        try
        {
            var destination = ModelFolder(option);
            if (await AreFilesValidAsync(option, destination, cancellationToken))
                return;

            // The Android model directory is private to the app and needs no runtime permission.
            Directory.CreateDirectory(staging);
#if ANDROID
            using (var storage = new Android.OS.StatFs(staging))
            {
                if (storage.AvailableBytes < option.DownloadBytes)
                    throw new InsufficientModelStorageException();
            }
#endif
            long downloaded = 0, lastReported = -1;
            var buffer = new byte[128 * 1024];
            foreach (var file in option.Files)
            {
                await using var output = File.Create(Path.Combine(staging, file.Name));
                var url = option.Source + file.Name + "?download=true";
                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                int count;
                while ((count = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (output.Length + count > file.Bytes)
                        throw new InvalidDataException("Het modelbestand is groter dan verwacht.");
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    downloaded += count;
                    var megabytes = downloaded / 1_000_000;
                    if (megabytes != lastReported)
                    {
                        progress.Report($"Downloaden: {megabytes:N0} van {option.DownloadSize}");
                        lastReported = megabytes;
                    }
                }
            }

            progress.Report("Model controleren…");
            if (!await AreFilesValidAsync(option, staging, cancellationToken))
                throw new InvalidDataException("De download komt niet overeen met het verwachte model.");

            cancellationToken.ThrowIfCancellationRequested();
            if (option.Subfolder is null)
            {
                var name = option.Files[0].Name;
                File.Move(Path.Combine(staging, name), Path.Combine(destination, name), overwrite: true);
            }
            else
            {
                // Publish the full ONNX set at once. Only an already invalid set may be replaced.
                if (Directory.Exists(destination))
                    Directory.Delete(destination, recursive: true);
                Directory.Move(staging, destination);
            }
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _installation.Release();
        }
    }

    private static async Task<bool> AreFilesValidAsync(SpeechModelOption option, string folder,
        CancellationToken cancellationToken)
    {
        foreach (var file in option.Files)
        {
            var path = Path.Combine(folder, file.Name);
            if (!File.Exists(path) || new FileInfo(path).Length != file.Bytes)
                return false;
            await using var stream = File.OpenRead(path);
            var hash = await SHA256.HashDataAsync(stream, cancellationToken);
            if (Convert.ToHexString(hash) != file.Sha256)
                return false;
        }
        return true;
    }
}

internal sealed class InsufficientModelStorageException : IOException
{
}
