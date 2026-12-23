#!/usr/bin/env dotnet
#:property PublishAot=false
#:property DefineConstants=ANDROID
#:package NAudio.Core@2.4.0
#:package QRCoder@1.10.0
#:package ZXing.Net@0.16.11
#:include ../src/TranscrAI/Services/AudioCapture.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Services/LocalRecordings.cs
#:include ../src/TranscrAI/Services/LocalJson.cs
#:include ../src/TranscrAI/Services/SessionPackage.cs
#:include ../src/TranscrAI/Services/TransferLink.cs
#:include ../src/TranscrAI/Platforms/Android/TransferOutbox.cs
#:include ../src/TranscrAI/Platforms/Windows/TransferReceiver.cs

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using NAudio.Wave;
using QRCoder;
using TranscrAI.Services;

int passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine($"OK: {name}");
    passed++;
}

async Task Reject<T>(Func<Task> action, string name) where T : Exception
{
    try { await action(); }
    catch (T) { Check(true, name); return; }
    throw new InvalidOperationException(name);
}

var temp = Directory.CreateTempSubdirectory("transcrai-transfer-");
try
{
    var sessionId = Guid.NewGuid();
    var phone = temp.CreateSubdirectory("phone").FullName;
    var folder = Directory.CreateDirectory(Path.Combine(phone, sessionId.ToString("N"))).FullName;
    var pc = temp.CreateSubdirectory("pc").FullName;
    var queuePath = Path.Combine(phone, "wachtrij.json");
    var storage = new LocalRecordings();
    var start = new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.FromHours(1));
    var at = TimeSpan.FromSeconds(1);
    var segment = new TranscriptSegment(at, "App-audio", "Vrijdag opvolgen.")
        { Speaker = 2, End = TimeSpan.FromSeconds(2), OriginalText = "vrij dag", Overlap = true,
            OverlapSuggestion = "Welke vrijdag?", CheckLanguage = true };
    var transcript = new TranscriptDocument("Productoverleg", "nl", Guid.NewGuid(), [segment]) { SpeechModelId = "small" };
    string[] names = ["0001-microfoon.wav", "0002-systeemgeluid.wav"];
    var intervals = new List<CaptureResult>();
    for (int i = 0; i < names.Length; i++)
    {
        var data = new byte[96000];
        new Random(11 + i).NextBytes(data);
        using (var wav = new WaveFileWriter(Path.Combine(folder, names[i]), new WaveFormat(48000, 16, 1)))
            wav.Write(data, 0, data.Length);
        intervals.Add(new(TimeSpan.FromSeconds(i), at,
            [new(i == 0 ? "Microfoon" : "App-audio", "PrivateDevice", names[i], 48000, 48000)], null));
    }
    var manifest = new RecordingManifest("Oude titel", "nl", start, true, intervals.ToArray(), true);
    await storage.SaveAsync(folder, manifest);
    await storage.SaveTranscriptAsync(folder, transcript);
    await File.WriteAllTextAsync(Path.Combine(folder, "privé.json"), "PrivateAccount");

    async Task<byte[]> Package(bool audio)
    {
        using var buffer = new MemoryStream();
        await SessionPackage.WriteAsync(folder, transcript.Revision, audio, buffer, default);
        return buffer.ToArray();
    }
    Task<SessionPackage.Receipt> Import(byte[] data) => SessionPackage.ImportAsync(new MemoryStream(data), pc, default);
    var plain = await Package(false);
    var json = Encoding.UTF8.GetString(plain, 8, plain.Length - 40);
    Check(plain.Length < 4096 && !json.Contains("Private") && !json.Contains(".wav"), "OnlySessionData");
    var first = await Import(plain);
    var saved = Directory.GetDirectories(pc).Single();
    var result = await storage.LoadTranscriptAsync(saved);
    var info = await LocalRecordings.ReadAsync(new DirectoryInfo(saved));
    Check(!first.AlreadySaved && first.Folder == saved && result?.Segments.Single() == segment && result.Revision == transcript.Revision &&
        result.SpeechModelId == "small" && result.Language == "nl" &&
        info?.Title == transcript.Title && info.CreatedAt == start && info.Duration == at + at &&
        !Directory.EnumerateFiles(saved, "*.wav").Any(), "NativeTranscriptRoundTrip");
    await storage.SaveTranscriptAsync(saved, transcript with { Title = "Bewerkt op pc" });
    var duplicate = await Import(plain);
    Check(duplicate.AlreadySaved && duplicate.Folder == saved && (await storage.LoadTranscriptAsync(saved))?.Title == "Bewerkt op pc" &&
        Directory.GetDirectories(pc).Length == 1, "RetryPreservesDesktopEdits");
    var audio = await Package(true);
    var broken = audio.ToArray();
    broken[^40] ^= 1;
    await Reject<InvalidDataException>(() => Import(broken), "RejectDamagedAudio");
    await Reject<EndOfStreamException>(() => SessionPackage.ImportAsync(new Incoming(audio[..^50]), pc, default),
        "RejectIncompleteAudio");
    await Reject<InvalidDataException>(() => Import([.. plain, 1]), "RejectTrailingData");
    await Reject<InvalidDataException>(() => Import("TCA2\0\0\0\x01"u8.ToArray()), "RejectUnknownVersion");
    await Reject<InvalidDataException>(() => Import("TCA1\x7f\0\0\0"u8.ToArray()), "BoundMetadata");
    var metadata = JsonNode.Parse(json)!;
    metadata["Recording"]!["Intervals"]![0]!["Tracks"]![0]!["File"] = "../outside.wav";
    var forged = Encoding.UTF8.GetBytes(metadata.ToJsonString());
    var prefix = plain[..8];
    BinaryPrimitives.WriteInt32BigEndian(prefix.AsSpan(4), forged.Length);
    await Reject<InvalidDataException>(() => Import([.. prefix, .. forged, .. SHA256.HashData(forged)]), "RejectIncomingPaths");
    var badWave = audio.ToArray();
    int startWav = 8 + BinaryPrimitives.ReadInt32BigEndian(badWave.AsSpan(4));
    badWave[startWav + 22] = 2;
    SHA256.HashData(badWave.AsSpan(8, badWave.Length - 40)).CopyTo(badWave.AsSpan(^32));
    await Reject<InvalidDataException>(() => Import(badWave), "RejectWrongAudioFormatWithValidChecksum");
    using var cancel = new CancellationTokenSource();
    await Reject<OperationCanceledException>(() => SessionPackage.ImportAsync(new Incoming(audio, cancel), pc, cancel.Token), "CancelImport");
    Check(Directory.GetDirectories(pc).Length == 1, "NoPartialSessions");
    await Import(audio);
    var withAudio = Directory.GetDirectories(pc).Single(dir => dir != saved);
    var tracks = (await storage.LoadManifestAsync(withAudio))!.Intervals.SelectMany(i => i.Tracks).ToArray();
    Check(tracks.Length == 2 && tracks.Select(t => t.File).SequenceEqual(names) &&
        names.All(n => File.ReadAllBytes(Path.Combine(folder, n)).SequenceEqual(File.ReadAllBytes(Path.Combine(withAudio, n)))),
        "OptInAudioPreservesTracks");
    await storage.SaveAsync(folder, manifest with { Intervals = [intervals[0] with
        { Tracks = [intervals[0].Tracks[0] with { File = "../outside.wav" }] }] });
    await Reject<InvalidDataException>(() => Package(true), "RejectNonSessionFiles");
    File.Delete(Path.Combine(folder, "opname.json"));
    var recovered = await Package(false);
    Check((await Import(recovered)).Title == transcript.Title, "RecoveredTranscriptWithoutManifest");
    await storage.SaveAsync(folder, manifest);

    var clock = new TestClock();
    ReceiverIdentity? identity = null;
    var network = temp.CreateSubdirectory("network").FullName;
    TransferReceiver Listen(string? destination = null)
    {
        var host = new TransferReceiver(destination ?? network, identity, value => { identity = value; return Task.CompletedTask; },
            IPAddress.Loopback, clock);
        host.Start();
        return host;
    }
    TransferLink paired;
    using (var host = Listen())
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        var address = new IPEndPoint(IPAddress.Loopback, host.ListeningPort);
        await udp.SendAsync(TransferLink.Probe, address);
        var discovery = await udp.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check(discovery.RemoteEndPoint.Equals(address) && discovery.Buffer.AsSpan().SequenceEqual("TranscrAI/1!"u8),
            "DiscoveryDoesNotRevealCredentials");
        var expired = host.Invite();
        clock.Now += TimeSpan.FromMinutes(2);
        await Reject<UnauthorizedAccessException>(() => expired.PairAsync(default), "ExpireInvitation");
        var invite = host.Invite();
        var local = invite with { Addresses = ["192.168.10.10", "10.1.1.1"] };
        var qr = BitmapByteQRCodeHelper.GetQRCode(local.Code, QRCodeGenerator.ECCLevel.M, 8);
        int side = BitConverter.ToInt32(qr, 18);
        int stride = (side * 3 + 3) & ~3;
        var rgb = new byte[side * side * 3];
        for (int y = 0; y < side; y++)
            Array.Copy(qr, BitConverter.ToInt32(qr, 10) + (side - y - 1) * stride, rgb, y * side * 3, side * 3);
        var decoded = new ZXing.BarcodeReaderGeneric().Decode(rgb, side, side, ZXing.RGBLuminanceSource.BitmapFormat.RGB24);
        Check(TransferLink.Parse(decoded.Text).Code == local.Code, "OfflineQrRoundTrip");
        await Reject<InvalidDataException>(() => Task.FromResult(TransferLink.Parse(local.Code.Replace("10.1.1.1", "8.8.8.8"))),
            "RejectPublicAddress");
        await Reject<InvalidDataException>(() => Task.FromResult(TransferLink.Parse(invite.Code)), "RejectLoopbackQr");
        await Reject<UnauthorizedAccessException>(() => (invite with { Secret = TransferLink.CreateSecret() }).PairAsync(default),
            "RejectWrongInvitation");
        paired = await invite.PairAsync(default);
        Check(identity?.Credential == paired.Secret && paired.Secret != invite.Secret, "PairOverTls");
        await Reject<UnauthorizedAccessException>(() => invite.PairAsync(default), "InvitationIsSingleUse");
        await Reject<UnauthorizedAccessException>(() => invite.SendAsync(folder, transcript.Revision, false, default), "InvitationCannotUpload");
        Check(!Directory.EnumerateDirectories(network).Any(), "UnauthenticatedSenderWritesNothing");
    }
    var queue = new TransferOutbox(queuePath, phone);
    var item = new TransferOutbox.Item(sessionId, transcript.Revision, false, paired.Fingerprint);
    await queue.QueueAsync(item);
    await queue.QueueAsync(item);
    await Reject<IOException>(() => queue.DeliverAsync(item, paired, default), "OfflineReceiver");
    using (var cancelled = new CancellationTokenSource())
    {
        cancelled.Cancel();
        await Reject<OperationCanceledException>(() => queue.DeliverAsync(item, paired, cancelled.Token), "InterruptedSend");
    }
    queue = new TransferOutbox(queuePath, phone);
    Check((await queue.ReadAsync()).Single() == item, "PersistPendingWithoutDuplicates");
    await Reject<UnauthorizedAccessException>(() => queue.DeliverAsync(item, paired with { Fingerprint = "other" }, default),
        "NeverRedirectQueue");
    var blocked = Path.Combine(temp.FullName, "not-a-directory");
    await File.WriteAllTextAsync(blocked, "occupied");
    using (var unavailable = Listen(blocked))
    {
        paired = paired with { ConnectPort = unavailable.ListeningPort };
        await Reject<TransferStorageException>(() => queue.DeliverAsync(item, paired, default), "NoReceiptOnStorageFailure");
        Check((await queue.ReadAsync()).Single() == item, "KeepUnconfirmedItem");
    }
    using (var restarted = Listen())
    {
        paired = paired with { ConnectPort = restarted.ListeningPort };
        await queue.DeliverAsync(item, paired, default);
        Check((await queue.ReadAsync()).Length == 0 &&
            (await storage.LoadTranscriptAsync(Directory.GetDirectories(network).Single()))?.Segments.Single() == segment,
            "AcknowledgeAfterSave");
        await paired.SendAsync(folder, transcript.Revision, false, default);
        Check(Directory.GetDirectories(network).Length == 1, "NetworkRetryIsIdempotent");
        var second = item with { Session = Guid.NewGuid(), Revision = Guid.NewGuid() };
        await queue.QueueAsync(item, second);
        Check((await queue.ReadAsync()).SequenceEqual([item, second]), "SelectMultipleTranscripts");
        var updated = item with { Audio = true };
        await queue.QueueAsync(updated);
        await queue.RemoveAsync(item);
        Check((await queue.ReadAsync()).SequenceEqual([second, updated]), "LateReceiptPreservesNewChoice");
        await Reject<InvalidDataException>(() => queue.DeliverAsync(second, paired, default), "SkipDeletedSession");
        await queue.RemoveAsync(second);
        await queue.QueueAsync(item);
        var noConnection = paired with { BindSocket = _ => throw new InvalidOperationException("Unexpected upload") };
        Check(!await queue.DeliverAsync(updated, noConnection, default) &&
            (await queue.ReadAsync()).Single() == item, "ReplacedAudioRequestCannotSend");
        var edit = transcript with { Revision = Guid.NewGuid(), Title = "Nieuwe versie" };
        await storage.SaveTranscriptAsync(folder, edit);
        await Reject<InvalidDataException>(() => queue.DeliverAsync(item, paired, default), "DoNotSendLaterEdits");
        await paired.SendAsync(folder, edit.Revision, true, default);
        var copies = Directory.GetDirectories(network);
        var changed = copies.Single(dir => File.Exists(Path.Combine(dir, names[0])));
        var original = copies.Single(dir => dir != changed);
        Check((await storage.LoadTranscriptAsync(original))?.Revision == transcript.Revision &&
            (await storage.LoadTranscriptAsync(changed))?.Revision == edit.Revision &&
            Directory.GetFiles(changed, "*.wav").Length == 2 && !Directory.EnumerateFiles(original, "*.wav").Any(),
            "ChangedRevisionIsSeparate");
        await queue.ClearAsync();
        Check(!File.Exists(queuePath) && File.Exists(Path.Combine(folder, names[0])), "ClearOnlyQueue");
        Check(!await queue.DeliverAsync(item, noConnection, default) && !File.Exists(queuePath), "ClearedRequestCannotSend");
    }
    identity = null;
    using (var replacement = Listen())
    {
        var other = replacement.Invite();
        await Reject<IOException>(() => (other with { Fingerprint = paired.Fingerprint }).PairAsync(default),
            "RejectDifferentCertificate");
        Check(identity is null, "WrongPinNeverSubmitsInvitation");
        var newPhone = await other.PairAsync(default);
        var oldCredential = newPhone with { Secret = paired.Secret };
        await Reject<UnauthorizedAccessException>(() => oldCredential.SendAsync(folder, transcript.Revision, false, default),
            "RevokedPhoneRejected");
        Check(identity?.Credential == newPhone.Secret && newPhone.Secret != paired.Secret, "FreshCredentialAfterRelink");
    }
    Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
}
finally { temp.Delete(true); }

sealed class TestClock : TimeProvider
{
    internal DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Now;
}
sealed class Incoming(byte[] data, CancellationTokenSource? cancel = null) : MemoryStream(data)
{
    public override bool CanSeek => false;
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
    {
        var read = base.ReadAsync(buffer, token);
        if (Position > 65536)
            cancel?.Cancel();
        return read;
    }
}
static class FileSystem { public static string AppDataDirectory => throw new NotSupportedException(); }
public sealed record TranscriptDocument(string Title, string Language, Guid Revision, TranscriptSegment[] Segments)
{
    public string? SpeechModelId { get; init; }
}
public sealed record DocumentDraft(Guid Id, DateTimeOffset CreatedAt, string Content);
static class DocumentWorkflow { public static bool Validate(string content) => throw new NotSupportedException(); }
