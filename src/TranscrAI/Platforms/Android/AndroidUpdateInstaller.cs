using Android.Content;
using Android.Content.PM;
using Android.Provider;
using FileProvider = AndroidX.Core.Content.FileProvider;

namespace TranscrAI;

internal static class AndroidUpdateInstaller
{
    internal static string ApkPath => Path.Combine(FileSystem.CacheDirectory, "updates", "TranscrAI.apk");

    internal static void Verify(string versionName)
    {
        var context = Android.App.Application.Context;
        var packages = context.PackageManager!;
        // Android 10 only collects archive certificates when GET_SIGNATURES is also requested.
#pragma warning disable CS0618
        const PackageInfoFlags archiveFlags = PackageInfoFlags.Signatures | PackageInfoFlags.SigningCertificates;
#pragma warning restore CS0618
        using var apk = packages.GetPackageArchiveInfo(ApkPath, archiveFlags);
        using var installed = packages.GetPackageInfo(context.PackageName!, PackageInfoFlags.SigningCertificates);
        if (apk?.PackageName != context.PackageName || apk?.VersionName != versionName ||
            apk.LongVersionCode < installed!.LongVersionCode || apk.VersionName == installed.VersionName)
            throw new InvalidDataException("Deze APK kan de geïnstalleerde versie van TranscrAI niet vervangen.");

        // Android verifies the proof of rotation before exposing the archive's signing history.
        // On Android 17 this history contains the original signer followed by the hybrid signers.
        var history = apk.SigningInfo?.GetSigningCertificateHistory();
        var current = installed.SigningInfo?.GetApkContentsSigners();
        if (current is not { Length: 1 } || current[0].ToByteArray() is not { Length: > 0 } expected ||
            history is null || !history.Any(signer => signer.ToByteArray() is { } cert && cert.AsSpan().SequenceEqual(expected)))
            throw new InvalidDataException("Deze APK is met een andere sleutel ondertekend dan de geïnstalleerde app.");
    }

    internal static async Task InstallAsync()
    {
        var activity = Platform.CurrentActivity as MainActivity ??
            throw new InvalidOperationException("Open TranscrAI opnieuw om de update te installeren.");
        if (!activity.PackageManager!.CanRequestPackageInstalls())
        {
            using var settings = new Intent(Settings.ActionManageUnknownAppSources,
                Android.Net.Uri.Parse($"package:{activity.PackageName}"));
            await activity.RequestAsync(settings);
            if (!activity.PackageManager.CanRequestPackageInstalls())
                throw new InvalidOperationException("Geef TranscrAI toestemming om deze update te installeren.");
        }

        using var file = new Java.IO.File(ApkPath);
        using var uri = FileProvider.GetUriForFile(activity, activity.PackageName + ".updates", file);
        using var install = new Intent(Intent.ActionView);
        install.SetDataAndType(uri, "application/vnd.android.package-archive");
        install.AddFlags(ActivityFlags.GrantReadUriPermission);
        // Android 10 can finish InstallStart before its staging activity opens the URI.
        // Grant the system installer access to this APK across that activity handoff.
        using var handler = activity.PackageManager.ResolveActivity(install,
            PackageInfoFlags.MatchDefaultOnly | PackageInfoFlags.MatchSystemOnly);
        var installer = handler?.ActivityInfo?.PackageName ??
            throw new InvalidOperationException("Android kan de pakketinstaller niet openen.");
        install.SetPackage(installer);
        activity.GrantUriPermission(installer, uri, ActivityFlags.GrantReadUriPermission);
        activity.StartActivity(install);
    }
}
