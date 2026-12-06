namespace WpfClient.Models;

public sealed class OrderListItem
{
    public int Id { get; set; }

    public int CustomerId { get; set; }

    public string Number { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public string Customer { get; set; } = string.Empty;

    public bool IsStatusFinal { get; set; }

    public string CurrencyCode { get; set; } = "UAH";

    public string Status { get; set; } = string.Empty;

    public string? StatusName { get; set; }
    public string? StatusCategory { get; set; }
    public string StatusText => OrderStatusNames.ToText(Status, StatusName);
    /// <summary>Workflow category (New, InProgress, Shipped, Completed, Cancelled); older servers send only the status code.</summary>
    public string Category => StatusCategory ?? OrderStatusNames.Category(Status);

    public decimal Total { get; set; }

    public string CreatedAtText => KyivTime.From(CreatedAt).ToString("dd.MM.yyyy");

    public string TotalText => $"{Total:N2} {CurrencyCode}";
}
