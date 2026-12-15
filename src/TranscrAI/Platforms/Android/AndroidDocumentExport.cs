using Android.Graphics;
using Android.Graphics.Pdf;
using Android.OS;
using Android.Text;
using PdfSharp.Fonts;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using Path = System.IO.Path;

namespace TranscrAI.Services;

public sealed partial class DocumentExport
{
    static DocumentExport() => GlobalFontSettings.FontResolver = new AndroidPdfFonts();

    public async Task<DocumentPreview> PreviewAsync(DocumentDraft draft, CancellationToken token)
    {
        var bytes = await BuildPreviewAsync(draft, token);
        return await Task.Run(() =>
        {
            var path = Path.Combine(FileSystem.CacheDirectory, Guid.NewGuid().ToString("N") + ".pdf");
            try
            {
                File.WriteAllBytes(path, bytes);
                var descriptor = ParcelFileDescriptor.Open(new Java.IO.File(path), ParcelFileMode.ReadOnly)!;
                try
                {
                    var renderer = new AndroidPdfPreview(new PdfRenderer(descriptor));
                    return new DocumentPreview(renderer.PageCount,
                        (index, ct) => Task.Run(() => renderer.Render(index), ct), renderer.Dispose);
                }
                catch { descriptor.Dispose(); throw; }
            }
            finally { File.Delete(path); }
        }, token);
    }

    private static byte[]? RenderChart(DocumentDraft draft)
    {
        var chart = draft.Content.Chart;
        if (chart is null || !CanRenderChart(draft))
            return null;

        using var bitmap = Bitmap.CreateBitmap(1000, 100 + chart.Points.Length * 54, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(bitmap);
        using var ink = new TextPaint(PaintFlags.AntiAlias) { Color = Color.Rgb(44, 38, 48), TextSize = 26 };
        using var accent = new Paint { Color = Color.Rgb(124, 54, 87) };
        canvas.DrawColor(Color.White);
        canvas.DrawText(TextUtils.Ellipsize(chart.Title, ink, 960, TextUtils.TruncateAt.End) ?? "", 20, 44, ink);
        ink.TextSize = 21;
        var maximum = Math.Max(0, (double)chart.Points.Max(point => point.Value));
        var minimum = Math.Min(0, (double)chart.Points.Min(point => point.Value));
        var scale = maximum == minimum ? 0 : 510 / (maximum - minimum);
        var baseline = 310 - (float)(minimum * scale);
        for (var index = 0; index < chart.Points.Length; index++)
        {
            var point = chart.Points[index];
            var y = 76 + index * 54;
            var width = (float)((double)point.Value * scale);
            canvas.DrawText(TextUtils.Ellipsize(point.Label, ink, 275, TextUtils.TruncateAt.End) ?? "", 20, y + 22, ink);
            canvas.DrawRect(baseline + Math.Min(0, width), y + 2, baseline + Math.Max(0, width), y + 29, accent);
            canvas.DrawText(TextUtils.Ellipsize(Value(point.Value, draft), ink, 150, TextUtils.TruncateAt.End) ?? "", 830, y + 22, ink);
        }
        canvas.DrawLine(baseline, 72, baseline, bitmap.Height - 24, ink);
        return EncodeBitmap(bitmap);
    }

    internal static byte[] EncodeBitmap(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        if (!bitmap.Compress(Bitmap.CompressFormat.Png!, 100, stream))
            throw new IOException("Het afdrukvoorbeeld kon niet worden weergegeven.");
        return stream.ToArray();
    }
}

public sealed class AndroidPdfPreview(PdfRenderer renderer) : IDisposable
{
    public uint PageCount => (uint)renderer.PageCount;

    internal byte[] Render(uint index)
    {
        try
        {
            using var page = renderer.OpenPage((int)index);
            try
            {
                const int width = 1200;
                using var bitmap = Bitmap.CreateBitmap(width, page.Height * width / page.Width, Bitmap.Config.Argb8888!)!;
                bitmap.EraseColor(Color.White);
                page.Render(bitmap, null, null, PdfRenderMode.ForDisplay);
                return DocumentExport.EncodeBitmap(bitmap);
            }
            finally { page.Close(); }
        }
        catch (Java.Lang.Exception ex)
        {
            throw new IOException("De pagina kon niet worden weergegeven.", ex);
        }
    }

    public void Dispose()
    {
        renderer.Close();
        renderer.Dispose();
    }
}

file sealed class AndroidPdfFonts : IFontResolver
{
    public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) =>
        new(bold ? "Caladea-Bold.ttf" : "Caladea-Regular.ttf", false, italic);

    public byte[] GetFont(string faceName)
    {
        using var file = Platform.AppContext.Assets!.Open(faceName);
        using var bytes = new MemoryStream();
        file.CopyTo(bytes);
        return bytes.ToArray();
    }
}
