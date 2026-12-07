using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace TranscrAI;

internal sealed record AndroidRelease(string VersionName, Uri Download, long Size, string Digest);

internal sealed class AndroidReleaseFeed(HttpClient http)
{
    private const string Repository = "Nobonex/TranscrAI";
    private const string ApkName = "TranscrAI-android-arm64-x64.apk";

    internal async Task<AndroidRelease?> CheckAsync(string installedVersion, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("TranscrAI-Android");
        using var response = await http.SendAsync(request, token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
        var release = json.RootElement;
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;

        var tag = release.GetProperty("tag_name").GetString() ?? "";
        var name = tag.StartsWith('v') ? tag[1..] : tag;
        var installed = installedVersion.Split('-', 2);
        if (!Version.TryParse(name, out var latest) || latest.Build < 0 || latest.Revision >= 0 ||
            latest.ToString() != name || !Version.TryParse(installed[0], out var current) ||
            latest < current || (latest == current && installed.Length == 1)) return null;

        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != ApkName) continue;
            var digest = asset.GetProperty("digest").GetString();
            var size = asset.GetProperty("size").GetInt64();
            if (size <= 0 || digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                !digest[7..].All(Uri.IsHexDigit)) throw new InvalidDataException("De APK-controlesom of bestandsgrootte ontbreekt.");
            return new(name, new Uri($"https://github.com/{Repository}/releases/download/{tag}/{ApkName}"), size, digest[7..]);
        }
        return null;
    }

    internal async Task DownloadAsync(AndroidRelease release, string destination, CancellationToken token)
    {
        var temporary = destination + ".part";
        try
        {
            using var response = await http.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync(token);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = File.Create(temporary))
            {
                var buffer = new byte[128 * 1024];
                int count;
                while ((count = await input.ReadAsync(buffer, token)) > 0)
                {
                    if (output.Length + count > release.Size) throw new InvalidDataException("De APK is groter dan verwacht.");
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                    hash.AppendData(buffer, 0, count);
                }
                if (output.Length != release.Size ||
                    !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("De gedownloade APK komt niet overeen met de release.");
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
