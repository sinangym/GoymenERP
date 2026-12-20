using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>How a realized exchange difference line was measured (FX-C, FX-D).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RealizedExchangeDifferenceStatusV1>))]
public enum RealizedExchangeDifferenceStatusV1
{
    /// <summary>Calculated at the settlement day's rate (or completed later at that same day's rate).</summary>
    Calculated = 1,

    /// <summary>The settlement day's rate is not loaded yet: "hesaplanamadı", waiting for completion (SINAN-CEVAP FX-C).</summary>
    Pending = 2,

    /// <summary>The item carries no invoice rate, so there is no base to measure against.</summary>
    BaseUnknown = 3,

    /// <summary>A foreign receipt or payment closed a TRY item under the rounding rule (SINAN-CEVAP Issue #1189).</summary>
    Rounding = 4,
}

/// <summary>
/// Whether the allocation behind a line spent a receipt (money in) or a payment (money out), or (FX-F1b) which leg of an
/// approved party offset closed the item: its receivable or its payable. An offset moves no money.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RealizedExchangeDifferenceSourceV1>))]
public enum RealizedExchangeDifferenceSourceV1
{
    Receipt = 1,
    Payment = 2,
    OffsetReceivable = 3,
    OffsetPayable = 4,

    /// <summary>P2-f1d (SINAN-CEVAP 7578572430 item 1): an endorsed customer instrument's allocation (no money moves).</summary>
    Endorsement = 5,

    /// <summary>KK-1c (SINAN-CEVAP 7876968218 item 2): a foreign payable closed by a company card (no money moves).</summary>
    CompanyCardPayable = 6,
}

/// <summary>
/// One allocation's realized exchange difference as it stands now: its completing measurement when a pending one was
/// completed, else its recorded one. A released allocation (its measurement reversed) is not a line. TL figures are
/// two-decimal text; a pending or base-unknown line has no TL figures.
/// </summary>
public sealed record RealizedExchangeDifferenceLineV1(
    Guid AllocationId,
    RealizedExchangeDifferenceSourceV1 Source,
    Guid OpenItemId,
    Guid PartyId,
    Guid CompanyAccountId,
    Guid CurrencyId,
    string Amount,
    RealizedExchangeDifferenceStatusV1 Status,
    DateOnly SettlementDay,
    string? InvoiceRate,
    string? SettlementRate,
    string? BaseTry,
    string? SettledTry,
    FxDifferenceEffect? Effect,
    string? Difference,
    bool Completed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? ReversedOn = null);

/// <summary>
/// FNS-D162: one party account's "kur farkı faturası adayı" on one side — receipts (receivables) or payments (payables)
/// are never netted together, since they point at invoices in opposite directions — the gains and losses of its measured
/// lines in the range, in TL, and their net. The list only shows candidates: the invoice is issued outside the ERP in the first period, and
/// its VAT treatment is an open question for the accountant (not decided here).
/// </summary>
public sealed record RealizedExchangeDifferenceCandidateV1(
    Guid PartyId,
    Guid CompanyAccountId,
    RealizedExchangeDifferenceSourceV1 Source,
    string GainTry,
    string LossTry,
    FxDifferenceEffect NetEffect,
    string NetTry,
    int Lines);

/// <summary>
/// FX-E: the realized exchange differences whose settlement day is in [<paramref name="From"/>, <paramref name="To"/>].
/// <paramref name="Lines"/> are the measured ones (calculated, completed or rounding); <paramref name="Pending"/> the
/// ones not measured yet (no rate yet, or no invoice rate), listed apart; <paramref name="Reversed"/> the measurements of
/// allocations released since (each with the day of its reversal), shown so nothing leaves a past range silently and
/// counted in no total; <paramref name="Candidates"/> the measured lines per party account and side. Computed on request from the stored facts: a late entry can change a past range.
/// </summary>
public sealed record RealizedExchangeDifferenceReportV1(
    Guid CompanyId,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<RealizedExchangeDifferenceLineV1> Lines,
    IReadOnlyList<RealizedExchangeDifferenceLineV1> Pending,
    IReadOnlyList<RealizedExchangeDifferenceLineV1> Reversed,
    IReadOnlyList<RealizedExchangeDifferenceCandidateV1> Candidates,
    string GainTry,
    string LossTry);

[JsonConverter(typeof(JsonStringEnumConverter<RealizedExchangeDifferenceReportOutcome>))]
public enum RealizedExchangeDifferenceReportOutcome
{
    Unavailable,
    Denied,
    Found,
    /// <summary>The range is empty, reversed or longer than <see cref="RealizedExchangeDifferenceReportRules.MaximumRangeDays"/>.</summary>
    Invalid,
    /// <summary>More facts than <see cref="RealizedExchangeDifferenceReportRules.MaximumFacts"/>: refused, never cut.</summary>
    TooManyFacts,
}

public sealed record RealizedExchangeDifferenceReportResultV1(
    RealizedExchangeDifferenceReportOutcome Outcome,
    RealizedExchangeDifferenceReportV1? Report);

public static class RealizedExchangeDifferenceReportRules
{
    /// <summary>Technical bound (not policy): the longest range of one report, both days included.</summary>
    public const int MaximumRangeDays = 366;

    /// <summary>Technical bound (not policy): the most stored facts one report reads; more is refused, never cut.</summary>
    public const int MaximumFacts = 6000;

    public const string InvalidRangeCode = "finance_realized_exchange_report_range_invalid";
    public const string TooManyFactsCode = "finance_realized_exchange_report_too_many";
}

/// <summary>FX-E read port: behind the party ledger and ledger amount authorities (the same as the valuation report).</summary>
public interface IFinanceRealizedExchangeDifferenceReportServiceV1
{
    Task<RealizedExchangeDifferenceReportResultV1> ReadAuthorizedAsync(FinanceContext context, DateOnly from, DateOnly to,
        CancellationToken cancellationToken);
}
