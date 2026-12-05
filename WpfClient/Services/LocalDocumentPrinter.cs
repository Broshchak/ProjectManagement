using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WpfClient.Models;
using WpfClient.Views;

namespace WpfClient.Services;

internal static class LocalDocumentPrinter
{
    private static LocalizationManager T => LocalizationManager.Instance;

    public static bool PrintOrder(OrderDetail order, Func<bool> stillAllowed)
    {
        return Print(CreateOrderDocument(order), T.Format("PrintOrderTitle", order.Number), stillAllowed);
    }

    internal static FlowDocument CreateOrderDocument(OrderDetail order)
    {
        var document = Create(T["PrintOrderHeading"]);
        document.Blocks.Add(new Paragraph(new Run($"№ {order.Number}  ·  {order.CreatedAtText}"))
        {
            Foreground = new SolidColorBrush(Color.FromRgb(69, 87, 107)),
            FontSize = 11, Margin = new Thickness(0, 0, 0, 18)
        });
        document.Blocks.Add(new Paragraph(new Run(T["PrintOrderInfo"]))
        {
            FontSize = 10, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(37, 92, 153)),
            Margin = new Thickness(0, 0, 0, 8)
        });
        Add(document, T["Customer"], order.Customer);
        Add(document, T["Phone"], order.CustomerPhone);
        Add(document, T["PrintEmail"], order.CustomerEmail);
        Add(document, T["Address"], order.CustomerAddress);
        Add(document, T["Status"], order.StatusText);
        if (!string.IsNullOrWhiteSpace(order.Comment)) Add(document, T["ReportNote"], order.Comment);

        Heading(document, T["PrintOrderItems"]);
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 10) };
        foreach (double width in new[] { 0.5, 3.4, 0.8, 1.25, 1.4 })
            table.Columns.Add(new TableColumn { Width = new GridLength(width, GridUnitType.Star) });
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var header = new TableRow { Background = new SolidColorBrush(Color.FromRgb(232, 238, 245)) };
        string[] titles = ["№", T["PrintItemName"], T["PrintQty"], T["Price"], T["Total"]];
        for (int column = 0; column < titles.Length; column++)
            header.Cells.Add(Cell(titles[column], bold: true, right: column >= 2));
        group.Rows.Add(header);
        for (int index = 0; index < order.Items.Count; index++)
        {
            var item = order.Items[index];
            var row = new TableRow();
            row.Cells.Add(Cell((index + 1).ToString()));
            row.Cells.Add(Cell(item.ProductName));
            row.Cells.Add(Cell(item.Quantity.ToString(), right: true));
            row.Cells.Add(Cell(item.UnitPrice.ToString("N2"), right: true));
            row.Cells.Add(Cell(item.LineTotal.ToString("N2"), right: true));
            group.Rows.Add(row);
        }
        document.Blocks.Add(table);
        document.Blocks.Add(new Paragraph(new Run(T.Format("PrintTotalDue", order.TotalText)))
        {
            TextAlignment = TextAlignment.Right, FontWeight = FontWeights.Bold,
            FontSize = 14, Margin = new Thickness(0, 8, 0, 20)
        });
        document.Blocks.Add(new Paragraph(new Run(T["PrintFooter"]))
        {
            FontSize = 9, Foreground = Brushes.Gray, Margin = new Thickness(0, 16, 0, 0)
        });
        return document;
    }

    private static TableCell Cell(string text, bool bold = false, bool right = false)
    {
        var cell = new TableCell(new Paragraph(new Run(text))
        {
            Margin = new Thickness(0), TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
        })
        {
            Padding = new Thickness(5, 7, 5, 7),
            BorderBrush = new SolidColorBrush(Color.FromRgb(217, 225, 234)),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        return cell;
    }

    public static bool PrintReport(ReportSnapshot report, int tab, Func<bool> stillAllowed)
    {
        var title = ReportTitle(tab);
        return Print(CreateReportDocument(report, tab), title, stillAllowed);
    }

    internal static FlowDocument CreateReportDocument(ReportSnapshot report, int tab)
    {
        var document = Create(ReportTitle(tab));
        Add(document, T["PrintPeriod"], tab == 1 ? report.Date.ToString("dd.MM.yyyy") :
            tab == 3 ? DateTime.Today.ToString("dd.MM.yyyy") : $"{report.From:dd.MM.yyyy} – {report.To:dd.MM.yyyy}");
        switch (tab)
        {
            case 1:
                Add(document, T["PrintOrdersCount"], report.DateOrdersCount.ToString());
                Add(document, T["Total"], T.Format("Money", report.DateOrdersAmount));
                foreach (var order in report.Orders)
                    Add(document, order.OrderNumber, $"{order.CustomerFullName} · {order.StatusText} · {order.TotalAmountText}");
                break;
            case 2:
                foreach (var product in report.ProductSales)
                    Add(document, product.ProductName, T.Format("PrintUnits", product.Quantity, product.TotalAmountText));
                break;
            case 3:
                foreach (var product in report.LowStock)
                    Add(document, product.ProductName, T.Format("PrintUnits", product.Quantity, product.PriceText));
                break;
            default:
                foreach (var line in report.ManagerText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    document.Blocks.Add(new Paragraph(new Run(line.TrimEnd('\r'))) { Margin = new Thickness(0, 0, 0, 5) });
                break;
        }
        return document;
    }

    private static string ReportTitle(int tab) => tab switch
    {
        1 => T["RptDateOrders"],
        2 => T["RptProductSales"],
        3 => T["RptLowStock"],
        _ => T["ManagerReport"]
    };

    private static FlowDocument Create(string title)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"), FontSize = 12,
            Background = Brushes.White, Foreground = Brushes.Black,
            PagePadding = new Thickness(36), ColumnGap = 0
        };
        document.Blocks.Add(new Paragraph(new Run(title))
        {
            FontSize = 21, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 20)
        });
        return document;
    }

    private static void Heading(FlowDocument document, string text) =>
        document.Blocks.Add(new Paragraph(new Run(text))
        {
            FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 8)
        });

    private static void Add(FlowDocument document, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 6) };
        paragraph.Inlines.Add(new Bold(new Run(label + ": ")));
        paragraph.Inlines.Add(new Run(value));
        document.Blocks.Add(paragraph);
    }

    private static bool Print(FlowDocument document, string title, Func<bool> stillAllowed)
    {
        if (!stillAllowed()) return false;
        SetPageSize(document, PrintPreviewWindow.A4);
        if (!PrintPreviewWindow.Confirm(((IDocumentPaginatorSource)document).DocumentPaginator, title) || !stillAllowed()) return false;
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true || !stillAllowed()) return false;
        SetPageSize(document, new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight));
        dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, title);
        return true;
    }

    private static void SetPageSize(FlowDocument document, Size page)
    {
        document.PageWidth = page.Width;
        document.PageHeight = page.Height;
        document.ColumnWidth = page.Width;
    }
}
