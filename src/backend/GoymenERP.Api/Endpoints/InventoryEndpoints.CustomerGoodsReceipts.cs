using System.Text.Json;
using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

public static partial class InventoryEndpoints
{
    /// <summary>
    /// URT-D38 (AG-042) customer goods receipt: record, undo one line, read one, list the newest. The opening/scrap transport
    /// shape: one canonical <c>Idempotency-Key</c>; 201 with the receipt, 200 with the receipt as it stands plus the replay
    /// headers for the same key and content; 401/403/404 are code-less; 400/409/422/503 carry the owner's closed code
    /// (<see cref="InventoryCustomerGoodsReceiptHttpCodesV1"/>), any other owner answer is a code-less 503.
    /// </summary>
    private static void MapCustomerGoodsReceiptEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(InventoryCustomerGoodsReceiptApiV1.Path, async (HttpContext context,
                IInventoryCustomerGoodsReceiptServiceV1 receipts, IOrganizationLocationDisplayReaderV1 locations, ICurrentUser user,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(context.Response);
                var read = await ReadCustomerReceiptBodyAsync<RecordInventoryCustomerGoodsReceiptV1>(context, correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var result = await receipts.RecordAsync(read.Request!, StockCountTransport(user, correlation, read.Key,
                        ErpPermissions.InventoryCustomerGoodsReceiptRecord), cancellationToken);
                    return await CustomerReceiptResultAsync(context, result, locations, cancellationToken);
                }
                catch (InventoryCustomerGoodsReceiptException exception)
                {
                    return CustomerReceiptProblem(exception, correlation, InventoryCustomerGoodsReceiptHttpCodesV1.Record409Codes);
                }
            })
            .WithName(InventoryCustomerGoodsReceiptApiV1.RecordOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryCustomerGoodsReceiptRecord)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<RecordInventoryCustomerGoodsReceiptV1>("application/json")
            .Produces<InventoryCustomerGoodsReceiptViewV1>(StatusCodes.Status201Created)
            .Produces<InventoryCustomerGoodsReceiptViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.Status400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.Record409Codes))
            .ProducesErpUnprocessableEntity(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.Record422Codes))
            .ProducesErpServiceUnavailable(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(InventoryCustomerGoodsReceiptApiV1.ReversalPath, async (Guid receiptId, Guid lineId, HttpContext context,
                IInventoryCustomerGoodsReceiptServiceV1 receipts, IOrganizationLocationDisplayReaderV1 locations, ICurrentUser user,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(context.Response);
                var read = await ReadCustomerReceiptBodyAsync<ReverseInventoryCustomerGoodsReceiptLineV1>(context, correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var result = await receipts.ReverseLineAsync(receiptId, lineId, read.Request!, StockCountTransport(user,
                        correlation, read.Key, ErpPermissions.InventoryCustomerGoodsReceiptReverse), cancellationToken);
                    return await CustomerReceiptResultAsync(context, result, locations, cancellationToken);
                }
                catch (InventoryCustomerGoodsReceiptException exception)
                {
                    return CustomerReceiptProblem(exception, correlation, InventoryCustomerGoodsReceiptHttpCodesV1.Reverse409Codes);
                }
            })
            .WithName(InventoryCustomerGoodsReceiptApiV1.ReverseOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryCustomerGoodsReceiptReverse)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<ReverseInventoryCustomerGoodsReceiptLineV1>("application/json")
            .Produces<InventoryCustomerGoodsReceiptViewV1>(StatusCodes.Status201Created)
            .Produces<InventoryCustomerGoodsReceiptViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryCustomerGoodsReceiptCodesV1.ValidationFailed)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.Reverse409Codes))
            .ProducesErpServiceUnavailable(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(InventoryCustomerGoodsReceiptApiV1.DetailPath, async (Guid receiptId, HttpContext context,
                IInventoryCustomerGoodsReceiptServiceV1 receipts, IOrganizationLocationDisplayReaderV1 locations,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(context.Response);
                try
                {
                    return Results.Json(await WithLocationAsync(await receipts.ReadAsync(receiptId, cancellationToken), locations,
                        cancellationToken), StockCountJson);
                }
                catch (InventoryCustomerGoodsReceiptException exception)
                {
                    return CustomerReceiptProblem(exception, correlation, NoCustomerReceiptConflict);
                }
            })
            .WithName(InventoryCustomerGoodsReceiptApiV1.ReadOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead)
            .Produces<InventoryCustomerGoodsReceiptViewV1>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(InventoryCustomerGoodsReceiptApiV1.Path, async (HttpContext context,
                IInventoryCustomerGoodsReceiptServiceV1 receipts, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(context.Response);
                try
                {
                    return Results.Json(await receipts.ListAsync(cancellationToken), StockCountJson);
                }
                catch (InventoryCustomerGoodsReceiptException exception)
                {
                    return CustomerReceiptProblem(exception, correlation, NoCustomerReceiptConflict);
                }
            })
            .WithName(InventoryCustomerGoodsReceiptApiV1.ListOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead)
            .Produces<InventoryCustomerGoodsReceiptListV1>()
            .ProducesErpServiceUnavailable(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapPost(InventoryCustomerGoodsReceiptApiV1.ArrivalsPath, async (HttpContext context,
                IInventoryCustomerGoodsReceiptServiceV1 receipts, IOrganizationLocationDisplayReaderV1 locations, ICurrentUser user,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(context.Response);
                var read = await ReadCustomerReceiptBodyAsync<RecordInventoryCustomerGoodsArrivalV1>(context, correlation, cancellationToken);
                if (read.Problem is not null) return read.Problem;
                try
                {
                    var result = await receipts.RecordArrivalAsync(read.Request!, StockCountTransport(user, correlation, read.Key,
                        ErpPermissions.InventoryCustomerGoodsReceiptRecord), cancellationToken);
                    if (result.IsReplay) ApplyReplayHeaders(context, result.OriginalCorrelationId);
                    var named = await WithLocationsAsync(result.Arrival.CompanyId, [result.Arrival], locations, cancellationToken);
                    return Results.Json(named[0], StockCountJson,
                        statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
                }
                catch (InventoryCustomerGoodsReceiptException exception)
                {
                    return CustomerReceiptProblem(exception, correlation, InventoryCustomerGoodsReceiptHttpCodesV1.RecordArrival409Codes);
                }
            })
            .WithName(InventoryCustomerGoodsReceiptApiV1.RecordArrivalOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryCustomerGoodsReceiptRecord)
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<RecordInventoryCustomerGoodsArrivalV1>("application/json")
            .Produces<InventoryCustomerGoodsArrivalViewV1>(StatusCodes.Status201Created)
            .Produces<InventoryCustomerGoodsArrivalViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.RecordArrival400Codes))
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.RecordArrival409Codes))
            .ProducesErpUnprocessableEntity(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.RecordArrival422Codes))
            .ProducesErpServiceUnavailable(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        endpoints.MapGet(InventoryCustomerGoodsReceiptApiV1.ArrivalsPath, async (HttpContext context,
                IInventoryCustomerGoodsReceiptServiceV1 receipts, IOrganizationLocationDisplayReaderV1 locations,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(context.Response);
                try
                {
                    var list = await receipts.ListArrivalsAsync(cancellationToken);
                    return Results.Json(list with
                    {
                        Items = await WithLocationsAsync(list.CompanyId, list.Items, locations, cancellationToken),
                    }, StockCountJson);
                }
                catch (InventoryCustomerGoodsReceiptException exception)
                {
                    return CustomerReceiptProblem(exception, correlation, NoCustomerReceiptConflict);
                }
            })
            .WithName(InventoryCustomerGoodsReceiptApiV1.ListArrivalsOperationId)
            .WithTags("Inventory")
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead)
            .Produces<InventoryCustomerGoodsArrivalListV1>()
            .ProducesErpServiceUnavailable(CustomerReceiptCodes(InventoryCustomerGoodsReceiptHttpCodesV1.Status503Codes))
            .ProducesErpAuthenticatedProblems();

        InventoryReferenceEndpoints.MapCustomerReceiptReferenceEndpoints(endpoints);
    }

    private static readonly HashSet<string> NoCustomerReceiptConflict = new(StringComparer.Ordinal);

    private static string[] CustomerReceiptCodes(IReadOnlySet<string> codes) => [.. codes.Order(StringComparer.Ordinal)];

    private static async Task<(T? Request, string Key, IResult? Problem)> ReadCustomerReceiptBodyAsync<T>(HttpContext context,
        ICorrelationContext correlation, CancellationToken cancellationToken)
        where T : class
    {
        var invalid = new InventoryCustomerGoodsReceiptException(400, InventoryCustomerGoodsReceiptCodesV1.ValidationFailed);
        if (!TryReadIdempotencyKey(context.Request.Headers, out var key) || !correlation.IsResolved)
        {
            return (null, string.Empty, CustomerReceiptProblem(invalid, correlation, NoCustomerReceiptConflict));
        }

        if (!context.Request.HasJsonContentType())
        {
            return (null, key, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        }

        try
        {
            return await JsonSerializer.DeserializeAsync<T>(context.Request.Body, StockCountJson, cancellationToken) is { } request
                ? (request, key, null) : (null, key, CustomerReceiptProblem(invalid, correlation, NoCustomerReceiptConflict));
        }
        catch (JsonException)
        {
            return (null, key, CustomerReceiptProblem(invalid, correlation, NoCustomerReceiptConflict));
        }
    }

    private static async Task<IResult> CustomerReceiptResultAsync(HttpContext context, InventoryCustomerGoodsReceiptResultV1 result,
        IOrganizationLocationDisplayReaderV1 locations, CancellationToken cancellationToken)
    {
        if (result.IsReplay) ApplyReplayHeaders(context, result.OriginalCorrelationId);
        return Results.Json(await WithLocationAsync(result.Receipt, locations, cancellationToken), StockCountJson,
            statusCode: result.IsReplay ? StatusCodes.Status200OK : StatusCodes.Status201Created);
    }

    /// <summary>Organization's name of the receipt location. A name that cannot be read stays null; the committed receipt is still answered.</summary>
    private static async Task<InventoryCustomerGoodsReceiptViewV1> WithLocationAsync(InventoryCustomerGoodsReceiptViewV1 receipt,
        IOrganizationLocationDisplayReaderV1 locations, CancellationToken cancellationToken)
    {
        try
        {
            var named = await locations.ReadAsync(receipt.CompanyId, [receipt.LocationId], cancellationToken);
            return named.SingleOrDefault(item => item.LocationId == receipt.LocationId) is { } location
                ? receipt with { LocationCode = location.LocationCode, LocationName = location.LocationName } : receipt;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return receipt;
        }
    }

    /// <summary>The waiting places by name, with the same rule: an unreadable name stays null.</summary>
    private static async Task<IReadOnlyList<InventoryCustomerGoodsArrivalViewV1>> WithLocationsAsync(Guid companyId,
        IReadOnlyList<InventoryCustomerGoodsArrivalViewV1> arrivals, IOrganizationLocationDisplayReaderV1 locations,
        CancellationToken cancellationToken)
    {
        if (arrivals.Count == 0) return arrivals;
        try
        {
            var named = (await locations.ReadAsync(companyId, [.. arrivals.Select(item => item.LocationId).Distinct()], cancellationToken))
                .ToDictionary(item => item.LocationId);
            return [.. arrivals.Select(item => named.TryGetValue(item.LocationId, out var location)
                ? item with { LocationCode = location.LocationCode, LocationName = location.LocationName } : item)];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return arrivals;
        }
    }

    private static IResult CustomerReceiptProblem(InventoryCustomerGoodsReceiptException exception, ICorrelationContext correlation,
        IReadOnlySet<string> conflicts)
    {
        if (exception.Status is 401 or 403 or 404)
        {
            return Results.Problem(statusCode: exception.Status);
        }

        var accepted = exception.Status switch
        {
            400 => InventoryCustomerGoodsReceiptHttpCodesV1.Status400Codes.Contains(exception.Code),
            409 => conflicts.Contains(exception.Code),
            422 => InventoryCustomerGoodsReceiptHttpCodesV1.Record422Codes.Contains(exception.Code),
            503 => InventoryCustomerGoodsReceiptHttpCodesV1.Status503Codes.Contains(exception.Code),
            _ => false,
        };
        if (!accepted)
        {
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var extensions = new Dictionary<string, object?>
        {
            ["code"] = exception.Code,
            ["correlationId"] = correlation.IsResolved ? correlation.CorrelationId : null,
        };
        if (exception.Issues.Count > 0)
        {
            extensions["issues"] = exception.Issues;
        }

        var detail = InventoryRuntime.InventoryPhysicalStockRefusalProblem.Apply(exception.Status, exception, extensions);
        return Results.Problem(statusCode: exception.Status, detail: detail, extensions: extensions);
    }
}
