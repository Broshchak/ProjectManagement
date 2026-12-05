namespace WpfClient.Models;

/// <summary>One customer's contacts and order statistics, built from the orders the client has already loaded.</summary>
public sealed class CustomerCard
{
    public CustomerCard(string name, string contactText, IEnumerable<OrderListItem> orders)
    {
        Name = name;
        ContactText = contactText;
        Orders = orders.OrderByDescending(order => order.CreatedAt).ToList();

        var paid = Orders.Where(order => order.Category != "Cancelled").ToList();
        // Orders can be in different currencies, so the total is shown per currency.
        SpentText = paid.Count == 0
            ? "—"
            : string.Join(" + ", paid.GroupBy(order => order.CurrencyCode)
                .Select(group => $"{group.Sum(order => order.Total):N2} {group.Key}"));
        ActiveCount = Orders.Count(order => !order.IsStatusFinal);
        LastOrderText = Orders.Count == 0 ? "—" : Orders[0].CreatedAtText;
    }

    public string Name { get; }
    public string ContactText { get; }
    public bool HasContact => !string.IsNullOrWhiteSpace(ContactText);
    public IReadOnlyList<OrderListItem> Orders { get; }
    public int OrderCount => Orders.Count;
    public int ActiveCount { get; }
    /// <summary>Total of all orders that were not cancelled.</summary>
    public string SpentText { get; }
    public string LastOrderText { get; }
}
