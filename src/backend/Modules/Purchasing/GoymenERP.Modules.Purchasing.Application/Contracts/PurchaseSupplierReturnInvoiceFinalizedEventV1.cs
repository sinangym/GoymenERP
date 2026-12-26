using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// AG-080 (docs: SUPPLIER_RETURN_INVOICE_CONTRACT_DRAFT §3): the one financial fact of a finalised supplier return invoice.
/// Finance and Accounting consume it, deduplicated by <c>ReturnInvoiceId</c>. It carries no account code, and the stock cost stays
/// in Inventory's own exit event. Amounts are positive; the event type gives the direction. <c>Vat</c> is the calculated tax of the
/// returned goods and <c>VatToCorrect</c> its part that was not withheld: only that part is corrected, the withheld part
/// (<c>Withholding</c>) is not reversed.
/// </summary>
public static class PurchaseSupplierReturnInvoiceFinalizedEventV1
{
    public const string SourceName = "purchasing";
    public const string EventType = "purchasing.supplier-return-invoice.finalized.v1";
    public const int SchemaVersion = 1;

    /// <summary>The event of a finalised document. Any other state has no event.</summary>
    public static PurchaseSupplierReturnInvoiceFinalizedV1 From(PurchaseSupplierReturnInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (invoice.Status is not (PurchaseSupplierReturnInvoiceStatus.FinancePending or PurchaseSupplierReturnInvoiceStatus.FinanceAccepted)
            || invoice.FinalizedVersion is not { } version || invoice.Official is not { } official || invoice.Amounts is not { } amounts
            || invoice.LineAmounts is not { } priced || invoice.ApprovedBy is not { } approvedBy || invoice.FinalizedBy is not { } finalizedBy
            || invoice.FinalizedAtUtc is not { } finalizedAt)
            throw new InvalidOperationException("Kesinleşmemiş iade faturasının olayı yoktur.");
        var functional = invoice.FunctionalAmounts;
        var original = invoice.Original;
        return new(invoice.Id, version, invoice.CompanyId, invoice.Id, original.InvoiceId, original.Version, original.AdmissionId,
            original.SupplierPartyId, original.CompanyAccountId, original.CurrencyId, original.FunctionalCurrencyId, original.OfficialRate,
            original.InvoiceDate,
            amounts.Net, amounts.Vat, amounts.Withholding, amounts.Vat - amounts.Withholding, amounts.Payable,
            functional?.Net, functional?.Vat, functional?.Withholding, functional?.Vat - functional?.Withholding, functional?.Payable,
            official.DocumentNo, official.DocumentDate, official.Ettn, invoice.PreparedBy, approvedBy, finalizedBy, finalizedAt,
            invoice.Lines.Zip(priced, (line, money) => new PurchaseSupplierReturnInvoiceFinalizedLineV1(line.Id, line.LineNo,
                line.OriginalInvoiceLineId, line.ProductId, line.UnitId, line.ItemType, line.LinePurpose, line.Quantity, line.VatPercent,
                money.Amounts.Net, money.Amounts.Vat, money.Amounts.Withholding, money.Amounts.Vat - money.Amounts.Withholding,
                money.FunctionalAmounts?.Net, money.FunctionalAmounts?.Vat, money.FunctionalAmounts?.Withholding,
                money.FunctionalAmounts?.Vat - money.FunctionalAmounts?.Withholding,
                money.PriceBasis.ToString(),
                line.Sources.Select(source => new PurchaseSupplierReturnInvoiceFinalizedSourceV1(source.SupplierReturnId,
                    source.SupplierReturnLineId, source.GoodsAcceptanceId, source.OrderId, source.OrderLineId, source.InventoryMovementId,
                    source.Quantity, source.QuantityKg)).ToArray())).ToArray());
    }
}

/// <summary><see cref="Rate"/> and the functional amounts are present only when the document currency is not the company currency.</summary>
public sealed record PurchaseSupplierReturnInvoiceFinalizedV1(Guid ReturnInvoiceId, long Version, Guid CompanyId, Guid FinanceAcceptanceId,
    Guid OriginalInvoiceId, long OriginalInvoiceVersion, Guid OriginalAdmissionId, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId,
    Guid FunctionalCurrencyId, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? Rate,
    DateOnly OriginalInvoiceDate, decimal Net, decimal Vat, decimal Withholding, decimal VatToCorrect, decimal Payable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? FunctionalNet,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? FunctionalVat,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? FunctionalWithholding,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? FunctionalVatToCorrect,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? FunctionalPayable,
    string OfficialDocumentNo, DateOnly OfficialDocumentDate, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? Ettn,
    string PreparedBy, string ApprovedBy, string FinalizedBy, DateTimeOffset FinalizedAtUtc,
    IReadOnlyList<PurchaseSupplierReturnInvoiceFinalizedLineV1> Lines);

/// <summary><see cref="Quantity"/> is in the purchase unit. <see cref="PriceBasis"/>: OriginalInvoiceLine or SelectedOrderNetPrice.</summary>
public sealed record PurchaseSupplierReturnInvoiceFinalizedLineV1(Guid LineId, int LineNo, Guid OriginalInvoiceLineId, Guid ProductId,
    Guid UnitId, string ItemType, string LinePurpose, decimal Quantity, decimal VatPercent, decimal Net, decimal Vat, decimal Withholding,
    decimal VatToCorrect,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? FunctionalNet,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? FunctionalVat,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? FunctionalWithholding,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? FunctionalVatToCorrect,
    string PriceBasis, IReadOnlyList<PurchaseSupplierReturnInvoiceFinalizedSourceV1> Sources);

public sealed record PurchaseSupplierReturnInvoiceFinalizedSourceV1(Guid SupplierReturnId, Guid SupplierReturnLineId, Guid GoodsAcceptanceId,
    Guid OrderId, Guid OrderLineId, Guid InventoryMovementId, decimal Quantity, decimal QuantityKg);
