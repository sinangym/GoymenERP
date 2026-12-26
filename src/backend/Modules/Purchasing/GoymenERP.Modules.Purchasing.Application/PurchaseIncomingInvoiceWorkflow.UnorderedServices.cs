using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application;

public sealed partial class PurchaseIncomingInvoiceWorkflow
{
    public async Task<PurchaseUnorderedServiceInvoiceMatchOptionsV1> ReadUnorderedServiceMatchOptionsAsync(Guid invoiceId, string expectedVersion,
        int pageIndex = 0, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Match, cancellationToken);
        await PurchasingDocumentVisibilityV1.RequireAsync(Visibility(scope).SeesInvoiceAsync(invoiceId, cancellationToken));
        if (!PurchaseUnorderedInvoiceMatchContractV1.ValidOptions(expectedVersion, pageIndex)) throw new PurchasingServiceException(400, "validation_failed");
        if (unorderedMatching is null) throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
        try
        {
            var result = await records.ReadVisibleAsync(scope.Company, scope.Actor, visibility => unorderedMatching.ReadServiceOptionsAsync(invoiceId,
                Version(expectedVersion), pageIndex, visibility, token => FenceAsync(scope, token), cancellationToken), cancellationToken);
            await FenceAsync(scope, cancellationToken); return result;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            await FenceAsync(scope, cancellationToken);
            if (error is PurchasingServiceException) throw;
            throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
        }
    }

    public async Task<PurchaseIncomingInvoiceOperationResultV1> MatchUnorderedServicesAsync(Guid invoiceId,
        PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Match, cancellationToken);
        await PurchasingDocumentVisibilityV1.RequireAsync(Visibility(scope).SeesInvoiceAsync(invoiceId, cancellationToken));
        var expected = Version(request.ExpectedVersion);
        if (request.Selections is not { Count: > 0 } || request.Selections.Any(x => x is null || x.InvoiceLineId == Guid.Empty || x.ControlId == Guid.Empty
                || !PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(x.Quantity, false, out _))
            || request.Selections.Select(x => (x.InvoiceLineId, x.ControlId)).Distinct().Count() != request.Selections.Count) throw new PurchasingServiceException(400, "validation_failed");
        await RequireVisibleUnorderedAsync(scope, request.Selections.Select(selection => selection.ControlId), [], cancellationToken);
        return await MutateAsync(scope, invoiceId, PurchaseIncomingInvoiceCommandsV1.Match, request, metadata, [], async (invoice, token) =>
        {
            if (invoice.Version != expected) throw new PurchasingVersionConflictException(expected, invoice.Version);
            if (invoice.Status != PurchaseIncomingInvoiceStatus.Recorded)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.StateConflict, "Fatura eşleştirme durumunda değil.");
            if (unorderedMatching is null) throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
            IReadOnlyList<PurchaseInvoiceAcceptedUnorderedServiceMatch> sources;
            try { sources = await unorderedMatching.ReadServicesAsync(invoice, request.Selections, t => FenceAsync(scope, t), token); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                await FenceAsync(scope, token);
                if (error is PurchasingServiceException or PurchasingRuleException) throw;
                throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
            }
            await FenceAsync(scope, token);
            invoice.MatchUnorderedServices(expected, sources, scope.Actor);
        }, cancellationToken);
    }
}
