using GoymenERP.Modules.Purchasing.Domain.Invoices;
using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>The caller selects receipt shares, never an authoritative price, rate, supplier or tolerance.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseInvoiceReceiptSelectionV1(Guid InvoiceLineId, Guid PurchaseOrderId, Guid AcceptanceId, string Quantity);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseInvoiceAdditionalCostSelectionV1(Guid InvoiceLineId, Guid PurchaseOrderId, Guid CostId, string NetAmount);
/// <summary>
/// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4 "Mal kabul atlansın"): an invoice line's share of a
/// service (HZM) order line, which has no goods receipt. The caller names the order line and the quantity only; the owner reads the
/// rest.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseInvoiceServiceLineSelectionV1(Guid InvoiceLineId, Guid PurchaseOrderId, Guid PurchaseOrderLineId, string Quantity);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseIncomingInvoiceMatchRequestV1(string ExpectedVersion, IReadOnlyList<PurchaseInvoiceReceiptSelectionV1> Receipts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PurchaseInvoiceAdditionalCostSelectionV1>? AdditionalCosts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PurchaseInvoiceServiceLineSelectionV1>? ServiceLines = null);
public sealed record PurchaseIncomingInvoiceMatchSourceV1(IReadOnlyList<PurchaseInvoiceReceiptMatch> Receipts, PurchaseInvoiceVariancePolicy Policy,
    IReadOnlyList<PurchaseInvoiceAdditionalCostMatch>? AdditionalCosts = null,
    IReadOnlyList<PurchaseInvoiceServiceLineMatch>? ServiceLines = null);

/// <summary>ALS-D8/D14/D15: invoked inside the Purchasing invoice store's transaction with every selected order line locked.
/// Actual Purchasing receipts and prices plus versioned Settings facts are read; no client-supplied expected amounts.</summary>
public interface IPurchaseIncomingInvoiceMatchSourceV1
{
    /// <summary>ALS-D157: the selected returns as Purchasing recorded them. A return of another supplier, or one of already billed goods, is refused.</summary>
    Task<IReadOnlyList<PurchaseInvoiceReturnedGoods>> ReadReturnedGoodsAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<PurchaseInvoiceReturnSelectionV1> selected, Guid? previousInvoiceId, CancellationToken cancellationToken = default) =>
        throw new PurchasingServiceException(503, "service_unavailable");

    /// <summary>ALS-D168: the receipts of a waiting invoice and the documents that can correct it.</summary>
    Task<PurchaseInvoiceCorrectionSourceV1> ReadCorrectionAsync(PurchaseIncomingInvoice invoice, CancellationToken cancellationToken = default) =>
        throw new PurchasingServiceException(503, "service_unavailable");

    /// <summary>Internal extension boundary; no existing command/wire/hash changes. Only wholly ordered,
    /// valid selections can reach the old PO price/receipt matcher. Unordered sources require a real
    /// persistent acceptance AND commercial bridge; even valid operational facts cannot be downgraded to a PO.</summary>
    Task<PurchaseIncomingInvoiceMatchSourceV1> ReadAcceptanceVariantsAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<PurchaseInvoiceAcceptanceSelectionV1> selected, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (selected is null || selected.Count == 0 || selected.Any(item =>
                item is not PurchaseInvoiceOrderedAcceptanceSelectionV1 || !PurchaseInvoiceAcceptanceSelectionContractV1.IsValid(item))
            || selected.Select(item => item.AcceptanceId).Distinct().Count() != selected.Count)
            throw new PurchasingServiceException(503, "service_unavailable");
        return ReadWithAdditionalCostsAsync(invoice, selected.Cast<PurchaseInvoiceOrderedAcceptanceSelectionV1>()
            .Select(item => new PurchaseInvoiceReceiptSelectionV1(item.InvoiceLineId, item.PurchaseOrderId, item.AcceptanceId, item.Quantity))
            .ToArray(), [], cancellationToken);
    }

    Task<PurchaseIncomingInvoiceMatchSourceV1> ReadAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<PurchaseInvoiceReceiptSelectionV1> selected, CancellationToken cancellationToken = default);
    Task<PurchaseIncomingInvoiceMatchSourceV1> ReadWithAdditionalCostsAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<PurchaseInvoiceReceiptSelectionV1> selected, IReadOnlyList<PurchaseInvoiceAdditionalCostSelectionV1> expenses,
        CancellationToken cancellationToken = default) => expenses.Count == 0 ? ReadAsync(invoice, selected, cancellationToken)
        : throw new PurchasingServiceException(503, "service_unavailable");

    /// <summary>
    /// B2c-2: receipts, expenses and service-line shares in one read under the same order locks. A source that does not implement
    /// service lines stays closed (503) for them and unchanged for everything else.
    /// </summary>
    Task<PurchaseIncomingInvoiceMatchSourceV1> ReadWithServiceLinesAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<PurchaseInvoiceReceiptSelectionV1> selected, IReadOnlyList<PurchaseInvoiceAdditionalCostSelectionV1> expenses,
        IReadOnlyList<PurchaseInvoiceServiceLineSelectionV1> serviceLines, CancellationToken cancellationToken = default) =>
        serviceLines.Count == 0 ? ReadWithAdditionalCostsAsync(invoice, selected, expenses, cancellationToken)
            : throw new PurchasingServiceException(503, "service_unavailable");
}
