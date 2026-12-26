using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// ALS-D168: an invoice whose goods went back in part stays open until the supplier's corrected one is linked and another person checked it.
/// Neither step writes stock, a debt or an advance: those come from the corrected invoice's own finalisation, once.
/// </summary>
public sealed partial class PurchaseIncomingInvoiceWorkflow
{
    public async Task<PurchaseInvoiceCorrectionViewV1> ReadCorrectionAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Read, cancellationToken);
        await RequireVisibleInvoiceAsync(scope, cancellationToken, invoiceId);
        var snapshot = await FindAsync(scope, invoiceId, cancellationToken);
        var waits = snapshot.Closure?.Kind == PurchaseInvoiceClosureKind.CorrectedInvoiceExpected;
        var source = waits ? await CorrectionSourceAsync(scope, snapshot.Restore(), cancellationToken) : new([], [], new HashSet<Guid>());
        return PurchaseInvoiceCorrectionWireV1.View(snapshot, source);
    }

    /// <summary>The person who may match an invoice may say which document replaced it.</summary>
    public async Task<PurchaseIncomingInvoiceOperationResultV1> LinkCorrectionAsync(Guid invoiceId, PurchaseInvoiceCorrectionLinkRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Match, cancellationToken);
        await RequireVisibleInvoiceAsync(scope, cancellationToken, invoiceId, request.CorrectedInvoiceId);
        return await CorrectAsync(scope, invoiceId, PurchaseIncomingInvoiceCommandsV1.LinkCorrection, request, request.ExpectedVersion, request.CorrectedInvoiceId, metadata,
            (invoice, corrected, _) => invoice.LinkCorrection(Version(request.ExpectedVersion), corrected
                ?? throw new PurchasingRuleException(PurchaseIncomingInvoice.CorrectionMismatch, "Seçilen belge bu faturanın düzeltilmişi olamaz."),
                scope.Actor, time.GetUtcNow()), cancellationToken);
    }

    /// <summary>The person who may approve an invoice difference checks the pair (no new permission).</summary>
    public async Task<PurchaseIncomingInvoiceOperationResultV1> SettleCorrectionAsync(Guid invoiceId, PurchaseInvoiceCorrectionSettlementRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance, cancellationToken);
        await RequireVisibleInvoiceAsync(scope, cancellationToken, invoiceId, request.CorrectedInvoiceId);
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 2000) throw new PurchasingServiceException(400, "validation_failed");
        return await CorrectAsync(scope, invoiceId, PurchaseIncomingInvoiceCommandsV1.SettleCorrection, request, request.ExpectedVersion, request.CorrectedInvoiceId, metadata,
            (invoice, corrected, source) => invoice.SettleCorrection(Version(request.ExpectedVersion), corrected,
                source.Receipts.ToDictionary(item => item.GoodsAcceptanceId, item => item.Remaining), scope.Actor, request.Reason, time.GetUtcNow()), cancellationToken);
    }

    private async Task<PurchaseIncomingInvoiceOperationResultV1> CorrectAsync(Scope scope, Guid invoiceId, string command, object request, string expectedVersion,
        Guid correctedId, PurchasingCommandMetadata metadata,
        Action<PurchaseIncomingInvoice, PurchaseIncomingInvoice?, PurchaseInvoiceCorrectionSourceV1> apply, CancellationToken cancellationToken)
    {
        var expected = Version(expectedVersion);
        if (correctedId == Guid.Empty) throw new PurchasingServiceException(400, "validation_failed");
        // The orders of a recorded closure change only when the invoice does, and then the version refuses.
        var orders = (await FindAsync(scope, invoiceId, cancellationToken)).Closure?.Returns.Select(item => item.OrderId).Distinct().Order().ToArray() ?? [];
        return await MutateAsync(scope, invoiceId, command, request, metadata, orders, async (invoice, token) =>
        {
            if (invoice.Version != expected) throw new PurchasingVersionConflictException(expected, invoice.Version);
            if (invoice.Status != PurchaseIncomingInvoiceStatus.AwaitingCorrection)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.StateConflict, "Fatura düzeltilmiş fatura beklemiyor.");
            var source = await CorrectionSourceAsync(scope, invoice, token);
            if (source.UsedElsewhere.Contains(correctedId))
                throw new PurchasingRuleException(PurchaseIncomingInvoice.CorrectionAlreadyUsed, "Bu belge başka bir eski faturaya bağlı.");
            apply(invoice, source.Documents.SingleOrDefault(item => item.Id == correctedId), source);
        }, cancellationToken);
    }

    private async Task<PurchaseInvoiceCorrectionSourceV1> CorrectionSourceAsync(Scope scope, PurchaseIncomingInvoice invoice, CancellationToken token)
    {
        if (matching is null) throw new PurchasingServiceException(503, "service_unavailable");
        try { return await matching.ReadCorrectionAsync(invoice, token) ?? throw new PurchasingServiceException(503, "service_unavailable"); }
        catch (Exception exception) when (exception is InvalidOperationException or System.Text.Json.JsonException)
        { throw new PurchasingServiceException(503, "service_unavailable"); }
        finally { await FenceAsync(scope, token); }
    }
}
