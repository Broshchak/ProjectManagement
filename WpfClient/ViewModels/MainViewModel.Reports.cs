using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Orders.Reports;
using WpfClient.Models;
using WpfClient.Services;
using WpfClient.Views;

namespace WpfClient.ViewModels;

public sealed partial class MainViewModel
{
    private ReportTemplateWindow? _reportTemplateWindow;
    private bool _reportPdfBusy;
    private bool _orderPrintBusy;
    private string? _reportPdfMessage;

    /// <summary>Index of the "Custom reports" tab, after summary, by date, products and low stock.</summary>
    public const int CustomReportsTab = 4;
    private ReportTemplate? _selectedCustomTemplate;
    private DownloadedReportPdf? _customReportPdf;
    private string? _customReportMessage;
    private int _customReportLoad;

    public ObservableCollection<ReportTemplate> CustomReportTemplates { get; } = [];
    public ObservableCollection<BitmapSource> CustomReportPages { get; } = [];
    public bool HasCustomReportTemplates => CustomReportTemplates.Count > 0;
    private bool IsCustomReportTab => SelectedReportTabIndex == CustomReportsTab;

    public ReportTemplate? SelectedCustomTemplate
    {
        get => _selectedCustomTemplate;
        set
        {
            if (ReferenceEquals(_selectedCustomTemplate, value)) return;
            _selectedCustomTemplate = value;
            OnPropertyChanged();
            ResetCustomReport();
            _ = LoadCustomReportAsync();
        }
    }

    public string? CustomReportMessage
    {
        get => _customReportMessage;
        private set
        {
            _customReportMessage = value;
            OnPropertyChanged();
        }
    }

    public ICommand OpenReportTemplatesCommand { get; }
    public ICommand PrintReportCommand { get; }
    public ICommand PrintOrderCommand { get; }
    public bool CanUseReportPdf => CanViewReports && _apiClient is IReportPdfApiClient;
    public bool CanPrintReport => CanViewReports && _reportSnapshot is not null;
    public string? ReportPdfMessage
    {
        get => _reportPdfMessage;
        private set
        {
            _reportPdfMessage = value;
            OnPropertyChanged();
        }
    }

    private async Task OpenReportTemplatesAsync()
    {
        if (!CanUseReportPdf || _reportPdfBusy || _apiClient is not IReportPdfApiClient api) return;
        int session = _sessionVersion;
        _reportPdfBusy = true;
        ReportPdfMessage = null;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            IReadOnlyList<ReportChoice> statuses = [];
            if (Can("orders.read") && _apiClient is IWorkflowApiClient workflow)
            {
                var catalog = await workflow.GetWorkflowAsync();
                statuses = catalog.States.Select(state => new ReportChoice(state.Code, OrderStatusNames.ToText(state.Code, state.Name))).ToArray();
            }

            bool IsCurrent() => session == _sessionVersion && IsAuthenticated && CanUseReportPdf;
            if (!IsCurrent()) return;
            _reportTemplateWindow = new ReportTemplateWindow(api, Can("reports.templates.manage"), ReportDateFrom, ReportDateTo, statuses, IsCurrent)
            {
                Owner = Application.Current?.MainWindow
            };
            _reportTemplateWindow.ShowDialog();
            if (IsCurrent()) await LoadCustomReportTemplatesAsync(session);
        }
        catch (Exception ex)
        {
            if (session == _sessionVersion) ReportPdfMessage = ex.Message;
        }
        finally
        {
            _reportTemplateWindow = null;
            _reportPdfBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private Task ExportReportsToPdfAsync() => OutputReportAsync(print: false);

    /// <summary>Saves the table of the open report tab as CSV.</summary>
    private void ExportReportCsv()
    {
        if (ReportCsvRows() is not { Count: > 0 } rows) return;
        string name = SelectedReportTabIndex switch { 1 => "orders", 2 => "product-sales", _ => "low-stock" };
        CsvFile.Save($"{name}-{ReportDateFrom:yyyy-MM-dd}-{ReportDateTo:yyyy-MM-dd}.csv", rows[0].Cast<string>().ToList(), rows.Skip(1));
    }

    /// <summary>The header row and data rows of the open report tab, or null when the tab has no table.</summary>
    private List<object?[]>? ReportCsvRows()
    {
        List<object?[]>? rows = SelectedReportTabIndex switch
        {
            1 => [[T["Number"], T["Customer"], T["Status"], T["Total"], T["Created"]],
                ..TodayReportOrders.Select(o => new object?[] { o.OrderNumber, o.CustomerFullName, o.StatusText, o.TotalAmount, o.CreatedAtText })],
            2 => [[T["Product"], T["Category"], T["Quantity"], T["Total"]],
                ..ProductSalesReport.Select(p => new object?[] { p.ProductName, p.CategoryName, p.Quantity, p.TotalAmount })],
            3 => [[T["Product"], T["Category"], T["Stock"], T["Price"]],
                ..LowStockReport.Select(p => new object?[] { p.ProductName, p.CategoryName, p.Quantity, p.Price })],
            _ => null
        };
        return rows is { Count: > 1 } ? rows : null;
    }

    private async Task OutputReportAsync(bool print)
    {
        if (print)
        {
            if (!CanPrintReport || _reportPdfBusy || _reportSnapshot is not { } snapshot) return;
            int printSession = _sessionVersion;
            bool CanDeliverPrint() => printSession == _sessionVersion && IsAuthenticated && CanPrintReport;
            try
            {
                bool printed = IsCustomReportTab
                    ? _customReportPdf is { } pdf && await ReportPdfPrinter.PrintAsync(pdf, CanDeliverPrint)
                    : LocalDocumentPrinter.PrintReport(snapshot, SelectedReportTabIndex, CanDeliverPrint);
                ReportPdfMessage = printed ? T["PdfPrinted"] : null;
            }
            catch (Exception ex)
            {
                if (CanDeliverPrint()) ReportPdfMessage = T["PdfPrintFailed"] + " " + ex.Message;
            }
            return;
        }
        if (!CanUseReportPdf || _reportPdfBusy || _apiClient is not IReportPdfApiClient api) return;
        var from = DateOnly.FromDateTime(ReportDateFrom);
        var to = DateOnly.FromDateTime(ReportDateTo);
        var day = DateOnly.FromDateTime(TodayReportDate);
        string language = T.LanguageCode;
        if (IsCustomReportTab && SelectedCustomTemplate is null) return;
        var request = IsCustomReportTab
            ? new GenerateReportPdf(TemplateId: SelectedCustomTemplate!.Id, ExpectedVersion: SelectedCustomTemplate.Version,
                From: from, To: to, Language: language)
            : SelectedReportTabIndex switch
        {
            1 => new GenerateReportPdf(Preset: "orders", From: day, To: day, Language: language),
            2 => new GenerateReportPdf(Preset: "products", From: from, To: to, Language: language),
            3 => new GenerateReportPdf(Preset: "low-stock", Language: language),
            _ => new GenerateReportPdf(Preset: "summary", From: from, To: to, Language: language)
        };
        if (request.From > request.To)
        {
            ReportPdfMessage = T["InvalidReportRange"];
            return;
        }

        int session = _sessionVersion;
        bool IsCurrent() => session == _sessionVersion && IsAuthenticated && CanUseReportPdf;
        _reportPdfBusy = true;
        ReportPdfMessage = T["ReportGenerating"];
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var pdf = await api.GenerateReportPdfAsync(request);
            if (!IsCurrent()) return;
            bool delivered = await ReportPdfFiles.SaveAsync(pdf, Application.Current?.MainWindow, IsCurrent);
            if (IsCurrent()) ReportPdfMessage = delivered ? T["PdfSaved"] : null;
        }
        catch (Exception ex)
        {
            if (IsCurrent()) ReportPdfMessage = T["PdfSaveFailed"] + " " + ex.Message;
        }
        finally
        {
            _reportPdfBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Reloads the saved templates and keeps the chosen one selected, or picks the first.</summary>
    private async Task LoadCustomReportTemplatesAsync(int session)
    {
        if (!CanUseReportPdf || _apiClient is not IReportPdfApiClient api)
        {
            ClearCustomReports();
            return;
        }

        try
        {
            var templates = await api.GetReportTemplatesAsync();
            if (session != _sessionVersion || !CanUseReportPdf) return;
            int? chosen = SelectedCustomTemplate?.Id;
            ReplaceCollection(CustomReportTemplates, templates);
            OnPropertyChanged(nameof(HasCustomReportTemplates));
            SelectedCustomTemplate = templates.FirstOrDefault(template => template.Id == chosen) ?? templates.FirstOrDefault();
        }
        catch (Exception ex)
        {
            if (session == _sessionVersion) ReportPdfMessage = T.Format("ReportTemplatesLoadFailed", ex.Message);
        }
    }

    /// <summary>Generates the chosen template's PDF for the report period and shows its pages on the tab.</summary>
    private async Task LoadCustomReportAsync()
    {
        if (!IsCustomReportTab || _customReportPdf is not null || SelectedCustomTemplate is not { } template ||
            _reportSnapshot is null || _apiClient is not IReportPdfApiClient api) return;
        int session = _sessionVersion;
        int version = _reportVersion;
        int load = ++_customReportLoad;
        bool IsCurrent() => session == _sessionVersion && version == _reportVersion && load == _customReportLoad && CanUseReportPdf;
        CustomReportMessage = T["ReportTemplateLoading"];
        try
        {
            var pdf = await api.GenerateReportPdfAsync(new GenerateReportPdf(TemplateId: template.Id,
                ExpectedVersion: template.Version, From: DateOnly.FromDateTime(ReportDateFrom),
                To: DateOnly.FromDateTime(ReportDateTo), Language: T.LanguageCode));
            if (!IsCurrent()) return;
            using var reader = await PdfPageReader.OpenAsync(pdf.Content);
            var pages = new List<BitmapSource>();
            for (int page = 0; page < reader.PageCount; page++) pages.Add(await reader.ReadAsync(page, 1400));
            if (!IsCurrent()) return;
            ReplaceCollection(CustomReportPages, pages);
            _customReportPdf = pdf;
            CustomReportMessage = null;
        }
        catch (Exception ex)
        {
            if (IsCurrent()) CustomReportMessage = T.Format("ReportTemplateFailed", ex.Message);
        }
    }

    private void ResetCustomReport()
    {
        _customReportLoad++;
        _customReportPdf = null;
        CustomReportPages.Clear();
        CustomReportMessage = null;
    }

    private void ClearCustomReports()
    {
        CustomReportTemplates.Clear();
        OnPropertyChanged(nameof(HasCustomReportTemplates));
        SelectedCustomTemplate = null;
    }

    private bool CanPrintSelectedOrder() =>
        IsAuthenticated && Can("orders.read", true) && !IsOrderDetailsLoading &&
        !_orderPrintBusy && SelectedOrderDetails is not null;

    private Task PrintSelectedOrderAsync()
    {
        if (!CanPrintSelectedOrder() || SelectedOrderDetails is not { } order)
            return Task.CompletedTask;

        int session = _sessionVersion;
        int selection = _detailVersion;
        bool IsCurrent() => session == _sessionVersion && selection == _detailVersion &&
            IsAuthenticated && Can("orders.read", true) && SelectedOrderDetails?.Id == order.Id;
        _orderPrintBusy = true;
        ApiErrorMessage = null;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            LocalDocumentPrinter.PrintOrder(order, IsCurrent);
        }
        catch (Exception ex)
        {
            if (IsCurrent()) ApiErrorMessage = T["PdfPrintFailed"] + " " + ex.Message;
        }
        finally
        {
            _orderPrintBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
        return Task.CompletedTask;
    }
}
