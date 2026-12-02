using GoymenERP.Api.Endpoints;
using Microsoft.Net.Http.Headers;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>
/// Keep JSON-only Purchasing commands private even when routing rejects their media type before the owner runs: the
/// unordered occurrence commands and the two mixed-order mutations (service memberships, service price revisions),
/// whose <c>Accepts</c> metadata lets routing answer 415 before the handler sets <c>private, no-store</c>.
/// </summary>
public sealed class PurchaseUnorderedAcceptanceTransportMiddleware(RequestDelegate next)
{
    private static readonly string[] MixedOrderMutations = ["service-memberships", "service-price-revisions"];

    public async Task InvokeAsync(HttpContext context)
    {
        if (HttpMethods.IsPost(context.Request.Method)
            && (context.Request.Path.StartsWithSegments(PurchasingEndpoints.UnorderedAcceptancesPath, StringComparison.OrdinalIgnoreCase)
                || IsMixedOrderMutation(context.Request.Path)))
        {
            context.Response.OnStarting(static state =>
            {
                var headers = ((HttpContext)state).Response.Headers;
                headers[HeaderNames.CacheControl] = "private, no-store";
                headers[HeaderNames.Pragma] = "no-cache";
                headers.Remove(HeaderNames.ETag);
                headers.Remove(HeaderNames.LastModified);
                headers.Remove(HeaderNames.Expires);
                return Task.CompletedTask;
            }, context);
        }

        await next(context);
    }

    // {OrdersPath}/{id:guid}/{mutation}, with routing's optional trailing slash and case-insensitive literals.
    internal static bool IsMixedOrderMutation(PathString path)
    {
        if (!path.StartsWithSegments(PurchasingEndpoints.OrdersPath, StringComparison.OrdinalIgnoreCase, out var rest)
            || rest.Value is not { } value)
            return false;
        var segments = value.Split('/');
        if (segments is [_, _, _, ""]) segments = segments[..3];
        return segments is ["", var id, var mutation] && Guid.TryParse(id, out _)
            && MixedOrderMutations.Contains(mutation, StringComparer.OrdinalIgnoreCase);
    }
}
