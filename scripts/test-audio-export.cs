#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ../src/TranscrAI/Platforms/Android/AudioExport.cs

using System.IO.Compression;
using TranscrAI.Services;

static void Check(bool success, string scenario)
{
    if (!success) throw new InvalidOperationException(scenario);
    Console.WriteLine($"OK: {scenario}");
}

static async Task Reject<T>(Func<Task> write, string scenario) where T : Exception
{
    try { await write(); }
    catch (T) { Console.WriteLine($"OK: {scenario}"); return; }
    throw new InvalidOperationException(scenario);
}

var root = Directory.CreateTempSubdirectory("transcrai-audio-export-");
try
{
    var session = root.CreateSubdirectory("session").FullName;
    var created = new DateTimeOffset(2026, 12, 20, 15, 30, 42, TimeSpan.FromHours(1));
    string[] tracks = ["0001-microfoon.wav", "0001-systeemgeluid.wav", "0002-microfoon.wav"];
    var random = new Random(51);
    var bytes = new Dictionary<string, byte[]>();
    foreach (var name in tracks)
    {
        var content = new byte[random.Next(100_000, 300_000)];
        random.NextBytes(content);
        bytes.Add(name, content);
        File.WriteAllBytes(Path.Combine(session, name), content);
    }
    File.WriteAllText(Path.Combine(session, "transcript.json"), "private");
    File.WriteAllText(Path.Combine(root.FullName, "other.wav"), "another recording");

    var single = new AudioExport(session, created, [tracks[1]]);
    using var wav = new ProviderStream();
    await single.WriteAsync(wav, default);
    Check(!single.IsArchive && single.FileName == "TranscrAI-20261220-153042-0001-systeemgeluid.wav" &&
        wav.CanWrite && wav.ToArray().SequenceEqual(bytes[tracks[1]]), "SelectedWavIsByteExact");

    var all = new AudioExport(session, created, tracks);
    using var output = new ProviderStream();
    await all.WriteAsync(output, default);
    using var zip = new ZipArchive(new MemoryStream(output.ToArray()), ZipArchiveMode.Read);
    Check(all.IsArchive && all.FileName == "TranscrAI-20261220-153042.zip" && output.CanWrite &&
        zip.Entries.Select(e => e.FullName).SequenceEqual(tracks), "ZipContainsOnlyAudioAcrossSourcesAndPauses");
    foreach (var entry in zip.Entries)
    {
        using var buffer = new MemoryStream();
        await using var stream = await entry.OpenAsync();
        await stream.CopyToAsync(buffer);
        if (!buffer.ToArray().SequenceEqual(bytes[entry.FullName])) throw new InvalidDataException(entry.FullName);
    }
    Console.WriteLine("OK: ZipPreservesOriginalBytes");

    using var untouched = new ProviderStream();
    Task Export(params string[] files) => new AudioExport(session, created, files).WriteAsync(untouched, default);
    await Reject<InvalidDataException>(() => Export(), "RejectEmptySelection");
    await Reject<InvalidDataException>(() => Export("transcript.json"), "RejectNonAudio");
    await Reject<InvalidDataException>(() => Export("../other.wav"), "RejectParentPath");
    await Reject<InvalidDataException>(() => Export(@"..\other.wav"), "RejectWindowsPath");
    await Reject<InvalidDataException>(() => Export(tracks[0], "missing.wav"), "RejectMissingTrackBeforeZip");
    File.WriteAllBytes(Path.Combine(session, "empty.wav"), []);
    await Reject<InvalidDataException>(() => Export("empty.wav"), "RejectEmptyTrack");
    await Reject<OperationCanceledException>(() => all.WriteAsync(untouched, new(true)), "HonorCancellation");
    Check(untouched.Length == 0, "RejectedExportsWriteNothing");
    using var cancellation = new CancellationTokenSource();
    using var interrupted = new ProviderStream(cancellation);
    await Reject<OperationCanceledException>(() => all.WriteAsync(interrupted, cancellation.Token), "CancelWhileWritingZip");
    Check(interrupted.Length > 0 && interrupted.Length < output.Length && interrupted.CanWrite, "StopBeforeRemainingTracks");
    using var denied = new MemoryStream([], writable: false);
    await Reject<NotSupportedException>(() => single.WriteAsync(denied, default), "ReportWriteFailure");
    Check(tracks.All(name => File.ReadAllBytes(Path.Combine(session, name)).SequenceEqual(bytes[name])) &&
        File.ReadAllText(Path.Combine(session, "transcript.json")) == "private", "KeepSessionIntact");
}
finally { root.Delete(true); }

sealed class ProviderStream(CancellationTokenSource? cancelAfterWrite = null) : MemoryStream
{
    public override bool CanSeek => false;
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
    {
        await base.WriteAsync(buffer, token);
        if (Length >= 64 * 1024) cancelAfterWrite?.Cancel();
    }
}
