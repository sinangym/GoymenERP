using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

public sealed record PurchaseInvoiceAmountsViewV1(string Net, string Vat, string Withholding, string Payable);
public sealed record PurchaseInvoiceLineViewV1(Guid Id, int LineNo, Guid ProductId, Guid UnitId, string Quantity,
    string ItemType, string LinePurpose, string VatPercent, PurchaseInvoiceAmountsViewV1 Amounts, PurchaseInvoiceAmountsViewV1? FunctionalAmounts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ServiceTypeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ExpenseTypeId = null)
{
    /// <summary>
    /// AK-3b (SAT-D436, SAT-D439): the line's kg price indicator in the invoice's currency, derived from the invoice ↔ receipt
    /// match: theoretical = official net ÷ (invoiced quantity × the order line's recorded kg per unit), real = official net ÷ the
    /// kg weighed at receipt that fall to the invoiced quantity (ALS-D121). Absent while the indicator is off.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseKgPriceView? KgPrice { get; init; }
}
public sealed record PurchaseInvoiceVarianceViewV1(Guid InvoiceLineId, string Kind, string Expected, string Actual);
public sealed record PurchaseInvoiceClosedReturnViewV1(Guid SupplierReturnId, Guid PurchaseOrderId, Guid PurchaseOrderLineId, Guid GoodsAcceptanceId,
    Guid ProductId, Guid UnitId, string Quantity);
/// <summary>ALS-D168: the document linked as the corrected invoice, and the check that ended the old one (absent while it still waits).</summary>
public sealed record PurchaseInvoiceCorrectionStateViewV1(Guid CorrectedInvoiceId, string OfficialNumber, string LinkedBy, DateTimeOffset LinkedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseInvoiceCorrectionSettlement? Settlement = null);
/// <summary><see cref="Kind"/>: GoodsReturned or CorrectedInvoiceExpected. <see cref="PreviousInvoiceId"/>: the wrong invoice this one was to correct.</summary>
public sealed record PurchaseInvoiceClosureViewV1(string Kind, string Reason, string ClosedBy, DateTimeOffset ClosedAtUtc,
    IReadOnlyList<PurchaseInvoiceClosedReturnViewV1> Returns,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? PreviousInvoiceId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseInvoiceCorrectionStateViewV1? Correction = null);
public sealed record PurchaseIncomingInvoiceViewV1(Guid Id, Guid CompanyId, string Version, string Status,
    Guid SupplierPartyId, Guid CompanyAccountId, Guid CurrencyId, Guid FunctionalCurrencyId, int MoneyScale, int FunctionalScale,
    string? OfficialRate, string OfficialNumber, Guid Ettn, DateOnly InvoiceDate, Guid DocumentId, string DocumentVersion,
    PurchaseInvoiceAmountsViewV1 Amounts, PurchaseInvoiceAmountsViewV1? FunctionalAmounts,
    IReadOnlyList<PurchaseInvoiceLineViewV1> Lines, IReadOnlyList<PurchaseInvoiceVarianceViewV1> Variances,
    PurchaseInvoiceVarianceDecision? VarianceDecision, string? FinalizedVersion)
{
    /// <summary>
    /// AK-3b (SAT-D436): the document-level kg price indicator (Σ net ÷ Σ kg), shown only while every line is a goods line with its
    /// kg; a service or expense line hides it (N2 open, K17/K18). Absent while the indicator is off.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseKgPriceView? KgPrice { get; init; }

    /// <summary>ALS-D157: why the invoice makes no debt. Present only while Status is Closed or AwaitingCorrection.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PurchaseInvoiceClosureViewV1? Closure { get; init; }
}
public sealed record PurchaseIncomingInvoiceCommandResponseV1(PurchaseIncomingInvoiceViewV1 Invoice,
    bool IsReplay, string OriginalCorrelationId, string? FinanceOutcome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FinanceReason = null);

public static class PurchaseIncomingInvoiceWireV1
{
    public const string Path = "/api/v1/purchasing/invoices";
    public static PurchaseIncomingInvoiceViewV1 View(PurchaseIncomingInvoiceSnapshot snapshot)
    {
        var invoice = snapshot.Restore();
        var kilograms = PurchaseOrderKgPriceViews.PurchaseKgPriceGoldenAccepted ? PurchaseInvoiceKgPrice.Lines(invoice) : null;
        var document = kilograms is null ? ((PurchaseKgPriceResult Theoretical, PurchaseKgPriceResult Real)?)null : PurchaseInvoiceKgPrice.Document(kilograms);
        return new(invoice.Id, invoice.CompanyId, Text(invoice.Version), invoice.Status.ToString(), invoice.SupplierPartyId,
            invoice.CompanyAccountId, invoice.CurrencyId, invoice.FunctionalCurrencyId, invoice.MoneyScale, invoice.FunctionalScale,
            invoice.OfficialRate is { } rate ? Text(rate) : null, invoice.Source.OfficialNumber, invoice.Source.Ettn,
            invoice.Source.InvoiceDate, invoice.Source.DocumentId, Text(invoice.Source.DocumentVersion), Amounts(invoice.Amounts, invoice.MoneyScale),
            invoice.FunctionalAmounts is { } functional ? Amounts(functional, invoice.FunctionalScale) : null,
            invoice.Lines.Select(line => new PurchaseInvoiceLineViewV1(line.Id, line.LineNo, line.ProductId, line.UnitId, Text(line.Quantity),
                line.ItemType, line.LinePurpose, Text(line.VatPercent), Amounts(line.Amounts, invoice.MoneyScale),
                line.FunctionalAmounts is { } amounts ? Amounts(amounts, invoice.FunctionalScale) : null, line.ServiceTypeId, line.ExpenseTypeId)
            {
                KgPrice = kilograms?.Single(item => item.InvoiceLineId == line.Id) is { IsGoodsLine: true } facts
                    ? KgPrice(PurchaseInvoiceKgPrice.Theoretical(facts), PurchaseInvoiceKgPrice.Real(facts)) : null,
            }).ToArray(),
            invoice.Variances.Select(item => new PurchaseInvoiceVarianceViewV1(item.InvoiceLineId, item.Kind, Text(item.Expected), Text(item.Actual))).ToArray(),
            invoice.VarianceDecision, invoice.FinalizedVersion is { } version ? Text(version) : null)
        {
            KgPrice = document is { } level ? KgPrice(level.Theoretical, level.Real) : null,
            Closure = invoice.Closure is { } closure ? new(closure.Kind.ToString(), closure.Reason, closure.ClosedBy, closure.ClosedAtUtc,
                closure.Returns.Select(item => new PurchaseInvoiceClosedReturnViewV1(item.SupplierReturnId, item.OrderId, item.OrderLineId,
                    item.AcceptanceId, item.ProductId, item.UnitId, Text(item.Quantity))).ToArray(), closure.PreviousInvoiceId,
                closure.Correction is { } correction ? new(correction.Current.CorrectedInvoiceId, correction.Current.OfficialNumber, correction.Current.LinkedBy,
                    correction.Current.LinkedAtUtc, correction.Settlement) : null) : null,
        };
    }

    private static PurchaseKgPriceView KgPrice(PurchaseKgPriceResult theoretical, PurchaseKgPriceResult real) => new(
        PurchaseOrderKgPriceViews.KgPriceText(theoretical.Value), theoretical.UnavailableCode,
        PurchaseOrderKgPriceViews.KgPriceText(real.Value), real.UnavailableCode);
    public static PurchaseIncomingInvoiceCommandResponseV1 Response(PurchaseIncomingInvoiceOperationResultV1 result) =>
        new(View(result.Invoice), result.IsReplay, result.OriginalCorrelationId, result.FinanceOutcome, result.FinanceReason);
    public static PurchaseIncomingInvoiceVersionRequestV1 ReadVersion(string json)
    {
        var result = JsonSerializer.Deserialize<PurchaseIncomingInvoiceVersionRequestV1>(json, PurchasingJson.Options)
            ?? throw new JsonException("Request is required.");
        Version(result.ExpectedVersion); return result;
    }
    public static PurchaseIncomingInvoiceVarianceApprovalRequestV1 ReadApproval(string json)
    {
        var result = JsonSerializer.Deserialize<PurchaseIncomingInvoiceVarianceApprovalRequestV1>(json, PurchasingJson.Options)
            ?? throw new JsonException("Request is required.");
        Version(result.ExpectedVersion);
        if (string.IsNullOrWhiteSpace(result.Reason) || result.Reason.Length > 2000) throw new JsonException("Reason is required.");
        return result;
    }
    public static PurchaseIncomingInvoiceCloseRequestV1 ReadClose(string json)
    {
        var result = JsonSerializer.Deserialize<PurchaseIncomingInvoiceCloseRequestV1>(json, PurchasingJson.Options)
            ?? throw new JsonException("Request is required.");
        Version(result.ExpectedVersion);
        if (string.IsNullOrWhiteSpace(result.Reason) || result.Reason.Length > 2000) throw new JsonException("Reason is required.");
        if (result.Returns is null || result.Returns.Count == 0) throw new JsonException("Returns are required.");
        if (result.PreviousInvoiceId == Guid.Empty) throw new JsonException("Previous invoice is invalid.");
        return result;
    }
    public static PurchaseIncomingInvoiceMatchRequestV1 ReadMatch(string json)
    {
        var result = JsonSerializer.Deserialize<PurchaseIncomingInvoiceMatchRequestV1>(json, PurchasingJson.Options)
            ?? throw new JsonException("Request is required.");
        Version(result.ExpectedVersion);
        if (result.Receipts is null || result.Receipts.Count + (result.AdditionalCosts?.Count ?? 0) == 0)
            throw new JsonException("Receipt or expense shares are required.");
        return result;
    }
    private static void Version(string value)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1
            || value != version.ToString(CultureInfo.InvariantCulture))
            throw new JsonException("Version is required.");
    }
    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);
    private static PurchaseInvoiceAmountsViewV1 Amounts(PurchaseInvoiceAmounts amounts, int scale) =>
        new(Money(amounts.Net, scale), Money(amounts.Vat, scale), Money(amounts.Withholding, scale), Money(amounts.Payable, scale));

    private static string Money(decimal amount, int scale) => amount.ToString("F" + scale, CultureInfo.InvariantCulture);
}
