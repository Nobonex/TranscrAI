using System.Security.Cryptography;

namespace TranscrAI.Services;

public sealed class LocalSpeechModel(HttpClient http)
{
    private readonly SemaphoreSlim _installation = new(1, 1);

    public string Folder => Path.Combine(FileSystem.AppDataDirectory, "Models");
    internal string ModelFolder(SpeechModelOption option) =>
        option.Subfolder is null ? Folder : Path.Combine(Folder, option.Subfolder);

    internal long? InstalledBytes(IReadOnlyList<SpeechModelOption> options)
    {
        long? total = null;
        foreach (var option in options)
            foreach (var file in option.Files)
            {
                var info = new FileInfo(Path.Combine(ModelFolder(option), file.Name));
                if (info.Exists)
                    total = (total ?? 0) + info.Length;
            }
        return total;
    }

    internal void Remove(IReadOnlyList<SpeechModelOption> options)
    {
        // Never queue a deletion behind a download or delete a directory's other contents.
        if (!_installation.Wait(0))
            throw new IOException("De modelmap is in gebruik.");
        try
        {
            foreach (var option in options)
                RemoveFiles(option);
        }
        finally { _installation.Release(); }
    }

    private void RemoveFiles(SpeechModelOption option)
    {
        var folder = ModelFolder(option);
        if (!Directory.Exists(folder))
            return;
        if (File.GetAttributes(Folder).HasFlag(FileAttributes.ReparsePoint) ||
            (option.Subfolder is not null && File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)))
            throw new IOException("De modelmap is een koppeling.");
        foreach (var file in option.Files)
            File.Delete(Path.Combine(folder, file.Name));
        if (option.Subfolder is not null && !Directory.EnumerateFileSystemEntries(folder).Any())
            Directory.Delete(folder);
    }

    internal async Task<bool> CheckAsync(SpeechModelOption option, CancellationToken cancellationToken)
    {
        await _installation.WaitAsync(cancellationToken);
        try { return await AreFilesValidAsync(option, ModelFolder(option), cancellationToken); }
        finally { _installation.Release(); }
    }

    public async Task InstallAsync(SpeechModelOption option, IProgress<string> progress,
        CancellationToken cancellationToken, IProgress<long>? transferred = null)
    {
        var staging = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".download");
        await _installation.WaitAsync(cancellationToken);
        try
        {
            var destination = ModelFolder(option);
            if (await AreFilesValidAsync(option, destination, cancellationToken))
                return;

            RequireSpace(option.DownloadBytes);
            Directory.CreateDirectory(staging);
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
                        transferred?.Report(downloaded);
                        progress.Report($"Downloaden: {SpeechModelOption.FormatSize(downloaded)} van {option.DownloadSize}");
                        lastReported = megabytes;
                    }
                }
            }

            progress.Report("Model controleren…");
            if (!await AreFilesValidAsync(option, staging, cancellationToken))
                throw new InvalidDataException("De download komt niet overeen met het verwachte model.");

            cancellationToken.ThrowIfCancellationRequested();
            // Publish ONNX sets together unless the folder also holds unrelated files.
            if (option.Subfolder is not null)
                RemoveFiles(option);
            if (!Directory.Exists(destination))
                Directory.Move(staging, destination);
            else
                foreach (var file in option.Files)
                    File.Move(Path.Combine(staging, file.Name), Path.Combine(destination, file.Name), overwrite: true);
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _installation.Release();
        }
    }

    internal void RequireSpace(long bytes)
    {
        if (bytes <= 0)
            return;
#if ANDROID
        using var storage = new Android.OS.StatFs(FileSystem.AppDataDirectory);
        var available = storage.AvailableBytes;
#else
        var available = new DriveInfo(Path.GetPathRoot(Folder)!).AvailableFreeSpace;
#endif
        if (available < bytes)
            throw new InsufficientModelStorageException();
    }

    internal static async Task<bool> FileIsValidAsync(string path, SpeechModelFile file, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(path) || new FileInfo(path).Length != file.Bytes)
            return false;
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token)) == file.Sha256;
    }

    private static async Task<bool> AreFilesValidAsync(SpeechModelOption option, string folder,
        CancellationToken cancellationToken)
    {
        foreach (var file in option.Files)
            if (!await FileIsValidAsync(Path.Combine(folder, file.Name), file, cancellationToken))
                return false;
        return true;
    }
}

internal sealed class InsufficientModelStorageException : IOException
{
}
