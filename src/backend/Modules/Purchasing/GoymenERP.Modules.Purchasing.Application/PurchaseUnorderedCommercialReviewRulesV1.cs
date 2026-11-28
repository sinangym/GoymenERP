using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>Genuine whole material receipts and explicitly selected partial shares. Accepting the official
/// invoice price is a human reviewer decision, never a fabricated PO benchmark or tolerance bypass.</summary>
public static class PurchaseUnorderedCommercialReviewRulesV1
{
    public static bool SupportsCandidateLine(PurchaseIncomingInvoice invoice, PurchaseInvoiceLine line) =>
        line.LinePurpose is "production-input" or "resale" && line.ProductId != Guid.Empty && line.ServiceTypeId is null
        && line.ExpenseTypeId is null && PurchaseInvoiceFiscalQuantityProofReaderV1.Read(invoice, line.Id) is not null;

    public static PurchaseUnorderedCommercialReviewRecordV1 Prepare(PurchaseIncomingInvoiceSnapshot snapshot,
        PurchaseUnorderedPhysicalReceiptRecordV1 receipt, RecordPurchaseUnorderedCommercialReviewV1 request,
        string actor, DateTimeOffset at)
    {
        if (!PurchaseUnorderedCommercialReviewContractV1.Valid(request)) throw Failure(400);
        return Decide(ReadFacts(snapshot, receipt, PurchaseUnorderedCommercialReviewContractV1.Subject(request)), request, actor, at);
    }

    public static PurchaseUnorderedCommercialFactsV1 ReadFacts(PurchaseIncomingInvoiceSnapshot snapshot,
        PurchaseUnorderedPhysicalReceiptRecordV1 receipt, PurchaseUnorderedCommercialReviewSubjectV1 subject)
    {
        if (!PurchaseUnorderedCommercialReviewContractV1.Valid(subject)) throw Failure(400);
        var invoice = snapshot.Restore();
        if (invoice.Id != subject.InvoiceId || invoice.Status != PurchaseIncomingInvoiceStatus.Recorded
            || invoice.Version.ToString(CultureInfo.InvariantCulture) != subject.ExpectedInvoiceVersion) throw Failure(409);
        var line = invoice.Lines.SingleOrDefault(x => x.Id == subject.InvoiceLineId);
        if (line is null) throw Failure(404);
        if (line.LinePurpose is not ("production-input" or "resale") || line.ServiceTypeId is not null
            || line.ExpenseTypeId is not null || line.ProductId == Guid.Empty) throw Failure(422);
        var quantityProof = PurchaseInvoiceFiscalQuantityProofReaderV1.Read(invoice, line.Id) ?? throw Failure(422);
        receipt = receipt with { Occurrence = PurchaseUnorderedAcceptanceOwnerContractV1.Freeze(receipt.Occurrence) };
        var facts = new PurchaseUnorderedCommercialFactsV1(invoice.CompanyId, invoice.Id, invoice.Version, line.Id,
            line.ProductId, line.UnitId, line.LinePurpose, invoice.SupplierPartyId, invoice.CompanyAccountId, invoice.CurrencyId, invoice.FunctionalCurrencyId,
            invoice.MoneyScale, invoice.FunctionalScale, invoice.OfficialRate, invoice.Source, line.Amounts,
            line.FunctionalAmounts, line.Quantity, quantityProof, invoice.RecordedBy, receipt,
            Share(subject, receipt));
        ValidateFacts(facts, subject);
        return facts;
    }

    public static PurchaseUnorderedCommercialReviewRecordV1 Decide(PurchaseUnorderedCommercialFactsV1 facts,
        RecordPurchaseUnorderedCommercialReviewV1 request, string actor, DateTimeOffset at)
    {
        var result = new PurchaseUnorderedCommercialReviewRecordV1(1, request, facts, actor, at);
        Validate(result);
        return result;
    }

    public static void Validate(PurchaseUnorderedCommercialReviewRecordV1 record)
    {
        if (record is null || record.Version != 1 || !PurchaseUnorderedCommercialReviewContractV1.Valid(record.Request)
            || !Text(record.ReviewedBy) || record.ReviewedAtUtc == default || record.ReviewedAtUtc.Offset != TimeSpan.Zero) throw Failure(503);
        ValidateFacts(record.Facts, PurchaseUnorderedCommercialReviewContractV1.Subject(record.Request));
        var f = record.Facts; var receipt = f.PhysicalReceipt;
        if (WorkInboxRulesV1.SameUser(record.ReviewedBy, f.InvoicePreparedBy) || WorkInboxRulesV1.SameUser(record.ReviewedBy, receipt.Occurrence.RecordedBy)
            || WorkInboxRulesV1.SameUser(record.ReviewedBy, receipt.RecordedBy)) throw Failure(403);
    }

    private static void ValidateFacts(PurchaseUnorderedCommercialFactsV1 f, PurchaseUnorderedCommercialReviewSubjectV1 subject)
    {
        if (f is null || f.PhysicalReceipt is not { } receipt
            || !PurchaseUnorderedAcceptanceOwnerContractV1.Valid(receipt.Occurrence)
            || !PurchaseUnorderedPhysicalReceiptContractV1.Valid(receipt.Physical)) throw Failure(503);
        var source = receipt.Occurrence.Source; var stock = receipt.Stock;
        if (source.Subject is not PurchaseUnorderedGoodsSubjectV1 product || f.CompanyId == Guid.Empty
            || f.LinePurpose is not ("production-input" or "resale") || f.InvoiceId != subject.InvoiceId || f.InvoiceLineId != subject.InvoiceLineId
            || f.InvoiceVersion.ToString(CultureInfo.InvariantCulture) != subject.ExpectedInvoiceVersion
            || source.CompanyId != f.CompanyId || source.AcceptanceId != subject.AcceptanceId
            || source.AcceptanceLineId != subject.AcceptanceLineId
            || source.Version.ToString(CultureInfo.InvariantCulture) != subject.ExpectedAcceptanceVersion
            || product.ProductId != f.ProductId || source.SupplierPartyId != f.SupplierPartyId || source.CompanyAccountId != f.CompanyAccountId
            || f.CurrencyId == Guid.Empty || f.FunctionalCurrencyId == Guid.Empty || f.Amounts is null || f.Amounts.Net < 0
            || f.OfficialSource is null || f.OfficialSource.DocumentId == Guid.Empty || f.OfficialSource.DocumentVersion < 1
            || f.OfficialSource.Ettn == Guid.Empty || f.OfficialSource.Sha256 is not { Length: 64 }
            || !f.OfficialSource.Sha256.All(char.IsAsciiHexDigit)
            || f.QuantityProof is not { } unitProof || unitProof.SourceLineId != f.InvoiceLineId
            || unitProof.ProductId != f.ProductId || unitProof.UnitId != f.UnitId || unitProof.Quantity != f.Quantity
            || unitProof.UnitProfileId != receipt.Occurrence.UnitProfile.ProfileId
            || unitProof.UnitProfileVersion != receipt.Occurrence.UnitProfile.Version || unitProof.QuantityScale is < 0 or > 28
            || decimal.Round(f.Quantity, unitProof.QuantityScale) != f.Quantity
            || f.Quantity <= 0 || !PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(source.AcceptedQuantity, false, out var quantity)
            || f.Share is null && (subject.MatchedQuantity is not null || f.Quantity != quantity)
            || f.Share is { } share && (subject.MatchedQuantity is null
                || !PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(subject.MatchedQuantity, false, out var selected)
                || share.AcceptedQuantity != quantity || share.MatchedQuantity != selected
                || selected > quantity || selected > f.Quantity || decimal.Round(selected, f.QuantityProof.QuantityScale) != selected)
            || source.UninvoicedQuantity != source.AcceptedQuantity
            || stock.CompanyId != f.CompanyId || stock.AcceptanceId != source.AcceptanceId || stock.AcceptanceLineId != source.AcceptanceLineId
            || stock.AcceptanceVersion != subject.ExpectedAcceptanceVersion || stock.AcceptedQuantity != source.AcceptedQuantity
            || stock.ReceiptId != receipt.Physical.ReceiptId || stock.ProductId != f.ProductId || stock.ProductVersion != product.ProductVersion
            || f.UnitId != source.UnitId || stock.UnitId != source.UnitId || stock.UnitProfileId != receipt.Occurrence.UnitProfile.ProfileId
            || stock.UnitProfileVersion != receipt.Occurrence.UnitProfile.Version
            || stock.QuantityKg != receipt.Physical.MeasuredQuantityKg || stock.BaseQuantity != receipt.Physical.BaseQuantity
            || stock.PieceCount != receipt.Physical.PieceCount || stock.MovementId != receipt.Physical.MovementId
            || stock.LotId != receipt.Physical.LotId || stock.LabelId != receipt.Physical.LabelId
            || stock.BaseQuantity is not null && stock.BaseQuantity != source.AcceptedQuantity) throw Failure(422);
        if (!Text(f.InvoicePreparedBy) || !Text(receipt.Occurrence.RecordedBy) || !Text(receipt.RecordedBy)) throw Failure(503);
    }
    private static PurchaseUnorderedCommercialShareV1? Share(PurchaseUnorderedCommercialReviewSubjectV1 subject,
        PurchaseUnorderedPhysicalReceiptRecordV1 receipt)
    {
        if (subject.MatchedQuantity is null) return null;
        if (!PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(subject.MatchedQuantity, false, out var selected)
            || !PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(receipt.Occurrence.Source.AcceptedQuantity, false, out var accepted)) throw Failure(422);
        return new(accepted, selected);
    }
    private static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() && value.Length <= 128;
    private static PurchasingServiceException Failure(int status) => new(status, status == 400 ? "validation_failed"
        : status == 403 ? "purchasing_invoice_maker_checker" : status == 409 ? "version_conflict"
        : status == 404 ? "not_found" : "purchasing_unordered_commercial_source_unavailable");
}
