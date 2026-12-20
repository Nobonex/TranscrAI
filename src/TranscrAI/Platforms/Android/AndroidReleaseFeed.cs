using Semver;
using System.Security.Cryptography;
using System.Text.Json;

namespace TranscrAI;

internal sealed record AndroidRelease(string VersionName, Uri Download, long Size, string Digest, bool IsRollback);

internal sealed class AndroidReleaseFeed(HttpClient http)
{
    private const string Repository = "Nobonex/TranscrAI";
    private const string ApkName = "TranscrAI-android-arm64-x64.apk";

    internal async Task<AndroidRelease?> CheckAsync(string installedVersion, bool includePrereleases, CancellationToken token)
    {
        if (!SemVersion.TryParse(installedVersion, SemVersionStyles.Strict, out var installed))
            throw new InvalidDataException("De geïnstalleerde versie is niet herkenbaar.");

        AndroidRelease? best = null;
        SemVersion? bestVersion = null;
        for (var page = 1; ; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.github.com/repos/{Repository}/releases?per_page=100&page={page}");
            request.Headers.UserAgent.ParseAdd("TranscrAI-Android");
            using var response = await http.SendAsync(request, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
            foreach (var release in json.RootElement.EnumerateArray())
            {
                if (release.GetProperty("draft").GetBoolean()) continue;
                var prerelease = release.GetProperty("prerelease").GetBoolean();
                if (prerelease && !includePrereleases) continue;

                var tag = release.GetProperty("tag_name").GetString() ?? "";
                var name = tag.StartsWith('v') ? tag[1..] : tag;
                if (!SemVersion.TryParse(name, SemVersionStyles.Strict, out var version) ||
                    version.Metadata.Length > 0 || version.IsPrerelease != prerelease ||
                    (bestVersion != null && version.ComparePrecedenceTo(bestVersion) <= 0)) continue;
                var order = version.ComparePrecedenceTo(installed);
                var rollback = order < 0 && installed.IsPrerelease && !includePrereleases;
                if (order <= 0 && !rollback) continue;
                if (ReadApk(release, tag, name, rollback) is { } apk)
                {
                    bestVersion = version;
                    best = apk;
                }
            }
            if (json.RootElement.GetArrayLength() < 100) return best;
        }
    }

    private static AndroidRelease? ReadApk(JsonElement release, string tag, string name, bool rollback)
    {
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != ApkName ||
                asset.GetProperty("state").GetString() != "uploaded") continue;
            var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
            var size = asset.GetProperty("size").GetInt64();
            if (size <= 0 || digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                !digest[7..].All(Uri.IsHexDigit)) throw new InvalidDataException("De APK-controlesom of bestandsgrootte ontbreekt.");
            return new(name, new Uri($"https://github.com/{Repository}/releases/download/{tag}/{ApkName}"),
                size, digest[7..], rollback);
        }
        return null;
    }

    internal static async Task<bool> MatchesAsync(AndroidRelease release, string path, CancellationToken token)
    {
        if (!File.Exists(path)) return false;
        await using var file = File.OpenRead(path);
        if (file.Length != release.Size) return false;
        var digest = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
        return Convert.ToHexString(digest).Equals(release.Digest, StringComparison.OrdinalIgnoreCase);
    }

    internal async Task<bool> DownloadAsync(AndroidRelease release, string destination,
        Func<bool> canDownload, CancellationToken token)
    {
        var temporary = destination + ".part";
        try
        {
            if (!canDownload()) return false;
            using var request = new HttpRequestMessage(HttpMethod.Get, release.Download);
            request.Headers.UserAgent.ParseAdd("TranscrAI-Android");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync(token);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = File.Create(temporary))
            {
                var buffer = new byte[128 * 1024];
                // A download can outlive the Wi-Fi connection that started it.
                long nextNetworkCheck = 0;
                int count;
                while ((count = await input.ReadAsync(buffer, token)) > 0)
                {
                    if (output.Length >= nextNetworkCheck)
                    {
                        if (!canDownload()) return false;
                        nextNetworkCheck = output.Length + 1024 * 1024;
                    }
                    if (output.Length + count > release.Size) throw new InvalidDataException("De APK is groter dan verwacht.");
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                    hash.AppendData(buffer, 0, count);
                }
                if (output.Length != release.Size ||
                    !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("De gedownloade APK komt niet overeen met de release.");
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            return true;
        }
        finally { File.Delete(temporary); }
    }
}
