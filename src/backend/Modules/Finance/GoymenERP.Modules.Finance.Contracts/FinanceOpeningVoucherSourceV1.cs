using System.Data.Common;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// FNS-D310 S7: what Accounting's opening voucher reads from Finance, on the voucher's OWN open connection and transaction
/// so that the answer still holds when the voucher commits: the transaction must be SERIALIZABLE, and the voucher takes the
/// release gate's exclusive lock BEFORE these reads (a line takes it shared before it is written). Finance only reads: it writes no voucher and no approval.
/// An answer that could not be read is <see cref="FinanceOpeningVoucherSourceStatusV1.Unavailable"/> and carries no list;
/// it is never an empty list.
/// </summary>
public enum FinanceOpeningVoucherSourceStatusV1
{
    Read = 1,
    Unavailable = 2,
}

/// <summary>
/// One line of an approved open-item or instrument opening batch that is not recorded yet. A line taken out of its batch with
/// a reason by a second person is not listed; credit limit batches move no balance and are never listed.
/// </summary>
/// <param name="BatchKind"><see cref="FinanceOpeningLateLedgerFormatV1.OpenItems"/> or <see cref="FinanceOpeningLateLedgerFormatV1.Instruments"/>.</param>
/// <param name="DocumentNumber">The document number, or the serial number of a cheque or note.</param>
/// <param name="Amount">The exact amount the line will record, in its own currency.</param>
/// <param name="ReasonCode">The code its batch stopped with, or <see cref="FinanceOpeningPendingLineV1.NotApplied"/>.</param>
public sealed record FinanceOpeningPendingLineV1(string BatchKind, Guid BatchId, int LineNumber, string DocumentNumber,
    string Amount, Guid CurrencyId, string CurrencyCode, string ReasonCode)
{
    public const string NotApplied = "opening_line_not_applied";
}

public sealed record FinanceOpeningPendingLinesAnswerV1(FinanceOpeningVoucherSourceStatusV1 Status,
    IReadOnlyList<FinanceOpeningPendingLineV1> Lines);

/// <summary>
/// The opening open items recorded on the cut-off day, per Cari account, source kind, currency and document rate.
/// <paramref name="LocalAmount"/> is the sum of each item's own TL value (open amount x its own invoice rate, two digits,
/// half away from zero); null when an item of the group has no rate. A rate is never assumed: the group is then listed in
/// <see cref="FinanceOpeningOpenItemAmountsAnswerV1.MissingRates"/> and the voucher waits.
/// </summary>
public sealed record FinanceOpeningOpenItemAmountV1(string SourceKind, FinanceOpenItemDirectionV1 Direction, Guid PartyId,
    Guid CompanyAccountId, Guid CurrencyId, string? ExchangeRate, int Items, string Amount, string? LocalAmount);

public sealed record FinanceOpeningMissingRateV1(Guid OpenItemId, string SourceKind, Guid CompanyAccountId, Guid CurrencyId, string Amount);

public sealed record FinanceOpeningOpenItemAmountsAnswerV1(FinanceOpeningVoucherSourceStatusV1 Status, DateOnly? CutoffDate,
    IReadOnlyList<FinanceOpeningOpenItemAmountV1> Amounts, IReadOnlyList<FinanceOpeningMissingRateV1> MissingRates);

/// <summary>
/// One cheque or note opened on the cut-off day, as its approved opening line states it. The rate and the TL value of a
/// foreign-currency one are those the opening file was approved with (amount x rate, two digits, half away from zero); a TL
/// one has no rate and its own amount. A later collection or endorsement changes nothing here; a reversed opening is not listed.
/// </summary>
/// <param name="Direction"><see cref="FinanceInstrumentOpeningBatchFormatV1.Received"/> or <see cref="FinanceInstrumentOpeningBatchFormatV1.Given"/>.</param>
/// <param name="Status">The status it was opened in, as the opening file names it (InPortfolio, AtBank, Endorsed, Bounced, Protested, Issued).</param>
/// <param name="BankAccountId">The collection bank account of one at the bank, or the own bank account of a given one.</param>
/// <param name="LocalAmount">Null only when a foreign-currency line has no TL value; the voucher then waits, a rate is never assumed.</param>
public sealed record FinanceOpeningInstrumentAmountV1(Guid InstrumentId, string Direction, string Status, Guid PartyId,
    Guid CompanyAccountId, Guid? EndorseeCompanyAccountId, Guid? BankAccountId, Guid CurrencyId, string Amount, string? ExchangeRate,
    string? LocalAmount);

public sealed record FinanceOpeningInstrumentAmountsAnswerV1(FinanceOpeningVoucherSourceStatusV1 Status, DateOnly? CutoffDate,
    IReadOnlyList<FinanceOpeningInstrumentAmountV1> Instruments);

public interface IFinanceOpeningVoucherSourceReadPortV1
{
    Task<FinanceOpeningPendingLinesAnswerV1> ReadPendingLinesAsync(DbConnection connection, DbTransaction transaction,
        Guid companyId, CancellationToken cancellationToken = default);

    /// <summary>The items whose ledger day is <paramref name="cutoff"/>; a late item is dated after it and is not in the opening voucher.</summary>
    Task<FinanceOpeningOpenItemAmountsAnswerV1> ReadOpenItemAmountsAsync(DbConnection connection, DbTransaction transaction,
        Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default);

    /// <summary>The cheques and notes whose opening day is <paramref name="cutoff"/>, each with its own amount, rate and TL value.</summary>
    Task<FinanceOpeningInstrumentAmountsAnswerV1> ReadInstrumentAmountsAsync(DbConnection connection, DbTransaction transaction,
        Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default);
}
