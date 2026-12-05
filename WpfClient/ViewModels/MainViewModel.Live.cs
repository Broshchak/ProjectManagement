using System.Windows;
using System.Windows.Interop;
using WpfClient.Models;
using WpfClient.Services;

namespace WpfClient.ViewModels;

/// <summary>Live updates: when anyone changes an order, the server pings and this client reloads its order list.</summary>
public sealed partial class MainViewModel
{
    private OrdersLiveUpdates? _liveUpdates;
    private bool _liveRefreshRunning;
    private bool _liveRefreshPending;

    /// <summary>Set by the board while a card is dragged, so a reload does not rebuild the columns under the mouse.</summary>
    public bool IsDraggingCard { get; set; }

    /// <summary>Busy: a reload now would disturb what the user is doing (a dialog is open, a card is dragged, data is loading).</summary>
    private bool IsLiveRefreshBlocked =>
        IsLoading || IsOrderStatusActionRunning || IsDraggingCard || ComponentDispatcher.IsThreadModal;

    private void StartLiveUpdates()
    {
        StopLiveUpdates();
        if (_apiClient is not HttpOrdersApiClient http || http.LiveUpdatesUri is not { } hub ||
            Application.Current?.Dispatcher is not { } dispatcher) return;
        _liveUpdates = new OrdersLiveUpdates(hub, http.GetAccessTokenAsync, () =>
        {
            dispatcher.InvokeAsync(OnOrdersChangedAsync);
            return Task.CompletedTask;
        });
    }

    private void StopLiveUpdates()
    {
        _liveRefreshPending = false;
        if (_liveUpdates is null) return;
        _ = _liveUpdates.DisposeAsync().AsTask();
        _liveUpdates = null;
    }

    /// <summary>Called on the UI thread for every ping. Pings that arrive together cause one reload; a busy user is waited for.</summary>
    internal async Task OnOrdersChangedAsync()
    {
        _liveRefreshPending = true;
        if (_liveRefreshRunning) return;
        _liveRefreshRunning = true;
        try
        {
            while (_liveRefreshPending && IsAuthenticated)
            {
                if (IsLiveRefreshBlocked)
                {
                    await Task.Delay(2000);
                    continue;
                }
                _liveRefreshPending = false;
                await RefreshOrdersLiveAsync();
            }
        }
        finally { _liveRefreshRunning = false; }
    }

    /// <summary>Reloads only the order list (with the board, the selected order and the dashboard), not the whole client data.</summary>
    private async Task RefreshOrdersLiveAsync()
    {
        if (!Can("orders.read", true)) return;
        int session = _sessionVersion;
        IReadOnlyList<OrderListItem> orders;
        try { orders = await _apiClient.GetOrdersAsync(); }
        catch { return; } // a failed background reload is not worth an error message; manual Refresh still works
        if (session != _sessionVersion || !IsAuthenticated) return;
        if (IsLiveRefreshBlocked)
        {
            _liveRefreshPending = true; // the user started something meanwhile: try again when they are done
            return;
        }

        int? selectedOrderId = SelectedOrder?.Id;
        _allOrders.Clear();
        _allOrders.AddRange(orders);
        ApplyOrderFilters();
        ApplyKanbanFilters();
        // shortcut: reloads the drag rules of every open order on each ping; fine for tens of orders, batch it if the board grows to hundreds.
        if (SelectedItem.Key == "Kanban") PreloadKanbanRules();
        SelectedOrder = Orders.FirstOrDefault(order => order.Id == selectedOrderId) ?? Orders.FirstOrDefault();
        Summary = BuildReportSummary(_allOrders, _allProducts);
    }
}
