using Android.Content;
using Android.Provider;
using Android.Webkit;

namespace TranscrAI.Services;

internal static class AndroidAudioExport
{
    internal static Task<string?> SaveAsync(AudioExport export, CancellationToken token) =>
        SaveAsync(export.FileName, export.IsArchive ? "application/zip" :
            MimeTypeMap.Singleton?.GetMimeTypeFromExtension("wav") ?? "audio/wav", export.WriteAsync, token);

    internal static async Task<string?> SaveAsync(string fileName, string mimeType,
        Func<Stream, CancellationToken, Task> write, CancellationToken token)
    {
        if (Platform.CurrentActivity is not MainActivity activity)
            throw new InvalidOperationException("Open de opname opnieuw om te exporteren.");

        using var request = new Intent(Intent.ActionCreateDocument);
        request.AddCategory(Intent.CategoryOpenable!);
        request.SetType(mimeType);
        request.PutExtra(Intent.ExtraTitle, fileName);
        using var result = await activity.RequestAsync(request);
        using var document = result?.Data;
        if (document is null)
            return null;
        if (document.Scheme != ContentResolver.SchemeContent)
            throw new IOException("Ongeldige opslaglocatie.");

        return await Task.Run(async () =>
        {
            var resolver = Platform.AppContext.ContentResolver!;
            string? name = null;
            long? size = null;
            using (var cursor = resolver.Query(document,
                [DocumentsContract.Document.ColumnDisplayName, DocumentsContract.Document.ColumnSize], null, null, null))
            {
                if (cursor?.MoveToFirst() == true)
                {
                    name = cursor.GetString(0);
                    if (!cursor.IsNull(1))
                        size = cursor.GetLong(1);
                }
            }

            // Some document providers let the user tap an existing file in the save dialog.
            if (size is null or < 0)
                throw new InvalidOperationException("Bestandsgrootte onbekend. Kies een nieuwe naam in Downloads.");
            if (size > 0)
                throw new InvalidOperationException("Dit bestand bestaat al. Kies een nieuwe naam.");

            bool TryDelete()
            {
                try { return DocumentsContract.DeleteDocument(resolver, document); }
                catch (Exception ex) when (ex is Java.Lang.Exception or IOException or UnauthorizedAccessException)
                { return false; }
            }

            var deleted = false;
            try
            {
                token.ThrowIfCancellationRequested();
                await using var target = resolver.OpenOutputStream(document, "wt") ?? throw new IOException();
                try
                {
                    await write(target, token);
                    await target.FlushAsync(token);
                }
                catch
                {
                    // Downloads asynchronously indexes the file on close. Remove the partial
                    // document first so the indexer cannot race its deletion on Android 16.
                    deleted = TryDelete();
                    throw;
                }
                return name ?? fileName;
            }
            catch
            {
                // Other providers may require a closed stream before allowing deletion.
                if (!deleted && !TryDelete())
                    throw new InvalidOperationException($"Export afgebroken. Controleer het bestand {name ?? fileName}.");
                throw;
            }
        });
    }
}
