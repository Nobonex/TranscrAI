using Android.Content;
using Android.Provider;
using Uri = Android.Net.Uri;

namespace TranscrAI.Services;

internal sealed class AndroidExportFolder(Uri tree)
{
    private static ContentResolver Resolver => Platform.AppContext.ContentResolver!;
    private readonly Uri _folder = DocumentsContract.BuildDocumentUriUsingTree(tree, DocumentsContract.GetTreeDocumentId(tree))!;

    public string Name => DisplayName(_folder) ?? "Gekozen map";

    public static async Task<AndroidExportFolder?> ChooseAsync()
    {
        using var request = new Intent(Intent.ActionOpenDocumentTree);
        request.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        using var result = await ((MainActivity)Platform.CurrentActivity!).RequestAsync(request);
        return result?.Data is { } tree ? new AndroidExportFolder(tree) : null;
    }

    public async Task<string> SaveAsync(DocumentExport export, DocumentDraft draft, string name, bool replace, CancellationToken token)
    {
        var extension = Path.GetExtension(name);
        var staging = Path.Combine(FileSystem.CacheDirectory, Guid.NewGuid().ToString("N") + extension);
        try
        {
            await export.WriteAsync(draft, staging, false, token);
            return await Task.Run(async () =>
            {
                using var existing = Find(name);
                if (existing is not null && !replace)
                    throw new InvalidOperationException("bestaat al. Kies een andere naam of bevestig overschrijven.");
                if (existing is not null)
                {
                    await ReplaceAsync(existing, staging, token);
                    return existing.ToString()!;
                }

                using var document = DocumentsContract.CreateDocument(Resolver, _folder, Mime(extension), name)
                    ?? throw new IOException("De gekozen map maakt geen nieuw bestand aan.");
                try
                {
                    if (DisplayName(document) != name)
                        throw new IOException("De bestandsprovider heeft de naam gewijzigd.");
                    await CopyToDocumentAsync(staging, document, token);
                    return document.ToString()!;
                }
                catch
                {
                    try { DocumentsContract.DeleteDocument(Resolver, document); }
                    catch (Java.Lang.Exception) { }
                    throw;
                }
            }, token);
        }
        finally { File.Delete(staging); }
    }

    private static async Task ReplaceAsync(Uri document, string source, CancellationToken token)
    {
        var backup = source + ".backup";
        try
        {
            using (var original = Resolver.OpenInputStream(document) ?? throw new IOException("Bestaand bestand niet leesbaar."))
            await using (var saved = File.Create(backup))
                await original.CopyToAsync(saved, token);

            try { await CopyToDocumentAsync(source, document, token); }
            catch
            {
                try { await CopyToDocumentAsync(backup, document, CancellationToken.None); }
                catch (Exception ex) when (ex is Java.Lang.Exception or IOException or UnauthorizedAccessException)
                {
                    throw new InvalidOperationException("De bestandsprovider kon het bestaande bestand niet herstellen.", ex);
                }
                throw;
            }
        }
        finally { File.Delete(backup); }
    }

    private static async Task CopyToDocumentAsync(string source, Uri document, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await using var input = File.OpenRead(source);
        await using var target = Resolver.OpenOutputStream(document, "rwt")
            ?? throw new IOException("Het bestand is niet schrijfbaar.");
        await input.CopyToAsync(target, token);
        await target.FlushAsync(token);
    }

    public static void Open(string result, bool share, string extension)
    {
        using var intent = new Intent(share ? Intent.ActionSend : Intent.ActionView);
        using var uri = Uri.Parse(result);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        if (share)
        {
            intent.SetType(Mime(extension));
            intent.PutExtra(Intent.ExtraStream, uri);
            intent.ClipData = ClipData.NewRawUri("Document", uri);
        }
        else
        {
            intent.SetDataAndType(uri, Mime(extension));
        }
        using var chooser = Intent.CreateChooser(intent, share ? "Document delen" : "Document openen");
        Platform.CurrentActivity!.StartActivity(chooser);
    }

    private Uri? Find(string name)
    {
        using var children = DocumentsContract.BuildChildDocumentsUriUsingTree(tree, DocumentsContract.GetDocumentId(_folder));
        using var cursor = Resolver.Query(children!, [DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName],
            null, null, null) ?? throw new IOException("De gekozen map kon niet worden gelezen.");
        while (cursor.MoveToNext())
            if (string.Equals(name, cursor.GetString(1), StringComparison.OrdinalIgnoreCase))
                return DocumentsContract.BuildDocumentUriUsingTree(tree, cursor.GetString(0));
        return null;
    }

    private static string? DisplayName(Uri document)
    {
        using var cursor = Resolver.Query(document, [DocumentsContract.Document.ColumnDisplayName], null, null, null);
        return cursor?.MoveToFirst() == true ? cursor.GetString(0) : null;
    }

    private static string Mime(string extension) => extension == ".pdf"
        ? "application/pdf"
        : "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
}
