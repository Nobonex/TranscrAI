using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;

namespace TranscrAI.Services;

// The same stream goes to a document provider or to the paired computer. The
// wire format contains no paths, app credentials, project grants or draft files.
internal static class SessionPackage
{
    private const int MaxMetadata = 16 * 1024 * 1024;
    private const long MaxAudio = 8L * 1024 * 1024 * 1024;
    private static readonly TimeSpan MaxTime = TimeSpan.FromDays(7);
    private sealed record Contents(RecordingManifest Recording, TranscriptDocument Transcript, long[] Audio);
    internal sealed record Receipt(string Title, string Folder, bool AlreadySaved);

    internal static async Task WriteAsync(string folder, Guid revision, bool audio, Stream output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var transcript = await LocalJson.ReadJsonAsync<TranscriptDocument>(Path.Combine(folder, "transcript.json"));
        var manifest = await LocalJson.ReadJsonAsync<RecordingManifest>(Path.Combine(folder, "opname.json"));
        if (transcript is null || transcript.Revision != revision)
            throw new InvalidDataException("De sessie is gewijzigd of ontbreekt.");
        // A recovered transcript may be the only remaining file after a crash.
        if (manifest is null && !audio)
            manifest = new(transcript.Title, transcript.Language, Directory.GetCreationTimeUtc(folder), false, [], false);
        if (manifest?.Intervals is null)
            throw new InvalidDataException("Opnamegegevens ontbreken.");

        var files = new List<FileInfo>();
        CapturedTrack Prepare(CapturedTrack track)
        {
            if (audio && track.File is { } name)
            {
                if (!ValidName(name))
                    throw new InvalidDataException();
                var file = new FileInfo(Path.Combine(folder, name));
                if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("Audiofragment ontbreekt.");
                files.Add(file);
            }
            return track with { File = null, Device = "" };
        }
        var recording = manifest with
        {
            Title = transcript.Title, Language = transcript.Language, KeepAudio = audio,
            Intervals = manifest.Intervals.Select(i => i?.Tracks is null || i.Tracks.Any(t => t is null)
                ? throw new InvalidDataException()
                : i with { Tracks = i.Tracks.Select(Prepare).ToArray(), Error = i.Error is null ? null : "Onderbroken" }).ToArray()
        };
        var contents = new Contents(recording, transcript, files.Select(file => file.Length).ToArray());
        Validate(contents);
        var json = JsonSerializer.SerializeToUtf8Bytes(contents);
        if (json.Length > MaxMetadata)
            throw new InvalidDataException();
        var header = new byte[8];
        "TCA1"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), json.Length);
        await output.WriteAsync(header, token);
        await output.WriteAsync(json, token);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(json);
        foreach (var file in files)
        {
            await using var input = file.OpenRead();
            await CopyAsync(input, output, hash, file.Length, token);
        }
        await output.WriteAsync(hash.GetHashAndReset(), token);
        await output.FlushAsync(token);
    }

    private static bool ValidName(string name) =>
        name.Length is >= 6 and <= 80 && name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) &&
        name[..^4].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static void Validate(Contents contents)
    {
        var (recording, transcript, lengths) = contents;
        if (recording?.Intervals is not { Length: <= 4096 } || recording.CreatedAt == default ||
            transcript?.Segments is not { Length: <= 100_000 } || transcript.Revision == Guid.Empty ||
            string.IsNullOrWhiteSpace(transcript.Title) || transcript.Title.Length > 1024 ||
            transcript.Title.Any(char.IsControl) || transcript.Title != recording.Title ||
            transcript.SpeechModelId?.Length > 128 || recording.SpeechModelId?.Length > 128 ||
            transcript.Language is not ("nl" or "en" or "auto") || transcript.Language != recording.Language ||
            transcript.Segments.Any(s => s?.Text is null || s.Source is not { Length: > 0 and <= 128 } ||
                s.Offset < TimeSpan.Zero || s.Offset > MaxTime || s.End < s.Offset || s.End > MaxTime) ||
            recording.Intervals.Any(i => i?.Tracks is not { Length: <= 2 } ||
                i.Offset < TimeSpan.Zero || i.Offset > MaxTime || i.Duration < TimeSpan.Zero || i.Duration > MaxTime ||
                i.Tracks.Any(t => t is not { File: null, Device: "", Source: "Microfoon" or "App-audio" } ||
                    t.AudioFrames < 0 || t.SampleRate is not (0 or 48000))) ||
            lengths is not { Length: <= 8192 } || lengths.Any(n => n is < 46 or > int.MaxValue) ||
            lengths.Sum() > MaxAudio ||
            (recording.KeepAudio ? lengths.Length == 0 || lengths.Length != recording.Intervals.Sum(i => i.Tracks.Length)
                                 : lengths.Length != 0))
            throw new InvalidDataException("Ongeldige sessie.");
    }

    internal static async Task<Receipt> ImportAsync(Stream input, string root, CancellationToken token)
    {
        var header = new byte[8];
        await input.ReadExactlyAsync(header, token);
        var length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4));
        if (!header.AsSpan(0, 4).SequenceEqual("TCA1"u8) || length is <= 0 or > MaxMetadata)
            throw new InvalidDataException("Onbekend sessieformaat.");
        var json = new byte[length];
        await input.ReadExactlyAsync(json, token);
        var contents = JsonSerializer.Deserialize<Contents>(json) ?? throw new InvalidDataException();
        Validate(contents);
        if (input.CanSeek && input.Length - input.Position != contents.Audio.Sum() + SHA256.HashSizeInBytes)
            throw new InvalidDataException("Onjuiste bestandsgrootte.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(json);
        // Only GUID directories are visible to the library. Nothing is published
        // until every file is closed, validated and moved in one operation.
        var staging = Directory.CreateDirectory(Path.Combine(root, $".ontvangst-{Guid.NewGuid():N}")).FullName;
        var published = false;
        try
        {
            int index = 0;
            if (contents.Recording.KeepAudio)
            {
                foreach (var interval in contents.Recording.Intervals)
                {
                    for (int i = 0; i < interval.Tracks.Length; i++)
                    {
                        var track = interval.Tracks[i];
                        var name = $"{index + 1:D4}-{(track.Source == "App-audio" ? "systeemgeluid" : "microfoon")}.wav";
                        var path = Path.Combine(staging, name);
                        await using (var output = File.Create(path))
                            await CopyAsync(input, output, hash, contents.Audio[index++], token);
                        interval.Tracks[i] = ValidateAudio(path, track) with { File = name };
                    }
                }
            }
            var digest = hash.GetHashAndReset();
            var expected = new byte[digest.Length];
            await input.ReadExactlyAsync(expected, token);
            if (!digest.SequenceEqual(expected))
                throw new InvalidDataException("Onvolledige overdracht.");
            await LocalJson.WriteJsonAsync(Path.Combine(staging, "opname.json"), contents.Recording);
            await LocalJson.WriteJsonAsync(Path.Combine(staging, "transcript.json"), contents.Transcript);
            var id = Convert.ToHexStringLower(digest);
            var destination = Path.Combine(root, id[..32]);
            const string receipt = "ontvangst.sha256";
            await File.WriteAllTextAsync(Path.Combine(staging, receipt), id, token);
            token.ThrowIfCancellationRequested();
            try
            {
                Directory.Move(staging, destination);
                published = true;
            }
            catch (IOException) when (File.Exists(Path.Combine(destination, receipt)))
            {
                // Retry after a lost acknowledgement. Never overwrite desktop edits.
                if (await File.ReadAllTextAsync(Path.Combine(destination, receipt), token) != id ||
                    !File.Exists(Path.Combine(destination, "transcript.json")))
                    throw;
            }
            return new(contents.Transcript.Title, destination, !published);
        }
        finally
        {
            if (!published)
                Directory.Delete(staging, recursive: true);
        }
    }

    // Android records PCM with a 16- or 18-byte fmt chunk. Only those two
    // layouts are allowed, with no arbitrary chunks, codecs or attachments.
    private static CapturedTrack ValidateAudio(string path, CapturedTrack track)
    {
        using var file = File.OpenRead(path);
        Span<byte> header = stackalloc byte[46];
        file.ReadExactly(header);
        int formatSize = BinaryPrimitives.ReadInt32LittleEndian(header[16..]);
        if (!header[..4].SequenceEqual("RIFF"u8) ||
            BinaryPrimitives.ReadInt32LittleEndian(header[4..]) != file.Length - 8 ||
            !header[8..16].SequenceEqual("WAVEfmt "u8) || formatSize is not (16 or 18) ||
            (formatSize == 18 && BinaryPrimitives.ReadUInt16LittleEndian(header[36..]) != 0) ||
            BinaryPrimitives.ReadInt16LittleEndian(header[20..]) != 1 ||
            BinaryPrimitives.ReadInt16LittleEndian(header[22..]) != 1 ||
            BinaryPrimitives.ReadInt32LittleEndian(header[24..]) != 48000 ||
            BinaryPrimitives.ReadInt32LittleEndian(header[28..]) != 96000 ||
            BinaryPrimitives.ReadInt16LittleEndian(header[32..]) != 2 ||
            BinaryPrimitives.ReadInt16LittleEndian(header[34..]) != 16)
            throw new InvalidDataException("Ongeldig audioformaat.");
        var data = header[(20 + formatSize)..];
        int bytes = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        if (!data[..4].SequenceEqual("data"u8) || bytes != file.Length - 28 - formatSize ||
            bytes <= 0 || bytes % 2 != 0 || (track.AudioFrames != bytes / 2 &&
            (track.AudioFrames != 0 || track.SampleRate != 0)))
            throw new InvalidDataException("Ongeldige audiolengte.");
        return track with { SampleRate = 48000, AudioFrames = bytes / 2 };
    }

    private static async Task CopyAsync(Stream input, Stream output, IncrementalHash hash, long remaining, CancellationToken token)
    {
        var buffer = new byte[64 * 1024];
        while (remaining > 0)
        {
            var bytes = buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length));
            await input.ReadExactlyAsync(bytes, token);
            hash.AppendData(bytes.Span);
            await output.WriteAsync(bytes, token);
            remaining -= bytes.Length;
        }
    }
}
