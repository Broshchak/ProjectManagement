using Application.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.SignalR;
using WebApi.Security;

namespace WebApi.Realtime;

/// <summary>
/// Clients connect here to hear when orders change, so boards and lists refresh without polling.
/// The message carries no order data: clients reload through the normal API, which checks their permissions.
/// </summary>
[HasPermission(Permissions.OrdersRead)]
public sealed class OrdersHub : Hub
{
    public const string Path = "/hubs/orders";
    public const string OrdersChanged = "OrdersChanged";
}

/// <summary>After an order request succeeds (any method except GET), tells every connected client that orders changed.</summary>
public sealed class NotifyOrdersChangedAttribute : ActionFilterAttribute
{
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        if (HttpMethods.IsGet(context.HttpContext.Request.Method) || executed.Exception is not null) return;
        if (executed.Result is not IStatusCodeActionResult { StatusCode: >= 200 and < 300 }) return;

        var hub = context.HttpContext.RequestServices.GetRequiredService<IHubContext<OrdersHub>>();
        // The change is already saved; a client that misses this ping catches up on its next refresh.
        await hub.Clients.All.SendAsync(OrdersHub.OrdersChanged, CancellationToken.None);
    }
}
