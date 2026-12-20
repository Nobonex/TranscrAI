using System.IO.Compression;

namespace TranscrAI.Services;

internal sealed class AudioExport
{
    private readonly FileInfo[] _tracks;
    internal bool IsArchive => _tracks.Length > 1;
    internal string FileName { get; }

    internal AudioExport(string folder, DateTimeOffset created, string[] files)
    {
        if (files.Length == 0 || files.Any(name => string.IsNullOrEmpty(name) ||
                name.IndexOfAny(['/', '\\', ':']) >= 0 || !Path.GetExtension(name).Equals(".wav", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Ongeldig audiofragment.");

        _tracks = files.Select(name => new FileInfo(Path.Combine(folder, name))).ToArray();
        var prefix = FormattableString.Invariant($"TranscrAI-{created:yyyyMMdd-HHmmss}");
        FileName = IsArchive ? $"{prefix}.zip" : $"{prefix}-{files[0]}";
    }

    internal async Task WriteAsync(Stream destination, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (var track in _tracks)
        {
            if (!track.Exists || track.Attributes.HasFlag(FileAttributes.ReparsePoint) || track.Length == 0)
                throw new InvalidDataException("Een audiofragment ontbreekt of is leeg.");
        }

        if (!IsArchive)
        {
            await using var source = _tracks[0].OpenRead();
            await source.CopyToAsync(destination, token);
            return;
        }

        // Providers can expose a non-seekable stream. Keep each original WAV intact
        // and write directly to that stream without staging a second session copy.
        await using var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var track in _tracks)
        {
            token.ThrowIfCancellationRequested();
            await using var source = track.OpenRead();
            var entry = archive.CreateEntry(track.Name, CompressionLevel.NoCompression);
            await using var output = await entry.OpenAsync(token);
            await source.CopyToAsync(output, token);
        }
    }
}
