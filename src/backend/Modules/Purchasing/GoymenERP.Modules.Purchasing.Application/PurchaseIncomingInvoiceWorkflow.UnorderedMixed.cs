using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application;

public sealed partial class PurchaseIncomingInvoiceWorkflow
{
    public async Task<PurchaseIncomingInvoiceOperationResultV1> MatchUnorderedMixedAsync(Guid invoiceId,
        PurchaseIncomingInvoiceUnorderedMixedMatchRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Match, cancellationToken);
        await PurchasingDocumentVisibilityV1.RequireAsync(Visibility(scope).SeesInvoiceAsync(invoiceId, cancellationToken));
        if (!PurchaseUnorderedInvoiceMatchContractV1.ValidMixed(request)) throw new PurchasingServiceException(400, "validation_failed");
        await RequireVisibleUnorderedAsync(scope, request.ServiceSelections.Select(selection => selection.ControlId), request.ReviewIds, cancellationToken);
        var expected = Version(request.ExpectedVersion);
        return await MutateAsync(scope, invoiceId, PurchaseIncomingInvoiceCommandsV1.Match, request, metadata, [], async (invoice, token) =>
        {
            if (invoice.Version != expected) throw new PurchasingVersionConflictException(expected, invoice.Version);
            if (invoice.Status != PurchaseIncomingInvoiceStatus.Recorded)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.StateConflict, "Fatura eşleştirme durumunda değil.");
            if (unorderedMatching is null) throw new PurchasingServiceException(503, "service_unavailable");
            try
            {
                // Sequential reads share the native SERIALIZABLE command transaction and fresh authority fences.
                var materials = await unorderedMatching.ReadAsync(invoice, request.ReviewIds, t => FenceAsync(scope, t), token);
                await FenceAsync(scope, token);
                var services = await unorderedMatching.ReadServicesAsync(invoice, request.ServiceSelections, t => FenceAsync(scope, t), token);
                await FenceAsync(scope, token);
                // Legacy whole reviews already prove accepted == matched; preserve their retained source hashes.
                invoice.MatchUnorderedMixed(expected, materials.Select(x => x.AcceptedQuantity is null ? x with { AcceptedQuantity = x.Quantity } : x), services, scope.Actor);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                await FenceAsync(scope, token);
                if (error is PurchasingServiceException or PurchasingRuleException) throw;
                throw new PurchasingServiceException(503, "service_unavailable");
            }
        }, cancellationToken);
    }
}
