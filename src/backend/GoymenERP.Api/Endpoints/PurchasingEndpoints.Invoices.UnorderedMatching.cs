using System.Text.Json;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    private static void MapIncomingInvoiceUnorderedMatching(RouteGroupBuilder group)
    {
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

    private static PurchaseIncomingInvoiceUnorderedMatchRequestV1 ReadUnorderedInvoiceMatch(string text)
    {
        var request = PurchaseServiceOrderJsonV1.Read<PurchaseIncomingInvoiceUnorderedMatchRequestV1>(text);
        if (!PurchaseUnorderedInvoiceMatchContractV1.Valid(request)) throw new JsonException();
        return request;
    }
}
