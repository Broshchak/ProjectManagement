using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WpfClient.Models;

namespace WpfClient.Services;

internal static class LocalDocumentPrinter
{
    public static bool PrintOrder(OrderDetail order, Func<bool> stillAllowed)
    {
        return Print(CreateOrderDocument(order), $"Замовлення {order.Number}", stillAllowed);
    }

    internal static FlowDocument CreateOrderDocument(OrderDetail order)
    {
        var document = Create("ЗАМОВЛЕННЯ");
        document.Blocks.Add(new Paragraph(new Run($"№ {order.Number}  ·  {order.CreatedAtText}"))
        {
            Foreground = new SolidColorBrush(Color.FromRgb(69, 87, 107)),
            FontSize = 11, Margin = new Thickness(0, 0, 0, 18)
        });
        document.Blocks.Add(new Paragraph(new Run("ВІДОМОСТІ ПРО ЗАМОВЛЕННЯ"))
        {
            FontSize = 10, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(37, 92, 153)),
            Margin = new Thickness(0, 0, 0, 8)
        });
        Add(document, "Клієнт", order.Customer);
        Add(document, "Телефон", order.CustomerPhone);
        Add(document, "Електронна пошта", order.CustomerEmail);
        Add(document, "Адреса", order.CustomerAddress);
        Add(document, "Стан", order.StatusText);
        if (!string.IsNullOrWhiteSpace(order.Comment)) Add(document, "Примітка", order.Comment);

        Heading(document, "СКЛАД ЗАМОВЛЕННЯ");
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 10) };
        foreach (double width in new[] { 0.5, 3.4, 0.8, 1.25, 1.4 })
            table.Columns.Add(new TableColumn { Width = new GridLength(width, GridUnitType.Star) });
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var header = new TableRow { Background = new SolidColorBrush(Color.FromRgb(232, 238, 245)) };
        foreach (var title in new[] { "№", "Найменування", "К-сть", "Ціна", "Сума" })
            header.Cells.Add(Cell(title, bold: true, right: title is "К-сть" or "Ціна" or "Сума"));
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
        document.Blocks.Add(new Paragraph(new Run($"РАЗОМ ДО СПЛАТИ:  {order.TotalText}"))
        {
            TextAlignment = TextAlignment.Right, FontWeight = FontWeights.Bold,
            FontSize = 14, Margin = new Thickness(0, 8, 0, 20)
        });
        document.Blocks.Add(new Paragraph(new Run("Документ сформовано в системі керування замовленнями."))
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
        Add(document, "Період", tab == 1 ? report.Date.ToString("dd.MM.yyyy") :
            tab == 3 ? DateTime.Today.ToString("dd.MM.yyyy") : $"{report.From:dd.MM.yyyy} – {report.To:dd.MM.yyyy}");
        switch (tab)
        {
            case 1:
                Add(document, "Замовлень", report.DateOrdersCount.ToString());
                Add(document, "Сума", $"{report.DateOrdersAmount:N2} грн");
                foreach (var order in report.Orders)
                    Add(document, order.OrderNumber, $"{order.CustomerFullName} · {order.StatusText} · {order.TotalAmountText}");
                break;
            case 2:
                foreach (var product in report.ProductSales)
                    Add(document, product.ProductName, $"{product.Quantity} од. · {product.TotalAmountText}");
                break;
            case 3:
                foreach (var product in report.LowStock)
                    Add(document, product.ProductName, $"{product.Quantity} од. · {product.PriceText}");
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
        1 => "Замовлення за дату",
        2 => "Продажі товарів",
        3 => "Товари з низьким залишком",
        _ => "Звіт для керівника"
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
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true || !stillAllowed()) return false;
        document.PageWidth = dialog.PrintableAreaWidth;
        document.ColumnWidth = dialog.PrintableAreaWidth;
        dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, title);
        return true;
    }
}
