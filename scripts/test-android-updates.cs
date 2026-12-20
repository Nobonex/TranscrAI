#!/usr/bin/env dotnet
#:property PublishAot=false
#:package CommunityToolkit.Mvvm@8.4.2
#:package Semver@3.0.0
#:include ../src/TranscrAI/Platforms/Android/AndroidReleaseFeed.cs
#:include ../src/TranscrAI/Platforms/Android/AndroidUpdateViewModel.cs

using System.ComponentModel;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using TranscrAI;
using TranscrAI.ViewModels;

static void Check(bool success, string scenario)
{
    if (!success) throw new InvalidOperationException(scenario);
    Console.WriteLine($"OK: {scenario}");
}

var root = Directory.CreateTempSubdirectory("transcrai-android-");
try
{
    const string apk = "TranscrAI-android-arm64-x64.apk";
    var file = AndroidUpdateInstaller.ApkPath = Path.Combine(root.FullName, "updates", "TranscrAI.apk");
    var stable = new Asset("v1.10.0", "stable"u8.ToArray());
    var preview = new Asset("1.11.0-rc.2", "preview"u8.ToArray(), Prerelease: true);
    var releases = new Releases
    {
        Items = [
            new("v2.0.0", [], Draft: true),
            new("v1.15.0", [], Name: "releases.win.json"),
            new("v1.14.0", [], Name: "TranscrAI-android-arm64-x64-test.apk"),
            new("v1.13.0", [], State: "starter"),
            new("v1.12.0-rc.1", []), new("v1.12.0", [], Prerelease: true),
            new("v1.11.0+build", []), new("bad-version", []),
            preview, new("v1.9.9", "older"u8.ToArray()), stable
        ]
    };
    using var http = new HttpClient(releases);
    var feed = new AndroidReleaseFeed(http);
    var selected = await feed.CheckAsync("1.9.0", false, default);
    Check(selected is { VersionName: "1.10.0", Size: 6, IsRollback: false } &&
        selected.Download.AbsoluteUri == $"https://github.com/Nobonex/TranscrAI/releases/download/v1.10.0/{apk}" &&
        selected.Digest.Equals(Convert.ToHexString(SHA256.HashData(stable.Content)), StringComparison.OrdinalIgnoreCase),
        "SelectNewestStableUniversalApk");
    Check(await feed.CheckAsync("1.10.0", false, default) is null &&
        await feed.CheckAsync("1.12.0", true, default) is null, "NeverReinstallOrDowngradeStable");
    Check(await feed.CheckAsync("1.10.0", true, default) is { VersionName: "1.11.0-rc.2", IsRollback: false } &&
        await feed.CheckAsync("1.11.0-rc.2", false, default) is { VersionName: "1.10.0", IsRollback: true },
        "PrereleaseAndReturnToStable");
    using var paged = new HttpClient(new Releases
    {
        Items = [.. Enumerable.Repeat(new Asset("v2.0.0", [], Name: "windows.msi"), 100), stable]
    });
    Check(await new AndroidReleaseFeed(paged).CheckAsync("1.0.0", false, default) == selected,
        "FindAndroidReleaseAfterWindowsOnlyPage");
    using var noAndroid = new HttpClient(new Releases { Items = [new("v1.14.0", [], Name: "releases.win.json")] });
    Check(await new AndroidReleaseFeed(noAndroid).CheckAsync("1.0.0", true, default) is null,
        "SkipWindowsOnlyFeed");
    try
    {
        await feed.CheckAsync("unknown", false, default);
        throw new InvalidOperationException("RejectUnrecognizedInstallation");
    }
    catch (InvalidDataException) { Console.WriteLine("OK: RejectUnrecognizedInstallation"); }

    foreach (var (bad, scenario) in new (Asset, string)[]
    {
        (stable with { OmitDigest = true }, "RejectMissingDigest"),
        (stable with { Digest = "" }, "RejectEmptyDigest"),
        (stable with { Digest = "sha256:" + new string('z', 64) }, "RejectInvalidDigest"),
        (stable with { Content = [] }, "RejectEmptyApk")
    })
    {
        using var malformed = new HttpClient(new Releases { Items = [bad] });
        try
        {
            await new AndroidReleaseFeed(malformed).CheckAsync("1.0.0", false, default);
            throw new InvalidOperationException(scenario);
        }
        catch (InvalidDataException) { Console.WriteLine($"OK: {scenario}"); }
    }

    var network = new Releases { Items = [new("v1.10.0", new byte[2 * 1024 * 1024])] };
    using var networkHttp = new HttpClient(network);
    var networkFeed = new AndroidReleaseFeed(networkHttp);
    var large = await networkFeed.CheckAsync("1.9.0", false, default);
    var interruptedPath = Path.Combine(root.FullName, "interrupted.apk");
    var transferred = await networkFeed.DownloadAsync(large!, interruptedPath,
        () => !File.Exists(interruptedPath + ".part") || new FileInfo(interruptedPath + ".part").Length == 0, default);
    Check(!transferred && !File.Exists(interruptedPath) && !File.Exists(interruptedPath + ".part") &&
        network.Downloads.SequenceEqual(["v1.10.0"]), "DiscardPartialDownloadOnMeteredHandoff");

    var clock = new TestClock();
    var capture = new RecordingCaptureViewModel();
    var updates = new AndroidUpdateViewModel(http, capture, clock);
    var initialChecks = releases.Checks;
    await updates.CheckWhenActiveAsync();
    Check(updates.Downloaded && updates.Available && updates.ActionLabel == "Update installeren" &&
        updates.Status == "Versie 1.10.0 staat klaar voor installatie." && updates.VersionLabel == "Geïnstalleerd: 1.9.0" &&
        File.ReadAllBytes(file).SequenceEqual(stable.Content) && releases.Downloads.SequenceEqual(["v1.10.0"]) &&
        AndroidUpdateInstaller.Verified.SequenceEqual(["1.10.0"]) && AndroidUpdateInstaller.Starts == 0,
        "AutoStageWithoutLaunchingInstaller");
    clock.Advance(TimeSpan.FromHours(6) - TimeSpan.FromSeconds(1));
    await updates.CheckWhenActiveAsync();
    Check(releases.Checks == initialChecks + 1, "ThrottleChecksOnResume");
    clock.Advance(TimeSpan.FromSeconds(1));
    await updates.CheckWhenActiveAsync();
    Check(releases.Checks == initialChecks + 2 && releases.Downloads.Count == 1 && updates.Downloaded,
        "RecheckAfterSixHours");
    AndroidUpdateInstaller.IsUnmetered = false;
    updates = new AndroidUpdateViewModel(http, capture, clock);
    await updates.CheckWhenActiveAsync();
    Check(updates.Downloaded && releases.Downloads.Count == 1 && AndroidUpdateInstaller.Verified.Count == 3,
        "ReverifyCacheAfterRestart");
    AndroidUpdateInstaller.OnPermission = () => File.WriteAllBytes(file, "broken"u8.ToArray());
    await updates.ApplyCommand.ExecuteAsync(null);
    AndroidUpdateInstaller.OnPermission = null;
    Check(!updates.Downloaded && !File.Exists(file) && releases.Downloads.Count == 1 &&
        AndroidUpdateInstaller.Starts == 0, "RejectModifiedCacheBeforeInstall");
    await updates.CheckCommand.ExecuteAsync(null);
    Check(updates.Available && updates.ActionLabel == "Update downloaden" &&
        updates.Status == "Update naar 1.10.0 beschikbaar" && releases.Downloads.Count == 1,
        "MeteredConnectionWaitsForConsent");
    await updates.ApplyCommand.ExecuteAsync(null);
    Check(updates.Downloaded && File.ReadAllBytes(file).SequenceEqual(stable.Content) &&
        releases.Downloads.Count == 2 && AndroidUpdateInstaller.Starts == 0,
        "ManualDownloadOnMeteredConnection");
    AndroidUpdateInstaller.OnPermission = () => throw new InvalidOperationException("Geen toestemming.");
    await updates.ApplyCommand.ExecuteAsync(null);
    Check(updates is { Downloaded: true, Busy: false, Status: "Geen toestemming." } &&
        updates.ApplyCommand.CanExecute(null) && File.ReadAllBytes(file).SequenceEqual(stable.Content) &&
        AndroidUpdateInstaller.Starts == 0, "KeepVerifiedDownloadWhenPermissionDenied");
    AndroidUpdateInstaller.OnPermission = null;
    capture.HasOpenRecording = true;
    await updates.ApplyCommand.ExecuteAsync(null);
    Check(!updates.ApplyCommand.CanExecute(null) && AndroidUpdateInstaller.Starts == 0, "NeverInstallDuringRecording");
    var beforeRecording = releases.Checks;
    clock.Advance(TimeSpan.FromHours(6));
    await updates.CheckWhenActiveAsync();
    await updates.CheckCommand.ExecuteAsync(null);
    updates.IncludePrereleases = true;
    Check(!updates.CanChangeChannel && !updates.IncludePrereleases && !updates.CheckCommand.CanExecute(null) &&
        releases.Checks == beforeRecording, "DeferChecksDuringRecording");
    capture.HasOpenRecording = false;
    capture.Busy = true;
    await updates.ApplyCommand.ExecuteAsync(null);
    Check(!updates.ApplyCommand.CanExecute(null) && AndroidUpdateInstaller.Starts == 0, "NeverInstallWhileFinishing");
    capture.Busy = false;
    AndroidUpdateInstaller.OnPermission = () => capture.HasOpenRecording = true;
    await updates.ApplyCommand.ExecuteAsync(null);
    Check(updates.Downloaded && !updates.Busy && AndroidUpdateInstaller.Starts == 0,
        "CancelInstallIfRecordingStartsDuringPermission");
    AndroidUpdateInstaller.OnPermission = null;
    capture.HasOpenRecording = false;
    var beforeInstall = AndroidUpdateInstaller.Verified.Count;
    await updates.ApplyCommand.ExecuteAsync(null);
    Check(AndroidUpdateInstaller.Starts == 1 && AndroidUpdateInstaller.Verified.Count == beforeInstall + 1 &&
        AndroidUpdateInstaller.Verified.Last() == "1.10.0" &&
        updates.Status == "Bevestig de update in het Android-installatievenster.", "OpenInstallerOnlyOnRequest");

    AndroidUpdateInstaller.IsUnmetered = true;
    updates.IncludePrereleases = true;
    await updates.CheckCommand.ExecutionTask!;
    Check(updates.Downloaded && File.ReadAllBytes(file).SequenceEqual(preview.Content) &&
        new AndroidUpdateViewModel(http, capture).IncludePrereleases &&
        releases.Downloads.Last() == "1.11.0-rc.2", "ReplaceStableCacheOnOptIn");
    AppInfo.VersionString = "1.11.0-rc.2";
    updates.IncludePrereleases = false;
    await updates.CheckCommand.ExecutionTask!;
    Check(!File.Exists(file) && !updates.Downloaded && updates.Notice == "Terug naar stabiele versie 1.10.0" &&
        releases.Downloads.Count == 3, "DiscardPreviewWithoutAutomaticRollback");

    AppInfo.VersionString = "1.9.0";
    foreach (var (bytes, scenario) in new (byte[], string)[]
    {
        ("bad"u8.ToArray(), "RejectTruncatedApk"),
        ("stable+"u8.ToArray(), "RejectOversizeApk"),
        ("tamper"u8.ToArray(), "RejectChecksumMismatch")
    })
    {
        releases.Substitute = bytes;
        await updates.CheckCommand.ExecuteAsync(null);
        Check(!updates.Downloaded && !File.Exists(file) && !File.Exists(file + ".part") &&
            updates.ApplyCommand.CanExecute(null) && AndroidUpdateInstaller.Starts == 1, scenario);
    }
    releases.Substitute = null;
    AndroidUpdateInstaller.RejectSigner = true;
    await updates.ApplyCommand.ExecuteAsync(null);
    Check(!updates.Available && !updates.Downloaded && !updates.ApplyCommand.CanExecute(null) &&
        !File.Exists(file) && updates.Status == "Andere ondertekening." &&
        AndroidUpdateInstaller.Starts == 1, "RejectDifferentSigner");
    await updates.CheckCommand.ExecuteAsync(null);
    Check(!updates.Available && updates.Status == "Andere ondertekening." && !File.Exists(file) &&
        AndroidUpdateInstaller.Starts == 1, "HideRejectedAutomaticDownload");
    AndroidUpdateInstaller.RejectSigner = false;
    clock.Advance(TimeSpan.FromMinutes(15));
    releases.BlockDownload = new(TaskCreationOptions.RunContinuationsAsynchronously);
    var pending = updates.CheckWhenActiveAsync();
    await releases.BlockDownload.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Check(!updates.CanChangeChannel && !updates.ApplyCommand.CanExecute(null), "BusyWhileDownloading");
    capture.HasOpenRecording = true;
    await pending.WaitAsync(TimeSpan.FromSeconds(5));
    Check(!updates.Busy && !updates.Downloaded && !File.Exists(file) && !File.Exists(file + ".part"),
        "InterruptDownloadForRecording");
    capture.HasOpenRecording = false;
    releases.BlockDownload = null;
    releases.Offline = true;
    await updates.CheckCommand.ExecuteAsync(null);
    Check(!updates.Busy && updates.CheckCommand.CanExecute(null) &&
        updates.Status == "Controleren op updates is mislukt. Probeer het later opnieuw.",
        "RecoverableNetworkError");
    releases.Offline = false;
    var beforeRetry = releases.Checks;
    clock.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
    await updates.CheckWhenActiveAsync();
    Check(releases.Checks == beforeRetry && !updates.Downloaded, "WaitBeforeRetryingNetworkError");
    clock.Advance(TimeSpan.FromSeconds(1));
    await updates.CheckWhenActiveAsync();
    Check(updates.Downloaded && File.ReadAllBytes(file).SequenceEqual(stable.Content) &&
        AndroidUpdateInstaller.Starts == 1, "RetryAfterNetworkError");
    AppInfo.VersionString = "1.10.0";
    await updates.CheckCommand.ExecuteAsync(null);
    Check(!updates.Available && !updates.Downloaded && !File.Exists(file) &&
        !updates.ApplyCommand.CanExecute(null) && updates.Status == "Geen update beschikbaar.", "ClearInstalledUpdate");
    AppInfo.VersionString = "1.11.0-rc.2";
    await updates.CheckCommand.ExecuteAsync(null);
    var beforeRollback = releases.Downloads.Count;
    await updates.ApplyCommand.ExecuteAsync(null);
    Check(releases.Downloads.Count == beforeRollback + 1 && releases.Downloads.Last() == "v1.10.0" &&
        updates.Downloaded && File.ReadAllBytes(file).SequenceEqual(stable.Content) &&
        AndroidUpdateInstaller.Starts == 1, "DownloadRollbackOnlyOnRequest");
    await updates.ApplyCommand.ExecuteAsync(null);
    Check(AndroidUpdateInstaller.Starts == 2 && AndroidUpdateInstaller.Verified.Last() == "1.10.0",
        "InstallStableAfterExplicitRollback");
}
finally { root.Delete(true); }

internal sealed record Asset(string Tag, byte[] Content, bool Prerelease = false, bool Draft = false,
    string Name = "TranscrAI-android-arm64-x64.apk", string State = "uploaded", string? Digest = null, bool OmitDigest = false);

internal sealed class Releases : HttpMessageHandler
{
    public required Asset[] Items { get; init; }
    public List<string> Downloads { get; } = [];
    public int Checks { get; private set; }
    public byte[]? Substitute { get; set; }
    public TaskCompletionSource? BlockDownload { get; set; }
    public bool Offline { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (Offline) throw new HttpRequestException("Offline");
        var uri = request.RequestUri!.AbsoluteUri;
        const string api = "https://api.github.com/repos/Nobonex/TranscrAI/releases?per_page=100&page=";
        if (request.Headers.UserAgent.ToString() != "TranscrAI-Android")
            return new(HttpStatusCode.Forbidden);
        if (uri.StartsWith(api, StringComparison.Ordinal))
        {
            Checks++;
            var page = int.Parse(uri[api.Length..]);
            var entries = Items.Skip((page - 1) * 100).Take(100).Select(item =>
            {
                var asset = new Dictionary<string, object>
                {
                    ["name"] = item.Name, ["state"] = item.State, ["size"] = item.Content.Length
                };
                if (!item.OmitDigest)
                    asset["digest"] = item.Digest ?? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(item.Content));
                return new { tag_name = item.Tag, draft = item.Draft, prerelease = item.Prerelease, assets = new[] { asset } };
            });
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(entries)) };
        }
        var asset = Items.Single(item =>
            uri == $"https://github.com/Nobonex/TranscrAI/releases/download/{item.Tag}/{item.Name}");
        Downloads.Add(asset.Tag);
        if (BlockDownload is { } blocked)
        {
            blocked.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        }
        return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Substitute ?? asset.Content) };
    }
}

internal sealed class TestClock : TimeProvider
{
    private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan value) => _now += value;
}

internal static class AppInfo
{
    internal static string VersionString { get; set; } = "1.9.0";
}

internal sealed class Preferences
{
    internal static Preferences Default { get; } = new();
    private readonly Dictionary<string, bool> _values = [];
    internal bool Get(string name, bool fallback) => _values.GetValueOrDefault(name, fallback);
    internal void Set(string name, bool value) => _values[name] = value;
}

internal static class AndroidUpdateInstaller
{
    internal static string ApkPath { get; set; } = "";
    internal static bool IsUnmetered { get; set; } = true;
    internal static bool RejectSigner { get; set; }
    internal static List<string> Verified { get; } = [];
    internal static int Starts { get; private set; }
    internal static string? GetValidationError(string version)
    {
        if (RejectSigner) return "Andere ondertekening.";
        Verified.Add(version);
        return null;
    }
    internal static Action? OnPermission { get; set; }
    internal static Task RequestPermissionAsync()
    {
        OnPermission?.Invoke();
        return Task.CompletedTask;
    }
    internal static void Install() => Starts++;
}

namespace TranscrAI.ViewModels
{
    internal sealed class RecordingCaptureViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public bool HasOpenRecording
        {
            get;
            set { field = value; PropertyChanged?.Invoke(this, new(nameof(HasOpenRecording))); }
        }
        public bool Busy
        {
            get;
            set { field = value; PropertyChanged?.Invoke(this, new(nameof(Busy))); }
        }
    }
}
