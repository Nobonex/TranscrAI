#!/usr/bin/env dotnet
#:property PublishAot=false
#:package CommunityToolkit.Mvvm@8.4.2
#:package Velopack@1.2.161
#:include ../src/TranscrAI/Platforms/Windows/WindowsUpdateViewModel.cs

using System.Security.Cryptography;
using System.Text.Json;
using TranscrAI.ViewModels;
using Velopack.Locators;
using Velopack.Sources;

static void Check(bool success, string scenario)
{
    if (!success) throw new InvalidOperationException(scenario);
    Console.WriteLine($"OK: {scenario}");
}

var root = Directory.CreateTempSubdirectory("transcrai-updates-");
try
{
    var feed = new Releases();
    var preferences = new IPreferences();
    var stable = new Installation(root.CreateSubdirectory("stable").FullName, "1.0.0");
    var updates = new WindowsUpdateViewModel(preferences, stable, feed);
    await updates.CheckCommand.ExecuteAsync(null);
    Check(feed.Downloads.SequenceEqual(["1.1.0"]) && stable.Starts.Count == 0, "Stage stable without interrupting the app");
    updates.OnClosing();
    updates.OnClosing();
    var command = stable.Starts.Single();
    Check(command.Contains("--waitPid") && command.Contains("--norestart") &&
        command.Contains(Path.Combine(stable.PackagesDir!, "TranscrAI-1.1.0-full.nupkg")), "Apply once after exit");

    var preview = new Installation(root.CreateSubdirectory("preview").FullName, "1.1.0");
    updates = new WindowsUpdateViewModel(preferences, preview, feed);
    updates.IncludePrereleases = true;
    await updates.CheckCommand.ExecutionTask!;
    Check(feed.Downloads.SequenceEqual(["1.1.0", "1.2.0-rc.1"]) &&
        new WindowsUpdateViewModel(preferences, preview, feed).IncludePrereleases, "Remember prerelease opt-in");
    updates.IncludePrereleases = false;
    await updates.CheckCommand.ExecutionTask!;
    updates.OnClosing();
    Check(preview.Starts.Count == 0 && feed.Downloads.Count == 2, "Discard staged prerelease on opt-out");

    var rollback = new Installation(root.CreateSubdirectory("rollback").FullName, "1.2.0-rc.1");
    updates = new WindowsUpdateViewModel(preferences, rollback, feed);
    await updates.CheckCommand.ExecuteAsync(null);
    updates.OnClosing();
    Check(rollback.Starts.Single().Contains(Path.Combine(rollback.PackagesDir!, "TranscrAI-1.1.0-full.nupkg")),
        "Return from prerelease to stable");

    var newer = new Installation(root.CreateSubdirectory("newer").FullName, "2.0.0");
    updates = new WindowsUpdateViewModel(preferences, newer, feed);
    await updates.CheckCommand.ExecuteAsync(null);
    updates.OnClosing();
    Check(newer.Starts.Count == 0 && feed.Downloads.Count == 3, "Never downgrade stable");

    var broken = new Installation(root.CreateSubdirectory("broken").FullName, "1.0.0");
    updates = new WindowsUpdateViewModel(preferences, broken, new Releases { Corrupt = true });
    await updates.CheckCommand.ExecuteAsync(null);
    Check(updates.CheckCommand.CanExecute(null) && updates.Status.Contains("mislukt"), "Allow retry after checksum failure");
    updates.OnClosing();
    Check(broken.Starts.Count == 0, "Never apply a corrupt package");
}
finally { root.Delete(true); }

public sealed class IPreferences
{
    private readonly Dictionary<string, bool> _values = [];
    public bool ContainsKey(string key) => _values.ContainsKey(key);
    public bool Get(string key, bool fallback) => _values.GetValueOrDefault(key, fallback);
    public void Set(string key, bool value) => _values[key] = value;
}

// Use the real UpdateManager and GithubSource, intercepting only HTTP and the updater process.
internal sealed class Installation : TestVelopackLocator, IVelopackLocator, IProcessImpl
{
    public List<string[]> Starts { get; } = [];
    public Installation(string path, string version)
        : base("TranscrAI", version, path, path, path, Path.Combine(path, "Update.exe"), "win")
    {
        File.WriteAllBytes(UpdateExePath!, []);
    }

    IProcessImpl IVelopackLocator.Process => this;
    uint IProcessImpl.GetCurrentProcessId() => 123;
    void IProcessImpl.StartProcess(string exePath, IEnumerable<string> args, string workDir, bool showWindow) =>
        Starts.Add(args.ToArray());
}

internal sealed class Releases : IFileDownloader
{
    private static readonly byte[] Package = "test package"u8.ToArray();
    public bool Corrupt { get; init; }
    public List<string> Downloads { get; } = [];

    public Task<string> DownloadString(string url, IDictionary<string, string>? headers, double timeout)
    {
        if (!url.StartsWith("https://api.github.com/repos/Nobonex/TranscrAI/releases?"))
            throw new InvalidOperationException(url);
        return Task.FromResult(JsonSerializer.Serialize(new[] { "1.2.0-rc.1", "1.1.0" }.Select(version => new
        {
            prerelease = version.Contains('-'),
            assets = new[] { "releases.win.json", $"TranscrAI-{version}-full.nupkg" }
                .Select(name => new { name, browser_download_url = $"https://example.test/{version}/{name}" })
        })));
    }

    public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers, double timeout)
    {
        var version = new Uri(url).Segments[1].TrimEnd('/');
        return Task.FromResult(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Assets = new[] { new {
                PackageId = "TranscrAI", Version = version, Type = "Full", FileName = $"TranscrAI-{version}-full.nupkg",
                Size = Package.Length, SHA256 = Convert.ToHexString(SHA256.HashData(Package))
            } }
        }));
    }

    public Task DownloadFile(string url, string targetFile, Action<int> progress,
        IDictionary<string, string>? headers, double timeout, CancellationToken cancelToken)
    {
        Downloads.Add(new Uri(url).Segments[1].TrimEnd('/'));
        return File.WriteAllBytesAsync(targetFile, Corrupt ? new byte[Package.Length] : Package, cancelToken);
    }
}
