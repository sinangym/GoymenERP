using System.Globalization;
using System.Text.Json;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    private static void MapIncomingInvoiceUnorderedMatching(RouteGroupBuilder group)
    {
        group.MapGet("/{id:guid}/unordered-match-options", async (Guid id, string expectedVersion, int? pageIndex,
            HttpContext context, [FromServices] IPurchaseIncomingInvoiceWorkflowV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (!PurchaseUnorderedInvoiceMatchContractV1.ValidOptions(expectedVersion, pageIndex ?? 0)
                || context.Request.Query.Keys.Any(x => x is not ("expectedVersion" or "pageIndex"))
                || context.Request.Query["expectedVersion"].Count != 1 || context.Request.Query["pageIndex"].Count > 1
                || context.Request.Query.TryGetValue("pageIndex", out var page) && page[0] != (pageIndex ?? 0).ToString(CultureInfo.InvariantCulture))
                return Problem(400, "validation_failed", correlation);
            try { return Results.Json(await service.ReadUnorderedMatchOptionsAsync(id, expectedVersion, pageIndex ?? 0, token), PurchasingJson.Options); }
            catch (PurchasingServiceException error) { return Problem(context, error, correlation); }
        }).WithName("GetPurchaseIncomingInvoiceUnorderedMatchOptionsV1")
            .RequireAuthorization(PurchaseIncomingInvoicePermissionNamesV1.Match).Produces<PurchaseUnorderedInvoiceMatchOptionsV1>()
            .ProducesErpBadRequest("validation_failed").AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound().ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();

        group.MapGet("/{id:guid}/unordered-service-match-options", async (Guid id, string expectedVersion, int? pageIndex,
            HttpContext context, [FromServices] IPurchaseIncomingInvoiceWorkflowV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (!PurchaseUnorderedInvoiceMatchContractV1.ValidOptions(expectedVersion, pageIndex ?? 0)
                || context.Request.Query.Keys.Any(x => x is not ("expectedVersion" or "pageIndex"))
                || context.Request.Query["expectedVersion"].Count != 1 || context.Request.Query["pageIndex"].Count > 1
                || context.Request.Query.TryGetValue("pageIndex", out var page) && page[0] != (pageIndex ?? 0).ToString(CultureInfo.InvariantCulture))
                return Problem(400, "validation_failed", correlation);
            try { return Results.Json(await service.ReadUnorderedServiceMatchOptionsAsync(id, expectedVersion, pageIndex ?? 0, token), PurchasingJson.Options); }
            catch (PurchasingServiceException error) { return Problem(context, error, correlation); }
        }).WithName("GetPurchaseIncomingInvoiceUnorderedServiceMatchOptionsV1")
            .RequireAuthorization(PurchaseIncomingInvoicePermissionNamesV1.Match).Produces<PurchaseUnorderedServiceInvoiceMatchOptionsV1>()
            .ProducesErpBadRequest("validation_failed").AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound().ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();

        InvoiceMutation(group.MapPost("/{id:guid}/unordered-mixed-matching", (Guid id, HttpContext context,
            [FromServices] IPurchaseIncomingInvoiceWorkflowV1 service, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Count != 0) return Task.FromResult(Problem(400, "validation_failed", correlation));
            return MutateAsync(context, correlation, ReadUnorderedMixedInvoiceMatch,
                async (request, metadata) => PurchaseIncomingInvoiceWireV1.Response(
                    await service.MatchUnorderedMixedAsync(id, request, metadata, token)), token);
        }).WithName("MatchPurchaseIncomingInvoiceUnorderedMixedV1")
            .RequireAuthorization(PurchaseIncomingInvoicePermissionNamesV1.Match)
            .Accepts<PurchaseIncomingInvoiceUnorderedMixedMatchRequestV1>("application/json"));

        InvoiceMutation(group.MapPost("/{id:guid}/unordered-service-matching", (Guid id, HttpContext context,
            [FromServices] IPurchaseIncomingInvoiceWorkflowV1 service, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Count != 0) return Task.FromResult(Problem(400, "validation_failed", correlation));
            return MutateAsync(context, correlation, ReadUnorderedServiceInvoiceMatch,
                async (request, metadata) => PurchaseIncomingInvoiceWireV1.Response(
                    await service.MatchUnorderedServicesAsync(id, request, metadata, token)), token);
        }).WithName("MatchPurchaseIncomingInvoiceUnorderedServicesV1")
            .RequireAuthorization(PurchaseIncomingInvoicePermissionNamesV1.Match)
            .Accepts<PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1>("application/json"));

        InvoiceMutation(group.MapPost("/{id:guid}/unordered-matching", (Guid id, HttpContext context,
            [FromServices] IPurchaseIncomingInvoiceWorkflowV1 service, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Count != 0) return Task.FromResult(Problem(400, "validation_failed", correlation));
            return MutateAsync(context, correlation, ReadUnorderedInvoiceMatch,
                async (request, metadata) => PurchaseIncomingInvoiceWireV1.Response(
                    await service.MatchUnorderedAsync(id, request, metadata, token)), token);
        }).WithName("MatchPurchaseIncomingInvoiceUnorderedV1")
            .RequireAuthorization(PurchaseIncomingInvoicePermissionNamesV1.Match)
            .Accepts<PurchaseIncomingInvoiceUnorderedMatchRequestV1>("application/json"));
    }

    private static PurchaseIncomingInvoiceUnorderedMixedMatchRequestV1 ReadUnorderedMixedInvoiceMatch(string text)
    {
        var request = PurchaseServiceOrderJsonV1.Read<PurchaseIncomingInvoiceUnorderedMixedMatchRequestV1>(text);
        if (!PurchaseUnorderedInvoiceMatchContractV1.ValidMixed(request)) throw new JsonException();
        return request;
    }

    private static PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1 ReadUnorderedServiceInvoiceMatch(string text)
    {
        var request = PurchaseServiceOrderJsonV1.Read<PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1>(text);
        if (!PurchaseUnorderedInvoiceMatchContractV1.ValidService(request)) throw new JsonException();
        return request;
    }

    private static PurchaseIncomingInvoiceUnorderedMatchRequestV1 ReadUnorderedInvoiceMatch(string text)
    {
        var request = PurchaseServiceOrderJsonV1.Read<PurchaseIncomingInvoiceUnorderedMatchRequestV1>(text);
        if (!PurchaseUnorderedInvoiceMatchContractV1.Valid(request)) throw new JsonException();
        return request;
    }
}
