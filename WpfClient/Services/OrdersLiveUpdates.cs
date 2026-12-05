using Microsoft.AspNetCore.SignalR.Client;

namespace WpfClient.Services;

/// <summary>
/// Listens to the server's "orders changed" pings (SignalR) and calls <c>onChanged</c>.
/// Keeps reconnecting in the background; without a connection the app works as before, with manual Refresh.
/// </summary>
internal sealed class OrdersLiveUpdates : IAsyncDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private readonly HubConnection _connection;
    private readonly CancellationTokenSource _stop = new();

    public OrdersLiveUpdates(Uri hub, Func<Task<string?>> accessToken, Func<Task> onChanged)
    {
        _connection = new HubConnectionBuilder()
            .WithUrl(hub, options => options.AccessTokenProvider = accessToken)
            .WithAutomaticReconnect()
            .Build();
        _connection.On("OrdersChanged", onChanged);
        // Pings sent while we were offline are lost, so reload once we are back.
        _connection.Reconnected += _ => onChanged();
        // Automatic reconnect gives up after about a minute; keep trying slowly after that.
        _connection.Closed += async _ =>
        {
            if (await ConnectAsync()) await onChanged();
        };
        _ = ConnectAsync();
    }

    private async Task<bool> ConnectAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await _connection.StartAsync(_stop.Token);
                return true;
            }
            catch
            {
                // Server down, network gone or signed out: wait and try again until disposed.
                try { await Task.Delay(RetryDelay, _stop.Token); }
                catch (OperationCanceledException) { }
            }
        }
        return false;
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await _connection.DisposeAsync();
        _stop.Dispose();
    }
}
