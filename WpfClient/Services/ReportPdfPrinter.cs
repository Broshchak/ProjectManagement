using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfClient.Services;

internal static class ReportPdfPrinter
{
    public static async Task<bool> PrintAsync(DownloadedReportPdf pdf, Func<bool> stillAllowed)
    {
        if (!stillAllowed()) return false;
        using var reader = await PdfPageReader.OpenAsync(pdf.Content);
        if (!stillAllowed()) return false;

        // Render every page once; the preview and the printer both use these images.
        var images = new List<BitmapSource>();
        for (int page = 0; page < reader.PageCount; page++) images.Add(await reader.ReadAsync(page, 2000));
        var a4 = reader.IsLandscape ? new Size(Views.PrintPreviewWindow.A4.Height, Views.PrintPreviewWindow.A4.Width) : Views.PrintPreviewWindow.A4;
        if (!stillAllowed() || !Views.PrintPreviewWindow.Confirm(new PdfPaginator(images, a4, new Rect(a4)), pdf.FileName) || !stillAllowed())
            return false;

        var dialog = new PrintDialog { UserPageRangeEnabled = true, MinPage = 1, MaxPage = (uint)reader.PageCount };
        if (dialog.PrintTicket is { } ticket)
            ticket.PageOrientation = reader.IsLandscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        if (dialog.ShowDialog() != true || !stillAllowed()) return false;

        var capabilities = dialog.PrintQueue.GetPrintCapabilities(dialog.PrintTicket);
        var imageable = capabilities.PageImageableArea;
        var printable = imageable is null ? new Rect(0, 0, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight)
            : new Rect(imageable.OriginWidth, imageable.OriginHeight, imageable.ExtentWidth, imageable.ExtentHeight);
        var paper = new Size(capabilities.OrientedPageMediaWidth ?? printable.Right,
            capabilities.OrientedPageMediaHeight ?? printable.Bottom);
        int first = dialog.PageRangeSelection == PageRangeSelection.UserPages ? Math.Clamp(dialog.PageRange.PageFrom, 1, reader.PageCount) : 1;
        int last = dialog.PageRangeSelection == PageRangeSelection.UserPages ? Math.Clamp(dialog.PageRange.PageTo, first, reader.PageCount) : reader.PageCount;

        dialog.PrintDocument(new PdfPaginator(images.GetRange(first - 1, last - first + 1), paper, printable), pdf.FileName);
        return true;
    }

    private sealed class PdfPaginator(IReadOnlyList<BitmapSource> images, Size paper, Rect printable) : DocumentPaginator
    {
        public override bool IsPageCountValid => true;
        public override int PageCount => images.Count;
        public override Size PageSize { get; set; } = paper;
        public override IDocumentPaginatorSource? Source => null;

        public override DocumentPage GetPage(int pageNumber)
        {
            if (pageNumber < 0 || pageNumber >= images.Count) return DocumentPage.Missing;

            var image = images[pageNumber];
            double scale = Math.Min(printable.Width / image.PixelWidth, printable.Height / image.PixelHeight);
            double w = image.PixelWidth * scale;
            double h = image.PixelHeight * scale;
            var bounds = new Rect(printable.X + (printable.Width - w) / 2, printable.Y + (printable.Height - h) / 2, w, h);
            var visual = new DrawingVisual();
            using (var canvas = visual.RenderOpen()) canvas.DrawImage(image, bounds);
            return new DocumentPage(visual, PageSize, new Rect(PageSize), bounds);
        }
    }
}
