using System.Text.Json;

namespace TranscrAI.Services;

internal static class LocalJson
{
    internal static async Task<T?> ReadJsonAsync<T>(string file)
    {
        try
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, bufferSize: 4096, useAsync: true);
            return await JsonSerializer.DeserializeAsync<T>(stream);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return default;
        }
    }

    internal static async Task WriteJsonAsync<T>(string path, T value)
    {
        var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = File.Create(pending))
                await JsonSerializer.SerializeAsync(stream, value);
            File.Move(pending, path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }
}
