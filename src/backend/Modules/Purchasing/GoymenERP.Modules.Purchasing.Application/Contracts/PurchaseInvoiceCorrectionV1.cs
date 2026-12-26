using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>ALS-D168: names the document the supplier sent instead of a waiting invoice.</summary>
public sealed record PurchaseInvoiceCorrectionLinkRequestV1(string ExpectedVersion, Guid CorrectedInvoiceId);

/// <summary>ALS-D168: the linked document was checked. <see cref="CorrectedInvoiceId"/> is the document the person saw; another link refuses.</summary>
public sealed record PurchaseInvoiceCorrectionSettlementRequestV1(string ExpectedVersion, Guid CorrectedInvoiceId, string Reason);

/// <summary>
/// One receipt whose goods went back in part, in the purchase unit. <see cref="Invoiced"/>: what the finalised invoices bill of it.
/// <see cref="ExpectedNet"/>: the remaining goods at the order's own price; null when Purchasing does not know that price, never zero.
/// </summary>
public sealed record PurchaseInvoiceCorrectionReceiptV1(Guid PurchaseOrderId, string? PurchaseOrderNumber, int OrderLineNo, Guid GoodsAcceptanceId,
    DateTimeOffset AcceptedAtUtc, Guid ProductId, Guid UnitId, decimal Accepted, decimal Returned, decimal Remaining, decimal Invoiced, decimal? ExpectedNet);

/// <summary><see cref="Documents"/>: the invoices that can be the corrected one. <see cref="UsedElsewhere"/>: those that already correct another chain.</summary>
public sealed record PurchaseInvoiceCorrectionSourceV1(IReadOnlyList<PurchaseInvoiceCorrectionReceiptV1> Receipts,
    IReadOnlyList<PurchaseIncomingInvoice> Documents, IReadOnlySet<Guid> UsedElsewhere);

public sealed record PurchaseInvoiceCorrectionReceiptViewV1(Guid PurchaseOrderId, string? PurchaseOrderNumber, int OrderLineNo, Guid GoodsAcceptanceId,
    DateTimeOffset AcceptedAtUtc, Guid ProductId, Guid UnitId, string AcceptedQuantity, string ReturnedQuantity, string RemainingQuantity,
    string InvoicedQuantity, string? ExpectedNet);

/// <summary><see cref="BlockedCode"/>: why this document cannot be linked.</summary>
public sealed record PurchaseInvoiceCorrectionDocumentViewV1(Guid InvoiceId, string OfficialNumber, DateOnly InvoiceDate, string Status,
    string Net, string Payable, bool Linked,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BlockedCode = null);

/// <summary>
/// ALS-D168: what the waiting invoice waits for. <see cref="ExpectedNet"/> is an expectation (null: unknown); <see cref="ConfirmedPayable"/> is
/// the debt Finance accepted from the linked document (null: none yet). The two are never the same field.
/// </summary>
public sealed record PurchaseInvoiceCorrectionViewV1(Guid InvoiceId, string InvoiceVersion, Guid CurrencyId, string? ExpectedNet, string? ConfirmedPayable,
    IReadOnlyList<PurchaseInvoiceCorrectionReceiptViewV1> Receipts, IReadOnlyList<PurchaseInvoiceCorrectionDocumentViewV1> Documents);

public static class PurchaseInvoiceCorrectionWireV1
{
    public static PurchaseInvoiceCorrectionViewV1 View(PurchaseIncomingInvoiceSnapshot invoice, PurchaseInvoiceCorrectionSourceV1 source)
    {
        var linked = invoice.Closure?.Correction?.Current.CorrectedInvoiceId;
        var known = source.Receipts.Count > 0 && source.Receipts.All(item => item.ExpectedNet is not null);
        return new(invoice.Id, invoice.Version.ToString(CultureInfo.InvariantCulture), invoice.CurrencyId,
            known ? Text(Money.Round(CommercialLinePriceCalculator.ExactSum(source.Receipts.Select(item => item.ExpectedNet!.Value)), invoice.CurrencyId, invoice.MoneyScale).Amount) : null,
            source.Documents.SingleOrDefault(item => item.Id == linked) is { Status: PurchaseIncomingInvoiceStatus.FinanceAccepted } debt ? Text(debt.Amounts.Payable) : null,
            [.. source.Receipts.Select(item => new PurchaseInvoiceCorrectionReceiptViewV1(item.PurchaseOrderId, item.PurchaseOrderNumber, item.OrderLineNo,
                item.GoodsAcceptanceId, item.AcceptedAtUtc, item.ProductId, item.UnitId, Quantity(item.Accepted), Quantity(item.Returned), Quantity(item.Remaining),
                Quantity(item.Invoiced), item.ExpectedNet is { } net ? Text(Money.Round(net, invoice.CurrencyId, invoice.MoneyScale).Amount) : null))],
            [.. source.Documents.Select(item => new PurchaseInvoiceCorrectionDocumentViewV1(item.Id, item.Source.OfficialNumber, item.Source.InvoiceDate,
                item.Status.ToString(), Text(item.Amounts.Net), Text(item.Amounts.Payable), item.Id == linked,
                source.UsedElsewhere.Contains(item.Id) ? PurchaseIncomingInvoice.CorrectionAlreadyUsed : null))]);

        string Text(decimal amount) => amount.ToString("F" + invoice.MoneyScale, CultureInfo.InvariantCulture);
        static string Quantity(decimal value) => value == 0m ? "0" : PurchaseAcceptanceParticipantContractV1.FormatQuantity(value);
    }

    public static PurchaseInvoiceCorrectionLinkRequestV1 ReadLink(string json)
    {
        var result = Read<PurchaseInvoiceCorrectionLinkRequestV1>(json);
        Require(result.ExpectedVersion, result.CorrectedInvoiceId); return result;
    }

    public static PurchaseInvoiceCorrectionSettlementRequestV1 ReadSettlement(string json)
    {
        var result = Read<PurchaseInvoiceCorrectionSettlementRequestV1>(json);
        Require(result.ExpectedVersion, result.CorrectedInvoiceId);
        if (string.IsNullOrWhiteSpace(result.Reason) || result.Reason.Length > 2000) throw new JsonException("Reason is required.");
        return result;
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, PurchasingJson.Options) ?? throw new JsonException("Request is required.");

    private static void Require(string version, Guid corrected)
    {
        if (!long.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 1
            || version != value.ToString(CultureInfo.InvariantCulture)) throw new JsonException("Version is required.");
        if (corrected == Guid.Empty) throw new JsonException("Corrected invoice is required.");
    }
}
