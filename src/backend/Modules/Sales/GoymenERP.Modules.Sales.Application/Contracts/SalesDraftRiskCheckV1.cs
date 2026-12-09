using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Sales.Application.Contracts;

// ---- MOD-01 / API-06: the read-only customer risk check of an order ---------------------------------------------------------
//
// DEC-FIN-007 (KILITLI, K0): "Brüt risk = açık alacak + faturalanmamış sevkiyat + sevk edilmemiş onaylı sipariş kalanı;
// aşamalar arasında çift sayım yapılmaz." DEC-FIN-009 (KILITLI, K1): "Risk kontrolü siparişte uyarı/onay, sevkiyatta yeniden
// kesin kontrol yapar." This read only EXPOSES the check; the warning-or-approval at order time (API-07) and the hard check at
// shipment belong to their callers. Every part says where it comes from and whether its owner answered: a part whose owner
// cannot answer makes the result "Unavailable" (fail-closed), never "Within". SAT-D46…D52 (SINAN_KARARLARI_2026-10-27_SATIS_EK7):
// every amount VAT-included (D46), other currencies only at the check day's TCMB selling rate (D47), the decision on gross risk +
// this order (D48), equal to the limit is within (D49), customer acceptance not awaited (D50), limit and collateral owned by
// Finance (D51), unallocated customer payments deducted from open receivables (D52).

/// <summary>The stable wire names of the check's <c>result</c> (pinned V1 values, never an enum's spelling).</summary>
public static class SalesDraftRiskResultsV1
{
    /// <summary>Every part answered and the total with this order does not exceed the limit (equal is within, SAT-D49).</summary>
    public const string Within = "Within";

    /// <summary>Every part answered and the total with this order exceeds the limit.</summary>
    public const string Over = "Over";

    /// <summary>Fail-closed: at least one part, currency, rate or the limit could not be answered; see <c>reasons</c>.</summary>
    public const string Unavailable = "Unavailable";
}

/// <summary>The stable wire names of a figure's <c>state</c>.</summary>
public static class SalesDraftRiskFigureStatesV1
{
    public const string Available = "Available";

    /// <summary>The owner module or record does not exist on main yet (credit-limit and collateral masters).</summary>
    public const string NoSource = "NoSource";

    /// <summary>The owner exists but is not composed, failed or answered a malformed value: no number.</summary>
    public const string Unavailable = "Unavailable";
}

/// <summary>The stable wire names of a figure's <c>kind</c>.</summary>
public static class SalesDraftRiskFigureKindsV1
{
    public const string OpenReceivables = "OpenReceivables";
    public const string ShippedNotInvoiced = "ShippedNotInvoiced";
    public const string ApprovedUnshippedRemainder = "ApprovedUnshippedRemainder";

    /// <summary>
    /// SAT-D311 (EK60): the part of <see cref="ShippedNotInvoiced"/> whose Sales invoice is finalized but not yet processed by
    /// Finance. A displayed SUB-ROW of the shipped-not-invoiced total, never added to the gross risk a second time; once Finance
    /// processes the invoice the amount leaves this row and the total and is in <see cref="OpenReceivables"/> (no double count).
    /// </summary>
    public const string InvoicedAwaitingFinance = "InvoicedAwaitingFinance";

    /// <summary>
    /// SAT-D492: what the balance component nets off <see cref="OpenReceivables"/> — unallocated payments, received advances and
    /// overpayments, and open supplier invoices (due or not). A displayed row: the totals already hold the netted, floored balance.
    /// </summary>
    public const string BalanceDeductions = "BalanceDeductions";

    /// <summary>
    /// SAT-D492 with SINAN-CEVAP 7545199574 §3: the customer's uncollected cheques and notes. A displayed row: the totals already
    /// hold them, added after the balance's zero floor (their receivable is out of the balance).
    /// </summary>
    public const string DocumentaryRisk = "DocumentaryRisk";

    public const string CreditLimit = "CreditLimit";
    public const string Collateral = "Collateral";

    /// <summary>SAT-D48: this order as far as it is not already in the approved remainder.</summary>
    public const string ThisOrder = "ThisOrder";
}

/// <summary>The stable source names of the parts Sales computes itself or cannot reach.</summary>
public static class SalesDraftRiskSourcesV1
{
    /// <summary>The customer's open approved orders in the Sales store, with the delivery owner's shipped totals (AT-024 port).</summary>
    public const string ApprovedOrderRemainders = "sales.approved-order-remainders";

    /// <summary>
    /// DEC-FIN-007 second stage (plan S0): the Logistics owner's posted shipment shares (<see cref="ISalesInvoiceableShipmentReadPortV1"/>)
    /// and its definite shipments (AT-024) less the shares on a FINALIZED Sales invoice, priced by Sales' totals calculator.
    /// </summary>
    public const string UnbilledShipments = "sales.unbilled-shipments";

    /// <summary>SAT-D311: the shares of the customer on a finalized Sales invoice that Finance has not processed yet.</summary>
    public const string FinalizedInvoices = "sales.finalized-invoices";

    /// <summary>The customer-finance owner of <see cref="ISalesPartyRiskReadPortV1"/>, when it is not composed or did not answer.</summary>
    public const string PartyRiskOwner = "party-risk-owner";

    /// <summary>SAT-D48: the order being checked (the Sales aggregate; its VAT-included total is API-03's).</summary>
    public const string ThisOrder = "sales.this-order";
}

/// <summary>The stable reason codes the Sales risk read adds to the calculator's own (<c>SalesRiskReasonCodes</c>).</summary>
public static class SalesDraftRiskReasonCodesV1
{
    /// <summary>No customer-finance owner registered <see cref="ISalesPartyRiskReadPortV1"/>, or it failed.</summary>
    public const string PartyRiskProviderUnavailable = "party_risk_provider_unavailable";

    /// <summary>The customer-finance owner answered another company or customer, or a malformed figure.</summary>
    public const string PartyRiskAnswerInvalid = "party_risk_answer_invalid";

    /// <summary>The Logistics owner of <see cref="ISalesInvoiceableShipmentReadPortV1"/> is not composed or failed.</summary>
    public const string ShipmentProviderUnavailable = "shipment_provider_unavailable";

    /// <summary>The Logistics owner answered another company or customer account, a malformed share or a duplicate shipment.</summary>
    public const string ShipmentAnswerInvalid = "shipment_answer_invalid";

    /// <summary>The customer has more posted shares (or orders behind them) than one read takes: never a partial (smaller) sum.</summary>
    public const string ShipmentReadBoundExceeded = "shipment_read_bound_exceeded";

    /// <summary>
    /// Plan S0 (c): the posted shares of an order line exceed the definite shipments the delivery owner recorded for it — the two
    /// owner facts the remainder and the unbilled stage rest on disagree, so neither part is counted.
    /// </summary>
    public const string ShipmentFactsInconsistent = "shipment_facts_inconsistent";

    /// <summary>Sales' own invoice records could not be read: which shares are on a finalized invoice is unknown.</summary>
    public const string InvoiceRecordUnavailable = "invoice_record_unavailable";

    /// <summary>
    /// SAT-D311 / plan S0 (b): a share is on a finalized Sales invoice, and whether Finance already processed it (then it is in the
    /// open receivables) must come from the SAME Finance answer as the open receivables — that answer does not carry it yet. Neither
    /// counting it (a possible double count) nor leaving it out (a possible gap) is safe, so the stage is not answered.
    /// </summary>
    public const string FinanceProcessedSetUnavailable = "finance_processed_set_unavailable";

    /// <summary>An open approved order exists but the delivery owner (AT-024) is not composed or failed.</summary>
    public const string DeliveryProviderUnavailable = "delivery_provider_unavailable";

    /// <summary>SAT-D406: an open approved order exists but the shipment plan owner (SAT-D367, Logistics) is not composed, failed or refused.</summary>
    public const string PlanProviderUnavailable = "plan_provider_unavailable";

    /// <summary>SAT-D406: the shipment plan owner answered another company, an order not asked or left unanswered, a duplicate line or a quantity in another unit than the order line's.</summary>
    public const string PlanAnswerInvalid = "plan_answer_invalid";

    /// <summary>The delivery owner answered another company or order, an unknown line, or a total in another unit.</summary>
    public const string DeliveryAnswerInvalid = "delivery_answer_invalid";

    /// <summary>A line of an approved order has no unit price: an unpriced line is not free (never zero).</summary>
    public const string OrderLineUnpriced = "order_line_unpriced";

    /// <summary>A line is priced in another unit than it is ordered in; no unit conversion is applied here.</summary>
    public const string PriceUnitConversionUnavailable = "price_unit_conversion_unavailable";

    /// <summary>The approved quantities of an order awaiting re-approval cannot be taken exactly.</summary>
    public const string OrderBasisUnreadable = "order_basis_unreadable";

    /// <summary>
    /// SAT-D46: an order amount enters the risk VAT-included, from Sales' totals calculator (API-03), which does not exist yet.
    /// The VAT-excluded net is never put in its place.
    /// </summary>
    public const string VatInclusiveAmountUnavailable = "vat_inclusive_amount_unavailable";

    /// <summary>The customer has more open approved orders than one read takes: never a partial (smaller) sum.</summary>
    public const string OrderReadBoundExceeded = "order_read_bound_exceeded";
}

/// <summary>
/// MOD-01 / API-06: <c>GET /api/v1/sales/drafts/{id}/risk-check</c> under <c>sales.drafts.read</c>.
/// <list type="bullet">
/// <item><c>result</c>: <c>Within</c>, <c>Over</c> (the total with this order EXCEEDS the limit; equal is within, SAT-D49) or
/// <c>Unavailable</c>, with every <c>reasons</c> entry when it is not a plain answer. Decided in the credit limit's currency
/// alone (SAT-D53, SAT-D80): the local (TL) total is information only and never adds a reason or blocks the result.</item>
/// <item><c>inLocalCurrency</c> and <c>inLimitCurrency</c> (SAT-D53): the totals in the company's local currency (TL) and in the limit's
/// currency — each <c>{currencyId, grossRisk, grossRiskWithThisOrder}</c>; null when that currency (or its money scale) is not
/// known. <c>grossRisk</c> = open receivables + shipped-not-invoiced + approved-unshipped remainder (DEC-FIN-007);
/// <c>grossRiskWithThisOrder</c> adds <c>thisOrder</c> (SAT-D48). Amounts in another currency need the DEC-FIN-010 rate
/// (SAT-D47); without a rate record the total is null.</item>
/// <item><c>components</c>: the three stages in that order (open receivables, shipped-not-invoiced, approved-unshipped remainder),
/// then the SAT-D311 sub-row <c>InvoicedAwaitingFinance</c> — a part of shipped-not-invoiced shown on its own, never added again —
/// and the SAT-D492 row <c>BalanceDeductions</c> — what the balance nets off the open receivables (the open receivables stage in
/// the totals is the netted balance in TL, floored at zero, not the gross receivables shown) — and <c>DocumentaryRisk</c>
/// (uncollected cheques/notes, out of the balance and added after its floor); <c>thisOrder</c>; <c>creditLimit</c>; <c>collateral</c> — shown
/// only, never part of the gross risk (net-risk policy, OPEN-010 open).</item>
/// <item><c>amountDisclosure</c>: <c>Withheld</c> without the price read — every amount is then null; the states, sources,
/// reasons, currencies and the result stay.</item>
/// </list>
/// </summary>
public sealed record SalesOrderDraftRiskCheckResponse(
    string DraftVersion,
    Guid PartyId,
    Guid CompanyAccountId,
    string Result,
    IReadOnlyList<SalesDraftRiskReasonV1> Reasons,
    SalesPriceDisclosure AmountDisclosure,
    SalesDraftRiskTotalsV1? InLocalCurrency,
    SalesDraftRiskTotalsV1? InLimitCurrency,
    IReadOnlyList<SalesDraftRiskFigureV1> Components,
    SalesDraftRiskFigureV1 ThisOrder,
    SalesDraftRiskFigureV1 CreditLimit,
    SalesDraftRiskFigureV1 Collateral);

/// <summary>SAT-D53: the risk totals in one currency (amounts null when not computable or withheld).</summary>
public sealed record SalesDraftRiskTotalsV1(Guid CurrencyId, string? GrossRisk, string? GrossRiskWithThisOrder);

/// <summary>Why the result is not a plain "Within" / "Over": the part it is about (or <c>Check</c>) and a stable code.</summary>
public sealed record SalesDraftRiskReasonV1(string Component, string Code);

/// <summary>
/// One part of the check: its kind, its owner's source name, its state, the tax basis of its amounts (<c>IncludingTax</c> /
/// <c>ExcludingTax</c>; null for a limit or when not answered), its amounts per currency (null when not available or withheld;
/// an empty list is a recorded zero) and the reason when it is not available.
/// </summary>
public sealed record SalesDraftRiskFigureV1(
    string Kind,
    string Source,
    string State,
    string? TaxBasis,
    IReadOnlyList<SalesDraftRiskAmountV1>? Amounts,
    string? ReasonCode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SalesPartyRiskPolicyProofV1>? PolicyProofs = null);

/// <summary>One amount in one currency as exact invariant text (padded to that currency's approved money scale when it is known).</summary>
public sealed record SalesDraftRiskAmountV1(Guid CurrencyId, string Amount);
