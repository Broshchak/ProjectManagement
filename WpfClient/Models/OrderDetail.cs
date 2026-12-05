using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace WpfClient.Models;

public sealed class OrderDetail
{
    public string Version { get; set; } = "";
    public int Id { get; set; }

    public string Number { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public string Customer { get; set; } = string.Empty;

    public int CustomerId { get; set; }

    public bool IsStatusFinal { get; set; }

    public string CurrencyCode { get; set; } = "UAH";

    public string Status { get; set; } = string.Empty;

    public string? StatusName { get; set; }
    public string? StatusCategory { get; set; }
    public bool? CanEditItems { get; set; }
    public string StatusText => OrderStatusNames.ToText(Status, StatusName);

    public decimal Total { get; set; }

    public string? CustomerPhone { get; set; }
    public string? CustomerEmail { get; set; }
    public string? CustomerAddress { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public string CustomerContactText => string.Join(Environment.NewLine,
        new[] { CustomerPhone, CustomerEmail, CustomerAddress }.Where(value => !string.IsNullOrWhiteSpace(value)));

    public string? Comment { get; set; }

    public List<OrderDetailItem> Items { get; set; } = [];

    public List<OrderStatusHistoryItem> StatusHistory { get; set; } = [];

    public string CreatedAtText => KyivTime.From(CreatedAt).ToString("dd.MM.yyyy");

    public string TotalText => $"{Total:N2} {CurrencyCode}";
}

public sealed class OrderDetailItem : INotifyPropertyChanged
{
    private int _quantity;
    public bool IsQuantityReadOnly { get; set; }
    public string CurrencyCode { get; set; } = "UAH";

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Id { get; set; }

    public int ProductId { get; set; }

    public string ProductName { get; set; } = string.Empty;

    public int Quantity
    {
        get => _quantity;
        set
        {
            if (_quantity == value)
            {
                return;
            }

            _quantity = value;
            LineTotal = value * UnitPrice;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LineTotalText));
        }
    }

    public decimal UnitPrice { get; set; }

    public decimal LineTotal { get; set; }

    public string UnitPriceText => $"{UnitPrice:N2} {CurrencyCode}";

    public string LineTotalText => $"{LineTotal:N2} {CurrencyCode}";

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed class OrderStatusHistoryItem
{
    public string PreviousStatus { get; set; } = string.Empty;

    public string? PreviousStatusName { get; set; }
    public string PreviousStatusText => OrderStatusNames.ToText(PreviousStatus, PreviousStatusName);

    public string NewStatus { get; set; } = string.Empty;

    public string? NewStatusName { get; set; }
    public string NewStatusText => OrderStatusNames.ToText(NewStatus, NewStatusName);

    public string ChangedBy { get; set; } = string.Empty;

    public DateTime ChangedAt { get; set; }

    public string? Comment { get; set; }
    public bool HasComment => !string.IsNullOrWhiteSpace(Comment);

    public string ChangedAtText => KyivTime.From(ChangedAt).ToString("dd.MM.yyyy HH:mm");

    /// <summary>How long the order stayed in <see cref="NewStatus"/>; for the current state, how long it has been there.</summary>
    public TimeSpan? TimeInStatus { get; set; }
    public bool IsCurrent { get; set; }

    public string TimeInStatusText => TimeInStatus is { } span
        ? LocalizationManager.Instance.Format(IsCurrent ? "TimelineInStatusNow" : "TimelineInStatus", FormatDuration(span))
        : "";

    /// <summary>Sorts the history oldest first and fills in the time spent in each state.</summary>
    public static List<OrderStatusHistoryItem> Timeline(IEnumerable<OrderStatusHistoryItem> history, bool isFinal, DateTime utcNow)
    {
        var items = history.OrderBy(item => item.ChangedAt.ToUniversalTime()).ToList();
        for (int index = 0; index < items.Count; index++)
        {
            bool last = index == items.Count - 1;
            items[index].IsCurrent = last;
            // A finished order no longer waits anywhere, so its final state gets no duration.
            if (last && isFinal) continue;
            var end = last ? utcNow : items[index + 1].ChangedAt.ToUniversalTime();
            items[index].TimeInStatus = end - items[index].ChangedAt.ToUniversalTime();
        }
        return items;
    }

    private static string FormatDuration(TimeSpan span)
    {
        var text = LocalizationManager.Instance;
        if (span.TotalDays >= 1) return text.Format("DurationDays", (int)span.TotalDays, span.Hours);
        if (span.TotalHours >= 1) return text.Format("DurationHours", (int)span.TotalHours, span.Minutes);
        return text.Format("DurationMinutes", Math.Max(0, (int)span.TotalMinutes));
    }
}
