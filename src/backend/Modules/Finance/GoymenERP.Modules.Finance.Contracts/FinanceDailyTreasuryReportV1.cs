using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>H-3: the side of one treasury movement on the reported day.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceDailyTreasuryMovementDirectionV1>))]
public enum FinanceDailyTreasuryMovementDirectionV1
{
    Incoming = 1,
    Outgoing = 2,
}

/// <summary>H-3: what a treasury movement is — the ledger fact's own source, never a guess from its amount or text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceDailyTreasuryMovementSourceV1>))]
public enum FinanceDailyTreasuryMovementSourceV1
{
    OpeningBalance = 1,
    OpeningBalanceReversal = 2,
    CreditDrawdown = 3,
    CreditRepayment = 4,
    Receipt = 5,
    ReceiptReversal = 6,
    CustomerInstrumentCollection = 7,
    Payment = 8,
    PaymentReversal = 9,
    GivenInstrumentPayment = 10,
    ExpensePayment = 11,
    TransferOut = 12,
    TransferIn = 13,
}

/// <summary>
/// H-3: one movement of the reported day. <see cref="Amount"/> is the ledger's exact positive decimal text in the account's
/// own currency. <see cref="DocumentNumber"/> is the source document's number (a cheque or note's serial number for an
/// instrument), null when the source has none; <see cref="PartyId"/> is the counterparty the source names, and
/// <see cref="PartyDisplay"/> Cari's current presentation of it (null when Cari does not answer it);
/// <see cref="Description"/> is the source's own description (a credit's lender name), null when it has none.
/// </summary>
public sealed record FinanceDailyTreasuryMovementV1(
    FinanceDailyTreasuryMovementSourceV1 Source,
    Guid SourceId,
    FinanceDailyTreasuryMovementDirectionV1 Direction,
    string Amount,
    string? DocumentNumber,
    Guid? PartyId,
    PartyDisplayView? PartyDisplay,
    string? Description);

/// <summary>
/// H-3: one treasury account on the reported day, in its own currency. <see cref="OpeningBalance"/> is the ledger balance
/// at the end of the previous day, <see cref="ClosingBalance"/> at the end of the reported day (the H-2 balance through that
/// day), and <see cref="IncomingTotal"/> / <see cref="OutgoingTotal"/> the day's sides: opening + incoming − outgoing =
/// closing, computed by the server from the same facts. Balances may carry a leading <c>-</c>; totals never do.
/// </summary>
public sealed record FinanceDailyTreasuryAccountV1(
    FinanceTreasuryAccountKindV1 Kind,
    Guid AccountId,
    string DisplayName,
    Guid CurrencyId,
    string OpeningBalance,
    string IncomingTotal,
    string OutgoingTotal,
    string ClosingBalance,
    IReadOnlyList<FinanceDailyTreasuryMovementV1> Movements);

/// <summary>
/// H-3: the sum of the accounts of one kind in one currency (<see cref="Kind"/> set) or of every account of the company in
/// one currency (<see cref="Kind"/> null). Different currencies are never summed or converted (FNS-D6). A transfer between
/// two accounts of the same total is in both its incoming and its outgoing total.
/// </summary>
public sealed record FinanceDailyTreasuryTotalV1(
    FinanceTreasuryAccountKindV1? Kind,
    Guid CurrencyId,
    int AccountCount,
    string OpeningBalance,
    string IncomingTotal,
    string OutgoingTotal,
    string ClosingBalance);

/// <summary>
/// H-3 (FNS-D204: "günlük kasa raporu"): the daily cash and bank report of the context company for one business date —
/// <c>GET /api/v1/finance/daily-treasury-report?businessDate=</c>. Every approved bank account and every approved or
/// passive cash account, bank first, each with its day; <see cref="KindTotals"/> per kind and currency and
/// <see cref="CompanyTotals"/> per currency. Read only, under <c>finance.treasury-balance.read</c>, from the internal treasury
/// ledger of H-2 (no new ledger). <see cref="BusinessDate"/> is the reported day: the request's, or the server's Europe/Istanbul
/// business day when the request names none.
/// </summary>
public sealed record FinanceDailyTreasuryReportV1(
    Guid CompanyId,
    DateOnly BusinessDate,
    IReadOnlyList<FinanceDailyTreasuryAccountV1> Accounts,
    IReadOnlyList<FinanceDailyTreasuryTotalV1> KindTotals,
    IReadOnlyList<FinanceDailyTreasuryTotalV1> CompanyTotals);

/// <summary>H-3: the stable answer of the daily report read.</summary>
public enum FinanceDailyTreasuryReportOutcomeV1
{
    Unavailable,
    Denied,
    Invalid,
    TooManyMovements,
    Found,
}

public sealed record FinanceDailyTreasuryReportResultV1(
    FinanceDailyTreasuryReportOutcomeV1 Outcome,
    FinanceDailyTreasuryReportV1? Report);

public static class FinanceDailyTreasuryReportRules
{
    /// <summary>
    /// ASSUMPTION-FIN-DAILY-REPORT-ROWS (technical, reversible): one answer carries at most this many movements of the day; a
    /// day with more is refused with <see cref="TooManyMovementsCode"/> rather than cut, because a cut list would not add up
    /// to the totals it is shown with. Not a business policy — a response-size guard, like the party ledger's.
    /// </summary>
    public const int MaximumMovements = 2000;

    public const string TooManyMovementsCode = "finance_daily_treasury_report_too_many_movements";
}

/// <summary>
/// H-3: the authorized daily report. It measures <c>finance.treasury-balance.read</c> (the H-2 name; no new name, no grant)
/// for the server's actor and company before and after the read; with no <c>businessDate</c> it reports the server's business
/// day. A ledger any account cannot tell makes the whole report Unavailable — a total is never shown without one of its
/// accounts, and never as zero. It writes nothing.
/// </summary>
public interface IFinanceDailyTreasuryReportReadV1
{
    Task<FinanceDailyTreasuryReportResultV1> ReadAuthorizedAsync(
        FinanceContext context,
        DateOnly? businessDate,
        CancellationToken cancellationToken);
}
