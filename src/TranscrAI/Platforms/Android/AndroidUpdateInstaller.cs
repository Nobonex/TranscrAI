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
        using var apk = packages.GetPackageArchiveInfo(ApkPath, PackageInfoFlags.SigningCertificates);
        using var installed = packages.GetPackageInfo(context.PackageName!, PackageInfoFlags.SigningCertificates);
        if (apk?.PackageName != context.PackageName || apk?.VersionName != versionName ||
            apk.LongVersionCode <= installed!.LongVersionCode)
            throw new InvalidDataException("Deze APK is geen nieuwere versie van TranscrAI.");

        var signers = apk.SigningInfo?.GetApkContentsSigners();
        var current = installed.SigningInfo?.GetApkContentsSigners();
        if (signers is not { Length: 1 } || current is not { Length: 1 } || !signers[0].Equals(current[0]))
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
        activity.StartActivity(install);
    }
}
