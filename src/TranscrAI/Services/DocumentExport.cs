using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;
#if WINDOWS
using System.Drawing;
using Windows.Data.Pdf;
using Windows.Storage.Streams;
using Font = System.Drawing.Font;
using ImageFormat = System.Drawing.Imaging.ImageFormat;
#endif

namespace TranscrAI.Services;

public sealed partial class DocumentExport
{
    private static readonly CultureInfo Dutch = CultureInfo.GetCultureInfo("nl-NL");

#if WINDOWS
    static DocumentExport() => GlobalFontSettings.UseWindowsFontsUnderWindows = true;
#endif

    public Task WriteAsync(DocumentDraft draft, string path, bool replace, CancellationToken token = default) =>
        Task.Run(() =>
        {
            if (!draft.Approved || !DocumentWorkflow.Validate(draft.Content) || !CanRenderChart(draft))
                throw new InvalidOperationException("Controleer het document en de grafiek eerst.");
            var pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var chart = RenderChart(draft);
                token.ThrowIfCancellationRequested();
                if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                    WritePdf(draft, pending, chart);
                else if (Path.GetExtension(path).Equals(".docx", StringComparison.OrdinalIgnoreCase))
                    WriteWord(draft, pending, chart);
                else
                    throw new ArgumentException("Kies Word of PDF.", nameof(path));
                token.ThrowIfCancellationRequested();
                File.Move(pending, path, overwrite: replace);
            }
            finally { File.Delete(pending); }
        }, token);

    private static Task<byte[]> BuildPreviewAsync(DocumentDraft draft, CancellationToken token) => Task.Run(() =>
    {
        using var document = BuildPdf(draft, RenderChart(draft));
        using var bytes = new MemoryStream();
        document.Save(bytes, closeStream: false);
        return bytes.ToArray();
    }, token);

#if WINDOWS
    public async Task<PdfDocument> PreviewAsync(DocumentDraft draft, CancellationToken token)
    {
        var pdf = await BuildPreviewAsync(draft, token);
        using var stream = new InMemoryRandomAccessStream();
        using var writer = new DataWriter(stream);
        writer.WriteBytes(pdf);
        await writer.StoreAsync().AsTask(token);
        writer.DetachStream();
        stream.Seek(0);
        return await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(stream).AsTask(token);
    }

    public static async Task<byte[]> PageAsync(PdfDocument document, uint index, CancellationToken token)
    {
        using var page = document.GetPage(index);
        using var image = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(image, new PdfPageRenderOptions { DestinationWidth = 1200 }).AsTask(token);
        image.Seek(0);
        using var bytes = new MemoryStream();
        using var stream = image.AsStreamForRead();
        await stream.CopyToAsync(bytes, token);
        return bytes.ToArray();
    }
#endif

    public static bool CanRenderChart(DocumentDraft draft) => draft.Content.Chart is null ||
        (draft.ChartSources?.Length == draft.Content.Chart.Points.Length &&
            draft.ChartSources.All(source => !string.IsNullOrWhiteSpace(source)));

    private static string Value(decimal number, DocumentDraft draft) =>
        number.ToString("G29", draft.Language == "nl" ? Dutch : CultureInfo.InvariantCulture);

#if WINDOWS
    private static byte[]? RenderChart(DocumentDraft draft)
    {
        var chart = draft.Content.Chart;
        if (chart is null || !CanRenderChart(draft))
            return null;

        using var bitmap = new Bitmap(1000, 100 + chart.Points.Length * 54);
        using var graphics = Graphics.FromImage(bitmap);
        using var title = new Font("Arial", 26, FontStyle.Bold);
        using var label = new Font("Arial", 18);
        using var fill = new SolidBrush(System.Drawing.Color.FromArgb(124, 54, 87));
        using var ink = new SolidBrush(System.Drawing.Color.FromArgb(44, 38, 48));
        using var clip = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        graphics.Clear(System.Drawing.Color.White);
        graphics.DrawString(chart.Title, title, ink, new RectangleF(20, 12, 960, 50), clip);
        var maximum = Math.Max(0, (double)chart.Points.Max(point => point.Value));
        var minimum = Math.Min(0, (double)chart.Points.Min(point => point.Value));
        var scale = maximum == minimum ? 0 : 510 / (maximum - minimum);
        var baseline = 310 - (float)(minimum * scale);
        for (var index = 0; index < chart.Points.Length; index++)
        {
            var point = chart.Points[index];
            var y = 76 + index * 54;
            var width = (float)((double)point.Value * scale);
            graphics.DrawString(point.Label, label, ink, new RectangleF(20, y, 275, 35), clip);
            graphics.FillRectangle(fill, baseline + Math.Min(0, width), y + 2, Math.Abs(width), 27);
            graphics.DrawString(Value(point.Value, draft), label, ink, new RectangleF(830, y, 150, 35), clip);
        }
        using var axis = new Pen(ink, 1);
        graphics.DrawLine(axis, baseline, 72, baseline, bitmap.Height - 24);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }
#endif

    private static void WritePdf(DocumentDraft draft, string path, byte[]? chart)
    {
        using var document = BuildPdf(draft, chart);
        document.Save(path);
    }

    private static PdfSharp.Pdf.PdfDocument BuildPdf(DocumentDraft draft, byte[]? chart)
    {
        var doc = new Document();
        doc.Info.Title = draft.Content.Title;
        doc.Styles[StyleNames.Normal]!.Font.Name = "Times New Roman";
        doc.Styles[StyleNames.Normal]!.Font.Size = 11;
        doc.Styles[StyleNames.Normal]!.ParagraphFormat.SpaceAfter = Unit.FromPoint(7);
        var section = doc.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = Unit.FromCentimeter(2);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(2);
        section.PageSetup.LeftMargin = Unit.FromCentimeter(2);
        section.PageSetup.RightMargin = Unit.FromCentimeter(2);
        var title = section.AddParagraph(draft.Content.Title, StyleNames.Heading1);
        title.Format.Font.Size = 24;
        foreach (var paragraph in draft.Content.Sections)
        {
            section.AddParagraph(paragraph.Heading, StyleNames.Heading2);
            section.AddParagraph(paragraph.Text);
        }
        if (draft.Content.Actions.Length > 0)
        {
            section.AddParagraph(draft.Language == "en" ? "Action items" : "Actiepunten", StyleNames.Heading2);
            foreach (var action in draft.Content.Actions)
                section.AddParagraph(ActionText(action));
        }
        foreach (var data in draft.Content.Tables)
        {
            if (!string.IsNullOrEmpty(data.Title))
                section.AddParagraph(data.Title, StyleNames.Heading2);
            AddPdfTable(section, data.Columns, data.Rows);
        }
        if (chart is not null)
        {
            var image = section.AddImage("base64:" + Convert.ToBase64String(chart));
            image.Width = Unit.FromCentimeter(17);
            image.LockAspectRatio = true;
            AddPdfTable(section, ChartHeadings(draft), ChartRows(draft));
        }
        else if (draft.Content.Chart is not null)
            section.AddParagraph(draft.Language == "en" ? "Chart: source verification needed." : "Grafiek: broncontrole vereist.");

        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.Alignment = ParagraphAlignment.Center;
        footer.AddPageField();
        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        return renderer.PdfDocument;
    }

    private static void AddPdfTable(Section section, string[] headings, string[][] rows)
    {
        var table = section.AddTable();
        table.Borders.Width = Unit.FromPoint(.4);
        table.Borders.Color = MigraDoc.DocumentObjectModel.Color.FromRgb(207, 195, 205);
        foreach (var heading in headings)
            table.AddColumn(Unit.FromCentimeter(17d / headings.Length));
        foreach (var values in rows.Prepend(headings))
        {
            var row = table.AddRow();
            row.HeadingFormat = ReferenceEquals(values, headings);
            row.Format.Font.Bold = row.HeadingFormat;
            for (var column = 0; column < values.Length; column++)
                row.Cells[column].AddParagraph(values[column]);
        }
        section.AddParagraph();
    }

    private static void WriteWord(DocumentDraft draft, string path, byte[]? chart)
    {
        using var document = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var part = document.AddMainDocumentPart();
        var body = new W.Body();
        part.Document = new W.Document(body);
        body.Append(Paragraph(draft.Content.Title, 48, bold: true));
        foreach (var paragraph in draft.Content.Sections)
        {
            body.Append(Paragraph(paragraph.Heading, 28, bold: true), Paragraph(paragraph.Text));
        }
        if (draft.Content.Actions.Length > 0)
        {
            body.Append(Paragraph(draft.Language == "en" ? "Action items" : "Actiepunten", 28, bold: true));
            foreach (var action in draft.Content.Actions)
                body.Append(Paragraph(ActionText(action)));
        }
        foreach (var data in draft.Content.Tables)
        {
            if (!string.IsNullOrEmpty(data.Title))
                body.Append(Paragraph(data.Title, 28, bold: true));
            body.Append(WordTable(data.Columns, data.Rows));
        }
        if (chart is not null)
        {
            var imagePart = part.AddImagePart(ImagePartType.Png);
            using var image = new MemoryStream(chart);
            imagePart.FeedData(image);
            var width = 6_120_000L;
            var height = width * (100 + draft.Content.Chart!.Points.Length * 54) / 1000;
            body.Append(WordImage(part.GetIdOfPart(imagePart), width, height, draft.Content.Chart.Title));
            body.Append(WordTable(ChartHeadings(draft), ChartRows(draft)));
        }
        body.Append(new W.SectionProperties(new W.PageSize { Width = 11906, Height = 16838 },
            new W.PageMargin { Top = 1134, Bottom = 1134, Left = 1134, Right = 1134 }));
        part.Document.Save();
    }

    private static W.Paragraph Paragraph(string text, int size = 22, bool bold = false)
    {
        var paragraph = new W.Paragraph();
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (paragraph.HasChildren)
                paragraph.Append(new W.Run(new W.Break()));
            var properties = new W.RunProperties(new W.RunFonts { Ascii = "Times New Roman", HighAnsi = "Times New Roman" });
            if (bold)
                properties.Append(new W.Bold());
            properties.Append(new W.FontSize { Val = size.ToString(CultureInfo.InvariantCulture) });
            paragraph.Append(new W.Run(properties, new W.Text(line) { Space = SpaceProcessingModeValues.Preserve }));
        }
        return paragraph;
    }

    private static W.Table WordTable(string[] headings, string[][] rows)
    {
        var table = new W.Table(new W.TableProperties(new W.TableWidth { Type = W.TableWidthUnitValues.Pct, Width = "5000" },
            new W.TableBorders(new W.TopBorder { Val = W.BorderValues.Single }, new W.LeftBorder { Val = W.BorderValues.Single },
                new W.BottomBorder { Val = W.BorderValues.Single }, new W.RightBorder { Val = W.BorderValues.Single },
                new W.InsideHorizontalBorder { Val = W.BorderValues.Single }, new W.InsideVerticalBorder { Val = W.BorderValues.Single })));
        table.Append(new W.TableGrid(headings.Select(_ => new W.GridColumn { Width = (9638 / headings.Length).ToString(CultureInfo.InvariantCulture) })));
        foreach (var row in rows.Prepend(headings))
            table.Append(new W.TableRow(row.Select(value => new W.TableCell(Paragraph(value, 20, ReferenceEquals(row, headings))))));
        return table;
    }

    private static W.Paragraph WordImage(string relationship, long width, long height, string title)
    {
        var picture = new PIC.Picture(
            new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = 0U, Name = "Grafiek" },
                new PIC.NonVisualPictureDrawingProperties()),
            new PIC.BlipFill(new A.Blip { Embed = relationship }, new A.Stretch(new A.FillRectangle())),
            new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 },
                new A.Extents { Cx = width, Cy = height }),
                new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle }));
        return new W.Paragraph(new W.Run(new W.Drawing(new DW.Inline(
            new DW.Extent { Cx = width, Cy = height },
            new DW.DocProperties { Id = 1U, Name = "Grafiek", Description = title },
            new A.Graphic(new A.GraphicData(picture) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })))));
    }

    private static string[] ChartHeadings(DocumentDraft draft) =>
        draft.Language == "en" ? ["Label", "Value"] : ["Label", "Waarde"];
    private static string[][] ChartRows(DocumentDraft draft) =>
        draft.Content.Chart!.Points.Select(point => new[] { point.Label, Value(point.Value, draft) }).ToArray();
    private static string ActionText(DocumentAction action) =>
        string.Join(" — ", new[] { action.Text, action.Owner, action.Deadline }.Where(text => !string.IsNullOrWhiteSpace(text)));
}
