using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using System.Globalization;
using Orders.Workflow;
using WpfClient.Models;

namespace WpfClient.Services;

public sealed partial class HttpOrdersApiClient(HttpClient httpClient, RememberedSessionStore? sessionStore = null) : IOrdersApiClient, IAuthApiClient, IManagementApiClient, IOrderEditingApiClient, IRoleAccessApiClient, IWorkflowApiClient
{
    private readonly object _sessionLock = new();
    private SemaphoreSlim _refreshGate = new(1);
    private CancellationTokenSource _session = new();
    private LoginResponse? _tokens;
    private bool _rememberSession;
    private FileStream? _rememberedSessionLease;
    public bool IsSessionRemembered { get { lock (_sessionLock) return _rememberSession; } }
    public event Action? SessionExpired;
    public event Action? AccessDenied;

    public Task<AuthenticatedUser> SignInAsync(string login, string password, CancellationToken cancellationToken = default) =>
        SignInAsync(login, password, false, cancellationToken);

    public async Task<AuthenticatedUser> SignInAsync(string login, string password, bool rememberMe,
        CancellationToken cancellationToken = default)
    {
        var session = ResetSession(remember: rememberMe);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(session, cancellationToken);
        try
        {
            var gate = GetRefreshGate(session);
            await gate.WaitAsync(linked.Token);
            try
            {
                using var response = await httpClient.PostAsJsonAsync("api/auth/login", new LoginRequest(login, password), linked.Token);
                await EnsureSuccessWithApiMessageAsync(response, linked.Token);
                PersistTokens(session, await ReadTokensAsync(response, linked.Token), replaceSavedSession: true);
            }
            finally { gate.Release(); }

            return await GetCurrentUserAsync(session, linked.Token);
        }
        catch
        {
            ResetSession(session);
            throw;
        }
    }

    public async Task<AuthenticatedUser?> RestoreSessionAsync(CancellationToken cancellationToken = default)
    {
        if (sessionStore is null || sessionStore.TryAcquire() is not { } lease) return null;

        var session = ResetSession(remember: true);
        LoginResponse credentials;
        lock (_sessionLock)
        {
            if (_session.Token != session)
            {
                lease.Dispose();
                return null;
            }
            _rememberedSessionLease = lease;
            var saved = sessionStore.Read();
            if (saved is null || string.IsNullOrWhiteSpace(saved.RefreshToken) || saved.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                ResetSession(session, forget: true);
                return null;
            }
            _tokens = credentials = new() { RefreshToken = saved.RefreshToken, RefreshTokenExpiresAt = saved.ExpiresAt };
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(session, cancellationToken);
        try
        {
            await RefreshAsync(session, credentials, linked.Token);
            return await GetCurrentUserAsync(session, linked.Token);
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            ResetSession(session, forget: true);
            return null;
        }
        catch
        {
            ResetSession(session);
            throw;
        }
    }

    private async Task<AuthenticatedUser> GetCurrentUserAsync(CancellationToken session, CancellationToken ct)
    {
        var user = await GetJsonAsync<CurrentUserResponse>("api/auth/me", ct)
            ?? throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"]);
        ct.ThrowIfCancellationRequested();
        return new() { Login = user.Login, FullName = user.FullName, Role = user.Role, Permissions = user.Permissions,
            Id = user.Id, AccessTokenExpiresAt = GetTokens(session)?.AccessTokenExpiresAt };
    }

    public async Task<AccessSnapshot> GetMyAccessAsync(CancellationToken ct = default) =>
        await GetJsonAsync<AccessSnapshot>("api/auth/me/permissions", ct)
        ?? throw new InvalidOperationException("API did not return current permissions.");

    public async Task<IReadOnlyList<RoleInfo>> GetRolesAsync(CancellationToken ct = default) =>
        await GetJsonAsync<List<RoleInfo>>("api/roles", ct) ?? [];

    public async Task<IReadOnlyList<PermissionOption>> GetPermissionCatalogAsync(CancellationToken ct = default) =>
        await GetJsonAsync<List<PermissionOption>>("api/permissions", ct) ?? [];

    public async Task<IReadOnlyList<RoleVisibility>> GetRoleVisibilityAsync(CancellationToken ct = default) =>
        await GetJsonAsync<List<RoleVisibility>>("api/roles/permissions", ct) ?? [];

    public Task<RoleInfo> CreateRoleAsync(string code, string name, CancellationToken ct = default) =>
        SaveRoleAsync<RoleInfo>(HttpMethod.Post, "api/roles", new { code, name }, ct);

    public Task<RoleInfo> RenameRoleAsync(int id, string name, long version, CancellationToken ct = default) =>
        SaveRoleAsync<RoleInfo>(HttpMethod.Put, $"api/roles/{id}", new { name, expectedVersion = version }, ct);

    public Task<RoleInfo> SetRoleActiveAsync(int id, bool active, long version, CancellationToken ct = default) =>
        SaveRoleAsync<RoleInfo>(HttpMethod.Put, $"api/roles/{id}/active", new { isActive = active, expectedVersion = version }, ct);

    public async Task DeleteRoleAsync(int id, long version, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"api/roles/{id}", null, ct,
            request => request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version.ToString(CultureInfo.InvariantCulture)}\"")));
    }

    public Task<RoleVisibility> SaveRoleVisibilityAsync(int id, long revision, IReadOnlyList<string> permissions, CancellationToken ct = default) =>
        SaveRoleAsync<RoleVisibility>(HttpMethod.Put, $"api/roles/{id}/permissions", new { expectedRevision = revision, permissions }, ct);

    private async Task<T> SaveRoleAsync<T>(HttpMethod method, string path, object body, CancellationToken ct) where T : class
    {
        using var response = await SendAsync(method, path, JsonContent.Create(body), ct);
        return await response.Content.ReadFromJsonAsync<T>(ct)
            ?? throw new InvalidOperationException("API did not return the saved role.");
    }

    public void SignOut() => ResetSession(forget: true);

    public Task SignOutAsync(CancellationToken cancellationToken = default) =>
        EndSessionAsync(false, cancellationToken);

    public Task EndSessionOnCloseAsync(CancellationToken cancellationToken) =>
        EndSessionAsync(true, cancellationToken);

    private async Task EndSessionAsync(bool preserveRemembered, CancellationToken cancellationToken)
    {
        CancellationToken session;
        lock (_sessionLock) session = _session.Token;
        try
        {
            var gate = GetRefreshGate(session);
            await gate.WaitAsync(cancellationToken);
            try
            {
                if (preserveRemembered && IsSessionRemembered)
                {
                    ResetSession(session);
                    return;
                }
                var refreshToken = GetTokens(session)?.RefreshToken;
                if (string.IsNullOrWhiteSpace(refreshToken)) return;
                ResetSession(session, forget: true);
                using var response = await httpClient.PostAsJsonAsync("api/auth/logout", new { refreshToken }, cancellationToken);
                await EnsureSuccessWithApiMessageAsync(response, cancellationToken);
            }
            finally { gate.Release(); }
        }
        finally
        {
            if (!preserveRemembered || !IsSessionRemembered) ResetSession(session, forget: !preserveRemembered);
        }
    }

    /// <summary>Address of the server's live-updates hub.</summary>
    public Uri? LiveUpdatesUri => httpClient.BaseAddress is { } baseAddress ? new Uri(baseAddress, "hubs/orders") : null;

    /// <summary>The access token for the live-updates connection, refreshed first when it is about to expire.</summary>
    public async Task<string?> GetAccessTokenAsync()
    {
        CancellationToken session;
        lock (_sessionLock) session = _session.Token;
        var tokens = GetTokens(session);
        if (tokens is null) return httpClient.DefaultRequestHeaders.Authorization?.Parameter;
        if (!string.IsNullOrEmpty(tokens.RefreshToken) && tokens.AccessTokenExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(30))
            tokens = await RefreshAsync(session, tokens, session);
        return tokens.AccessToken;
    }

    private CancellationToken ResetSession(CancellationToken? expected = null, bool expired = false, bool forget = false, bool remember = false)
    {
        CancellationTokenSource previous;
        CancellationToken next;
        lock (_sessionLock)
        {
            if (expected.HasValue && expected.Value != _session.Token) return _session.Token;
            previous = _session;
            _session = new();
            next = _session.Token;
            _refreshGate = new(1);
            _tokens = null;
            _rememberSession = remember;
            if (expired || forget) TryClearRememberedSession();
            _rememberedSessionLease?.Dispose();
            _rememberedSessionLease = null;
            httpClient.DefaultRequestHeaders.Authorization = null;
        }
        previous.Cancel();
        previous.Dispose();
        if (expired) SessionExpired?.Invoke();
        return next;
    }

    private SemaphoreSlim GetRefreshGate(CancellationToken session)
    {
        lock (_sessionLock)
        {
            if (session != _session.Token) throw new OperationCanceledException(session);
            return _refreshGate;
        }
    }

    private LoginResponse? GetTokens(CancellationToken session)
    {
        lock (_sessionLock)
        {
            if (session != _session.Token) throw new OperationCanceledException(session);
            return _tokens;
        }
    }

    private void PersistTokens(CancellationToken session, LoginResponse tokens, bool replaceSavedSession = false)
    {
        lock (_sessionLock)
        {
            if (session != _session.Token) throw new OperationCanceledException(session);
            _tokens = tokens;
            if (sessionStore is null) return;
            if (replaceSavedSession) _rememberedSessionLease ??= sessionStore.TryAcquire();
            if (_rememberedSessionLease is null)
            {
                _rememberSession = false;
                return;
            }
            if (!_rememberSession || string.IsNullOrWhiteSpace(tokens.RefreshToken) ||
                tokens.RefreshTokenExpiresAt is not { } expiresAt)
            {
                StopRemembering();
                return;
            }

            try { sessionStore.Save(new() { RefreshToken = tokens.RefreshToken, ExpiresAt = expiresAt }); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
            {
                StopRemembering();
            }
        }
    }

    private void StopRemembering()
    {
        _rememberSession = false;
        TryClearRememberedSession();
        _rememberedSessionLease?.Dispose();
        _rememberedSessionLease = null;
    }

    private void TryClearRememberedSession()
    {
        if (_rememberedSessionLease is null) return;
        try { sessionStore?.Clear(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static async Task<LoginResponse> ReadTokensAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var tokens = await response.Content.ReadFromJsonAsync<LoginResponse>(ct);
        return tokens is not null && !string.IsNullOrWhiteSpace(tokens.AccessToken)
            ? tokens
            : throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"]);
    }

    public async Task<IReadOnlyList<OrderListItem>> GetOrdersAsync(CancellationToken cancellationToken = default)
    {
        List<OrderSummaryResponse> orders = await GetJsonAsync<List<OrderSummaryResponse>>("api/orders", cancellationToken)
            ?? [];

        return orders.Select(MapOrderSummary).ToList();
    }

    public async Task<OrderDetail?> GetOrderDetailsAsync(int orderId, CancellationToken cancellationToken = default)
    {
        try
        {
            OrderDetailResponse? order = await GetJsonAsync<OrderDetailResponse>($"api/orders/{orderId}", cancellationToken);
            return order is null ? null : MapOrderDetail(order);
        }
        catch (ApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<OrderDetail> CreateOrderAsync(CreateOrderRequest request, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await PostJsonAsync("api/orders", request, cancellationToken);

        OrderDetailResponse? order = await response.Content.ReadFromJsonAsync<OrderDetailResponse>(cancellationToken);
        return order is null
            ? throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"])
            : MapOrderDetail(order);
    }

    public async Task AddOrderItemAsync(int orderId, CreateOrderItemRequest request, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await PostJsonAsync($"api/orders/{orderId}/items", request, cancellationToken);
    }

    public async Task RemoveOrderItemAsync(int orderId, int itemId, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await DeleteAsync($"api/orders/{orderId}/items/{itemId}", cancellationToken);
    }

    public async Task ReplaceOrderItemAsync(int orderId, int itemId, CreateOrderItemRequest request, CancellationToken cancellationToken = default)
    {
        OrderDetail order = await GetOrderDetailsAsync(orderId, cancellationToken)
            ?? throw new InvalidOperationException("Order was not found.");
        if (!order.Items.Any(i => i.Id == itemId && i.ProductId == request.ProductId))
            throw new InvalidOperationException("Order item was not found or its product has changed.");
        await UpdateOrderAsync(orderId, new(order.Version, order.Comment, order.Items.Select(i =>
            new UpdateOrderItemRequest(i.Id, i.ProductId, i.Id == itemId ? request.Quantity : i.Quantity)).ToList()), cancellationToken);
    }

    public async Task<OrderDetail> UpdateOrderAsync(int id, UpdateOrderRequest request, CancellationToken ct = default)
    {
        using var response = await PutJsonAsync($"api/orders/{id}", request, ct);
        var result = await response.Content.ReadFromJsonAsync<OrderDetailResponse>(ct)
            ?? throw new InvalidOperationException("API did not return the updated order.");
        return MapOrderDetail(result);
    }

    public async Task<IReadOnlyList<CustomerListItem>> GetCustomersAsync(CancellationToken ct = default) =>
        await GetJsonAsync<List<CustomerListItem>>("api/customers", ct) ?? [];

    public async Task<CustomerListItem> SaveCustomerAsync(int? id, SaveCustomerRequest request, CancellationToken ct = default)
    {
        using var response = id.HasValue ? await PutJsonAsync($"api/customers/{id}", request, ct) : await PostJsonAsync("api/customers", request, ct);
        return await response.Content.ReadFromJsonAsync<CustomerListItem>(ct) ?? throw new InvalidOperationException("API did not return the customer.");
    }

    public async Task<IReadOnlyList<UserAccount>> GetUsersAsync(CancellationToken ct = default) =>
        await GetJsonAsync<List<UserAccount>>("api/users", ct) ?? [];

    public async Task<UserAccount> CreateUserAsync(CreateUserRequest request, CancellationToken ct = default)
    {
        using var response = await PostJsonAsync("api/users", request, ct);
        return await response.Content.ReadFromJsonAsync<UserAccount>(ct) ?? throw new InvalidOperationException("API did not return the user.");
    }

    public async Task<UserAccount> UpdateUserAsync(int id, SaveUserRequest request, CancellationToken ct = default)
    {
        using var response = await PutJsonAsync($"api/users/{id}", request, ct);
        return await response.Content.ReadFromJsonAsync<UserAccount>(ct) ?? throw new InvalidOperationException("API did not return the user.");
    }

    public async Task ChangeUserPasswordAsync(int id, string password, CancellationToken ct = default)
    {
        using var response = await PutJsonAsync($"api/users/{id}/password", new { password }, ct);
    }

    public async Task<OrderDetail> ChangeOrderStatusAsync(int orderId, string action, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await PostJsonAsync(
            $"api/orders/{orderId}/status",
            new { action },
            cancellationToken);


        OrderDetailResponse? order = await response.Content.ReadFromJsonAsync<OrderDetailResponse>(cancellationToken);
        return order is null
            ? throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"])
            : MapOrderDetail(order);
    }

    public async Task<IReadOnlyList<ProductListItem>> GetProductsAsync(CancellationToken cancellationToken = default)
    {
        List<ProductResponse> products = await GetJsonAsync<List<ProductResponse>>("api/products", cancellationToken) ?? [];

        return products.Select(MapProduct).ToList();
    }

    public async Task<ProductListItem> CreateProductAsync(ProductSaveRequest request, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await PostJsonAsync("api/products", request, cancellationToken);

        ProductResponse? product = await response.Content.ReadFromJsonAsync<ProductResponse>(cancellationToken);
        return product is null
            ? throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"])
            : MapProduct(product);
    }

    public async Task<ProductListItem> UpdateProductAsync(int productId, ProductSaveRequest request, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await PutJsonAsync($"api/products/{productId}", request, cancellationToken);

        ProductResponse? product = await response.Content.ReadFromJsonAsync<ProductResponse>(cancellationToken);
        return product is null
            ? throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"])
            : MapProduct(product);
    }

    public async Task<ProductStock> GetProductStockAsync(int productId, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await GetAsync($"api/products/{productId}/stock", cancellationToken);

        ProductStockResponse? stock = await response.Content.ReadFromJsonAsync<ProductStockResponse>(cancellationToken);
        return stock is null
            ? throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"])
            : new ProductStock { ProductId = stock.ProductId, Quantity = stock.Quantity };
    }

    public async Task<ProductStock> UpdateProductStockAsync(int productId, int quantity, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await PutJsonAsync(
            $"api/products/{productId}/stock",
            new { quantity },
            cancellationToken);

        ProductStockResponse? stock = await response.Content.ReadFromJsonAsync<ProductStockResponse>(cancellationToken);
        return stock is null
            ? throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"])
            : new ProductStock { ProductId = stock.ProductId, Quantity = stock.Quantity };
    }

    public async Task<ReportSummary> GetOrdersReportAsync(DateTime? from = null, DateTime? to = null, CancellationToken cancellationToken = default)
    {
        OrderReportResponse? report = await GetJsonAsync<OrderReportResponse>(
            $"api/reports/orders{BuildDateRangeQuery(from, to)}",
            cancellationToken);
        return report is null
            ? throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"])
            : new ReportSummary
            {
                TotalOrders = report.TotalOrders,
                NewOrders = report.NewOrders,
                OrdersInProgress = report.OrdersInProgress,
                ShippedOrders = report.ShippedOrders,
                InvoicedOrders = report.InvoicedOrders,
                CancelledOrders = report.CancelledOrders,
                TotalAmount = report.TotalAmount,
                AverageOrderAmount = report.AverageOrderAmount,
                LowStockProducts = report.LowStockProducts,
                TopProductName = report.TopProductName,
                TopProductQuantity = report.TopProductQuantity
            };
    }

    public async Task<(DateTime Date, int TotalOrders, decimal TotalAmount, IReadOnlyList<TodayOrderReportItem> Orders)> GetTodayOrdersReportAsync(DateTime date, CancellationToken cancellationToken = default)
    {
        TodayOrdersReportResponse? report = await GetJsonAsync<TodayOrdersReportResponse>(
            "api/reports/orders/today?kyiv=true&date=" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            cancellationToken);

        if (report is null)
        {
            throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"]);
        }

        return (report.Date, report.TotalOrders, report.TotalAmount, report.Orders.Select(MapTodayOrder).ToList());
    }

    public async Task<IReadOnlyList<ProductSalesReportItem>> GetProductSalesReportAsync(DateTime? from = null, DateTime? to = null, CancellationToken cancellationToken = default)
    {
        List<ProductSalesReportResponse> products = await GetJsonAsync<List<ProductSalesReportResponse>>(
            $"api/reports/products{BuildDateRangeQuery(from, to)}",
            cancellationToken) ?? [];

        return products.Select(item => new ProductSalesReportItem
        {
            ProductId = item.ProductId,
            ProductName = item.ProductName,
            CategoryName = item.CategoryName,
            Quantity = item.Quantity,
            TotalAmount = item.TotalAmount
        }).ToList();
    }

    public async Task<IReadOnlyList<LowStockProductReportItem>> GetLowStockReportAsync(CancellationToken cancellationToken = default)
    {
        List<LowStockProductReportResponse> products = await GetJsonAsync<List<LowStockProductReportResponse>>(
            "api/reports/low-stock",
            cancellationToken) ?? [];

        return products.Select(item => new LowStockProductReportItem
        {
            ProductId = item.ProductId,
            ProductName = item.ProductName,
            CategoryName = item.CategoryName,
            Quantity = item.Quantity,
            Price = item.Price
        }).ToList();
    }

    public async Task<string> GetManagerSummaryReportAsync(DateTime? from = null, DateTime? to = null, CancellationToken cancellationToken = default)
    {
        ManagerSummaryReportResponse? report = await GetJsonAsync<ManagerSummaryReportResponse>(
            $"api/reports/manager-summary{BuildDateRangeQuery(from, to)}",
            cancellationToken);

        return report?.Text ?? string.Empty;
    }

    private static string BuildDateRangeQuery(DateTime? from, DateTime? to)
    {
        if (from?.Date > to?.Date)
            throw new ArgumentException(LocalizationManager.Instance["InvalidReportRange"]);
        List<string> parts = ["kyiv=true"];

        if (from.HasValue)
        {
            parts.Add("from=" + from.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        if (to.HasValue)
        {
            parts.Add("to=" + to.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        return $"?{string.Join("&", parts)}";
    }

    private static OrderListItem MapOrderSummary(OrderSummaryResponse order)
    {
        return new OrderListItem
        {
            Id = order.Id,
            CustomerId = order.CustomerId,
            Number = order.OrderNumber,
            CreatedAt = order.CreatedAt,
            Customer = order.CustomerFullName,
            Status = order.StatusCode,
            StatusName = order.StatusName,
            StatusCategory = order.StatusCategory,
            IsStatusFinal = order.IsStatusFinal,
            CurrencyCode = order.CurrencyCode,
            Total = order.TotalAmount
        };
    }

    private static OrderDetail MapOrderDetail(OrderDetailResponse order)
    {
        return new OrderDetail
        {
            Version = order.Version,
            Id = order.Id,
            CustomerId = order.CustomerId,
            Number = order.OrderNumber,
            CreatedAt = order.CreatedAt,
            Customer = order.CustomerFullName,
            Status = order.StatusCode,
            StatusName = order.StatusName,
            CanEditItems = order.CanEditItems,
            StatusCategory = order.StatusCategory,
            IsStatusFinal = order.IsStatusFinal,
            CurrencyCode = order.CurrencyCode,
            Total = order.TotalAmount,
            Comment = order.Comment,
            CustomerPhone = order.CustomerPhone,
            CustomerEmail = order.CustomerEmail,
            CustomerAddress = order.CustomerAddress,
            UpdatedAt = order.UpdatedAt,
            CreatedByUserId = order.CreatedByUserId,
            Items = order.Items.Select(item => new OrderDetailItem
            {
                Id = item.Id,
                ProductId = item.ProductId,
                ProductName = item.ProductName,
                Quantity = item.Quantity,
                UnitPrice = item.UnitPrice,
                CurrencyCode = item.CurrencyCode,
                LineTotal = item.LineTotal
            }).ToList(),
            StatusHistory = OrderStatusHistoryItem.Timeline(order.StatusHistory.Select(history => new OrderStatusHistoryItem
            {
                PreviousStatus = history.PreviousStatusCode ?? "-",
                PreviousStatusName = history.PreviousStatusName,
                NewStatus = history.NewStatusCode,
                NewStatusName = history.NewStatusName,
                ChangedBy = history.ChangedByUserFullName,
                ChangedAt = history.ChangedAt,
                Comment = history.Comment
            }), order.IsStatusFinal, DateTime.UtcNow)
        };
    }

    private static ProductListItem MapProduct(ProductResponse product)
    {
        return new ProductListItem
        {
            Id = product.Id,
            Name = product.Name,
            Category = product.CategoryName,
            Price = product.Price,
            CurrencyCode = product.CurrencyCode,
            Quantity = product.Quantity,
            IsActive = product.IsActive
        };
    }

    private static TodayOrderReportItem MapTodayOrder(OrderReportItemResponse order)
    {
        return new TodayOrderReportItem
        {
            Id = order.Id,
            OrderNumber = order.OrderNumber,
            CustomerFullName = order.CustomerFullName,
            StatusCode = order.StatusCode,
            StatusName = order.StatusName,
            TotalAmount = order.TotalAmount,
            CreatedAt = order.CreatedAt
        };
    }

    private static async Task EnsureSuccessWithApiMessageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        List<string> messages = [];
        try
        {
            using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            if (json.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException("Expected an error object.");
            foreach (string key in new[] { "message", "detail", "title" })
                if (json.RootElement.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
                {
                    messages.Add(value.GetString()!);
                    break;
                }
            if (json.RootElement.TryGetProperty("errors", out JsonElement errors) && errors.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty field in errors.EnumerateObject())
                    if (field.Value.ValueKind == JsonValueKind.Array)
                        messages.AddRange(field.Value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!));
        }
        catch (JsonException)
        {
            // Fall through to the generic HTTP error when the API did not return JSON.
        }

        string message = messages.Count == 0
            ? LocalizationManager.Instance.Format("ApiStatusError", (int)response.StatusCode, response.ReasonPhrase ?? "")
            : string.Join(" ", messages.Distinct());

        throw new ApiException(message, response.StatusCode);
    }

    private async Task<T?> GetJsonAsync<T>(string path, CancellationToken ct)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, path, null, ct);
        return await response.Content.ReadFromJsonAsync<T>(ct);
    }

    private Task<HttpResponseMessage> PostJsonAsync<T>(string path, T body, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, path, JsonContent.Create(body), ct);

    private Task<HttpResponseMessage> PutJsonAsync<T>(string path, T body, CancellationToken ct) =>
        SendAsync(HttpMethod.Put, path, JsonContent.Create(body), ct);

    private Task<HttpResponseMessage> GetAsync(string path, CancellationToken ct) => SendAsync(HttpMethod.Get, path, null, ct);
    private Task<HttpResponseMessage> DeleteAsync(string path, CancellationToken ct) => SendAsync(HttpMethod.Delete, path, null, ct);

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? body, CancellationToken ct,
        Action<HttpRequestMessage>? configure = null)
    {
        using var content = body;
        CancellationToken session;
        lock (_sessionLock) session = _session.Token;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, session);
        var tokens = GetTokens(session);
        if (tokens is null && httpClient.DefaultRequestHeaders.Authorization is null)
            throw SessionExpiredError();

        bool refreshAttempted = false;
        if (tokens is not null &&
            (tokens.AccessTokenExpiresAt <= DateTimeOffset.UtcNow ||
             (!string.IsNullOrEmpty(tokens.RefreshToken) && tokens.AccessTokenExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(30))))
        {
            refreshAttempted = true;
            tokens = await RefreshAsync(session, tokens, linked.Token);
        }

        var response = await SendOnceAsync(tokens);
        try
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized && tokens is not null &&
                (!refreshAttempted || !ReferenceEquals(GetTokens(session), tokens)))
            {
                response.Dispose();
                tokens = await RefreshAsync(session, tokens, linked.Token);
                response = await SendOnceAsync(tokens);
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized &&
                ReferenceEquals(GetTokens(session), tokens))
                ResetSession(session, expired: true);
            if (response.StatusCode == HttpStatusCode.Forbidden && path != "api/auth/me/permissions" && !session.IsCancellationRequested)
                AccessDenied?.Invoke();
            await EnsureSuccessWithApiMessageAsync(response, ct);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }

        async Task<HttpResponseMessage> SendOnceAsync(LoginResponse? credentials)
        {
            using var request = new HttpRequestMessage(method, path) { Content = content };
            if (credentials is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue(credentials.TokenType, credentials.AccessToken);
            configure?.Invoke(request);
            try { return await httpClient.SendAsync(request, linked.Token); }
            finally { request.Content = null; } // the caller owns JSON content across a possible 401 retry
        }
    }

    private async Task<LoginResponse> RefreshAsync(CancellationToken session, LoginResponse observed, CancellationToken ct)
    {
        var gate = GetRefreshGate(session);
        await gate.WaitAsync(ct);
        try
        {
            var current = GetTokens(session) ?? throw SessionExpiredError();
            if (!ReferenceEquals(current, observed)) return current;
            if (string.IsNullOrWhiteSpace(current.RefreshToken) || current.RefreshTokenExpiresAt is null ||
                current.RefreshTokenExpiresAt <= DateTimeOffset.UtcNow)
            {
                ResetSession(session, expired: true);
                throw SessionExpiredError();
            }

            try
            {
                using var response = await httpClient.PostAsJsonAsync("api/auth/refresh", new { current.RefreshToken }, session);
                await EnsureSuccessWithApiMessageAsync(response, session);
                var refreshed = await ReadTokensAsync(response, session);
                if (string.IsNullOrWhiteSpace(refreshed.RefreshToken) ||
                    refreshed.AccessTokenExpiresAt is null || refreshed.RefreshTokenExpiresAt is null)
                    throw new InvalidOperationException(LocalizationManager.Instance["ApiNoData"]);
                PersistTokens(session, refreshed);
                return refreshed;
            }
            catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw; // a rate-limited request has not consumed the refresh token
            }
            catch
            {
                // A timeout may mean the server already rotated this token. Never send it again.
                ResetSession(session, expired: true);
                throw;
            }
        }
        finally { gate.Release(); }
    }

    private static ApiException SessionExpiredError() =>
        new(LocalizationManager.Instance["SessionExpired"], HttpStatusCode.Unauthorized);

    private sealed class OrderSummaryResponse
    {
        public int Id { get; set; }

        public string OrderNumber { get; set; } = string.Empty;

        public string StatusCode { get; set; } = string.Empty;
        public string? StatusName { get; set; }
        public string? StatusCategory { get; set; }
        public bool IsStatusFinal { get; set; }
        public string CurrencyCode { get; set; } = "UAH";

        public string CustomerFullName { get; set; } = string.Empty;

        public int CustomerId { get; set; }

        public decimal TotalAmount { get; set; }

        public DateTime CreatedAt { get; set; }
    }

    private sealed class OrderDetailResponse
    {
        public string Version { get; set; } = "";
        public string? CustomerPhone { get; set; }
        public string? CustomerEmail { get; set; }
        public string? CustomerAddress { get; set; }
        public DateTime UpdatedAt { get; set; }
        public int CreatedByUserId { get; set; }
        public int Id { get; set; }

        public string OrderNumber { get; set; } = string.Empty;

        public string StatusCode { get; set; } = string.Empty;
        public string? StatusName { get; set; }
        public bool? CanEditItems { get; set; }
        public string? StatusCategory { get; set; }
        public bool IsStatusFinal { get; set; }
        public string CurrencyCode { get; set; } = "UAH";

        public string CustomerFullName { get; set; } = string.Empty;

        public int CustomerId { get; set; }

        public decimal TotalAmount { get; set; }

        public string? Comment { get; set; }

        public DateTime CreatedAt { get; set; }

        public List<OrderItemResponse> Items { get; set; } = [];

        public List<OrderStatusHistoryResponse> StatusHistory { get; set; } = [];
    }

    private sealed class ProductResponse
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public string CategoryName { get; set; } = string.Empty;

        public decimal Price { get; set; }

        public string CurrencyCode { get; set; } = string.Empty;

        public int Quantity { get; set; }

        public bool IsActive { get; set; }
    }

    private sealed class ProductStockResponse
    {
        public int ProductId { get; set; }

        public int Quantity { get; set; }
    }

    private sealed class OrderReportResponse
    {
        public int TotalOrders { get; set; }

        public int NewOrders { get; set; }

        public int OrdersInProgress { get; set; }

        public int ShippedOrders { get; set; }

        public int InvoicedOrders { get; set; }

        public int CancelledOrders { get; set; }

        public decimal TotalAmount { get; set; }

        public decimal AverageOrderAmount { get; set; }

        public int LowStockProducts { get; set; }

        public string TopProductName { get; set; } = string.Empty;

        public int TopProductQuantity { get; set; }
    }

    private sealed class TodayOrdersReportResponse
    {
        public DateTime Date { get; set; }

        public int TotalOrders { get; set; }

        public decimal TotalAmount { get; set; }

        public List<OrderReportItemResponse> Orders { get; set; } = [];
    }

    private sealed class OrderReportItemResponse
    {
        public int Id { get; set; }

        public string OrderNumber { get; set; } = string.Empty;

        public string CustomerFullName { get; set; } = string.Empty;

        public string StatusCode { get; set; } = string.Empty;
        public bool IsStatusFinal { get; set; }
        public string CurrencyCode { get; set; } = "UAH";

        public string StatusName { get; set; } = string.Empty;

        public decimal TotalAmount { get; set; }

        public DateTime CreatedAt { get; set; }
    }

    private sealed class ProductSalesReportResponse
    {
        public int ProductId { get; set; }

        public string ProductName { get; set; } = string.Empty;

        public string CategoryName { get; set; } = string.Empty;

        public int Quantity { get; set; }

        public decimal TotalAmount { get; set; }
    }

    private sealed class LowStockProductReportResponse
    {
        public int ProductId { get; set; }

        public string ProductName { get; set; } = string.Empty;

        public string CategoryName { get; set; } = string.Empty;

        public int Quantity { get; set; }

        public decimal Price { get; set; }
    }

    private sealed class ManagerSummaryReportResponse
    {
        public DateTimeOffset? GeneratedAt { get; set; }
        public DateTimeOffset? CreatedAt { get; set; }

        public string Text { get; set; } = string.Empty;
    }

    private sealed class OrderItemResponse
    {
        public string CurrencyCode { get; set; } = "UAH";
        public int Id { get; set; }

        public int ProductId { get; set; }

        public string ProductName { get; set; } = string.Empty;

        public int Quantity { get; set; }

        public decimal UnitPrice { get; set; }

        public decimal LineTotal { get; set; }
    }

    private sealed class OrderStatusHistoryResponse
    {
        public string? PreviousStatusCode { get; set; }
        public string? PreviousStatusName { get; set; }

        public string NewStatusCode { get; set; } = string.Empty;
        public string? NewStatusName { get; set; }

        public string ChangedByUserFullName { get; set; } = string.Empty;

        public DateTime ChangedAt { get; set; }

        public string? Comment { get; set; }
    }

    private sealed record LoginRequest(string Login, string Password);

    private sealed class LoginResponse
    {
        public DateTimeOffset? AccessTokenExpiresAt { get; set; }
        public string AccessToken { get; set; } = string.Empty;
        public string? RefreshToken { get; set; }
        public DateTimeOffset? RefreshTokenExpiresAt { get; set; }

        public string TokenType { get; set; } = "Bearer";
    }

    private sealed class CurrentUserResponse
    {
        public int Id { get; set; }
        public string Login { get; set; } = string.Empty;

        public string FullName { get; set; } = string.Empty;

        public string Role { get; set; } = string.Empty;
        public IReadOnlyList<string>? Permissions { get; set; }
    }
}
