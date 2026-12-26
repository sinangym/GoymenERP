using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application;

public sealed partial class PurchaseIncomingInvoiceWorkflow
{
    public async Task<PurchaseUnorderedInvoiceMatchOptionsV1> ReadUnorderedMatchOptionsAsync(Guid invoiceId, string expectedVersion,
        int pageIndex = 0, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Match, cancellationToken);
        await PurchasingDocumentVisibilityV1.RequireAsync(Visibility(scope).SeesInvoiceAsync(invoiceId, cancellationToken));
        if (!PurchaseUnorderedInvoiceMatchContractV1.ValidOptions(expectedVersion, pageIndex)) throw new PurchasingServiceException(400, "validation_failed");
        var expected = Version(expectedVersion);
        if (unorderedMatching is null) throw new PurchasingServiceException(503, "service_unavailable");
        try
        {
            var options = await records.ReadVisibleAsync(scope.Company, scope.Actor, visibility => unorderedMatching.ReadOptionsAsync(invoiceId,
                expected, pageIndex, visibility, token => FenceAsync(scope, token), cancellationToken), cancellationToken);
            await FenceAsync(scope, cancellationToken);
            return options;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            await FenceAsync(scope, cancellationToken);
            if (error is PurchasingServiceException) throw;
            throw new PurchasingServiceException(503, "service_unavailable");
        }
    }

    public async Task<PurchaseIncomingInvoiceOperationResultV1> MatchUnorderedAsync(Guid invoiceId,
        PurchaseIncomingInvoiceUnorderedMatchRequestV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Match, cancellationToken);
        await PurchasingDocumentVisibilityV1.RequireAsync(Visibility(scope).SeesInvoiceAsync(invoiceId, cancellationToken));
        var expected = Version(request.ExpectedVersion);
        if (request.ReviewIds is null || request.ReviewIds.Count == 0 || request.ReviewIds.Any(x => x == Guid.Empty)
            || request.ReviewIds.Distinct().Count() != request.ReviewIds.Count)
            throw new PurchasingServiceException(400, "validation_failed");
        await RequireVisibleUnorderedAsync(scope, [], request.ReviewIds, cancellationToken);
        // Same native invoice command receipt, CAS, audit and transaction. No synthetic PO locks or identities.
        return await MutateAsync(scope, invoiceId, PurchaseIncomingInvoiceCommandsV1.Match, request, metadata, [], async (invoice, token) =>
        {
            if (invoice.Version != expected) throw new PurchasingVersionConflictException(expected, invoice.Version);
            if (invoice.Status != PurchaseIncomingInvoiceStatus.Recorded)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.StateConflict, "Fatura eşleştirme durumunda değil.");
            if (unorderedMatching is null) throw new PurchasingServiceException(503, "service_unavailable");
            IReadOnlyList<PurchaseInvoiceAcceptedUnorderedReceiptMatch> sources;
            try { sources = await unorderedMatching.ReadAsync(invoice, request.ReviewIds, t => FenceAsync(scope, t), token); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                await FenceAsync(scope, token);
                if (error is PurchasingServiceException or PurchasingRuleException) throw;
                throw new PurchasingServiceException(503, "service_unavailable");
            }
            await FenceAsync(scope, token);
            if (sources.Any(x => x.AcceptedQuantity is not null)) invoice.MatchUnorderedReceiptShares(expected, sources, scope.Actor);
            else invoice.MatchUnordered(expected, sources, scope.Actor);
        }, cancellationToken);
    }
}
