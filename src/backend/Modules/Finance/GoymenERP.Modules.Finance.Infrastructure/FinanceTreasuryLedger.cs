using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FIN-SC36 / FNS-D102: the internal treasury ledger, not an external bank statement.
/// Each economic fact is read once: POS uses its bank net, and transfer legs use the
/// one transfer row. Drafts, proposals, allocations, due dates and imported plans do
/// not constitute money. Exact decimal text is never rounded or converted here.
/// </summary>
internal sealed class FinanceTreasuryLedger(FinanceDbContext dbContext, ICompanyContext companyContext)
{
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    internal async Task<FinanceTreasuryBalance?> ReadAsync(
        Guid companyId, ExpensePaymentSourceKind kind, Guid accountId, Guid currencyId,
        CancellationToken cancellationToken, DateOnly? throughDate = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId != companyId || companyId == Guid.Empty
            || accountId == Guid.Empty || currencyId == Guid.Empty || !Enum.IsDefined(kind)) return null;

        var accountCurrency = kind == ExpensePaymentSourceKind.Bank
            ? await dbContext.BankAccounts.AsNoTracking().Where(row => row.CompanyId == companyId && row.Id == accountId)
                .Select(row => (Guid?)row.CurrencyId).SingleOrDefaultAsync(cancellationToken)
            : await dbContext.CashAccounts.AsNoTracking().Where(row => row.CompanyId == companyId && row.Id == accountId)
                .Select(row => (Guid?)row.CurrencyId).SingleOrDefaultAsync(cancellationToken);
        if (accountCurrency != currencyId) return null;

        var incoming = new List<string>();
        var outgoing = new List<string>();
        var openingKind = kind == ExpensePaymentSourceKind.Bank
            ? FinanceOpeningBalanceService.BankAccountKind : FinanceOpeningBalanceService.CashAccountKind;
        var openings = await dbContext.OpeningBalanceMovements.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.TargetKind == openingKind && row.TargetId == accountId
                && (!throughDate.HasValue || row.OccurredOn <= throughDate.Value))
            .Select(row => new { row.Kind, row.CurrencyId, row.Direction, row.AmountText })
            .ToListAsync(cancellationToken);
        foreach (var row in openings)
        {
            if (row.CurrencyId != currencyId || row.Direction is not null) return null;
            if (row.Kind == FinanceOpeningBalanceService.OpeningMovement) incoming.Add(row.AmountText);
            else if (row.Kind == FinanceOpeningBalanceService.ReversalMovement) outgoing.Add(row.AmountText);
            else return null;
        }

        if (kind == ExpensePaymentSourceKind.Bank)
        {
            // Credit plans are not money. Only the approved, explicitly documented actual bank leg is read.
            var credits = await dbContext.CreditMovements.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.BankAccountId == accountId && row.Status == 2)
                .Select(row => new { row.CreditAccountId, row.CurrencyId, row.Kind, row.BankAmountText, row.SourceJson })
                .ToListAsync(cancellationToken);
            foreach (var row in credits)
            {
                if (row.CurrencyId != currencyId || row.BankAmountText is null) return null;
                if (throughDate.HasValue || row.Kind == (int)CreditMovementKindV1.NonCashCompensation
                    || row.Kind == (int)CreditMovementKindV1.NonCashRepayment)
                {
                    // FIN-S17 / #1189 6957888388 (GOV-D16): the actual bank date belongs to the
                    // immutable approved source, not its separate AccountingDate or approval time.
                    // A missing/mismatched source cannot become an empty dated balance.
                    CreditMovementProposeV1? source;
                    try { source = JsonSerializer.Deserialize<CreditMovementProposeV1>(row.SourceJson, Json); }
                    catch (JsonException) { return null; }
                    if (source is null || source.TransactionDate == default || source.CreditAccountId != row.CreditAccountId
                        || (int)source.Kind != row.Kind || source.Kind is not (CreditMovementKindV1.Drawdown or CreditMovementKindV1.Repayment
                            or CreditMovementKindV1.NonCashCompensation or CreditMovementKindV1.NonCashRepayment)
                        || (row.Kind == (int)CreditMovementKindV1.NonCashCompensation
                            || row.Kind == (int)CreditMovementKindV1.NonCashRepayment)
                            && FinanceCreditMovementPolicyV1.Validate(source).Count != 0
                        || source.BankEffect is not { } bank || bank.BankAccountId != accountId
                        || bank.Amount != row.BankAmountText) return null;
                    if (throughDate.HasValue && source.TransactionDate > throughDate.Value) continue;
                }
                if (row.Kind == (int)CreditMovementKindV1.Drawdown) incoming.Add(row.BankAmountText);
                else if (row.Kind == (int)CreditMovementKindV1.Repayment
                    || row.Kind == (int)CreditMovementKindV1.NonCashCompensation || row.Kind == (int)CreditMovementKindV1.NonCashRepayment)
                    outgoing.Add(row.BankAmountText);
                else return null;
            }

            var receipts = await dbContext.MoneyEvents.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.TreasuryKind == TreasuryKinds.Bank
                    && row.TreasuryAccountId == accountId
                    && (!throughDate.HasValue || row.OccurredOn <= throughDate.Value))
                .Select(row => new { row.Kind, row.CurrencyId, row.AmountText, row.PosBankNetAmountText })
                .ToListAsync(cancellationToken);
            foreach (var row in receipts)
            {
                if (row.CurrencyId != currencyId) return null;
                var amount = row.PosBankNetAmountText ?? row.AmountText;
                if (row.Kind is MoneyEventKinds.ManualBankReceiptRecorded or MoneyEventKinds.CustomerInstrumentCollected)
                    incoming.Add(amount);
                else if (row.Kind == MoneyEventKinds.ManualBankReceiptReversed) outgoing.Add(amount);
                else return null;
            }

            // P2-f2: an opening instrument whose receivable the opening closed is collected as a bank inflow only — no money
            // event exists for it; its collection movement (to Collected, without a collection source) is the inflow.
            var openingCollections = await (
                    from movement in dbContext.CustomerInstrumentMovements.AsNoTracking()
                    join instrument in dbContext.CustomerInstruments.AsNoTracking() on movement.InstrumentId equals instrument.Id
                    where movement.CompanyId == companyId && movement.TreasuryAccountId == accountId
                        && movement.ToStatus == (int)CustomerInstrumentStatus.Collected && movement.CollectionSourceId == null
                        // #1307 review B P3 (defence in depth beside CK_CustomerInstruments_State): only an opening
                        // instrument whose receivable the opening closed is collected without a source.
                        && (instrument.OpeningStatus == (int)CustomerInstrumentStatus.InPortfolio
                            || instrument.OpeningStatus == (int)CustomerInstrumentStatus.AtBankForCollection)
                        && (!throughDate.HasValue || movement.OccurredOn <= throughDate.Value)
                    select new { instrument.CurrencyId, instrument.AmountText })
                .ToListAsync(cancellationToken);
            foreach (var row in openingCollections)
            {
                if (row.CurrencyId != currencyId) return null;
                incoming.Add(row.AmountText);
            }

            if (!await AddPaymentsAsync(TreasuryKinds.Bank)) return null;
            // P2-f1b: a given instrument's payment at maturity is the bank's one outflow for it (its movement row).
            var givenInstrumentPayments = await dbContext.GivenInstrumentMovements.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.BankAccountId == accountId
                    && row.ToStatus == (int)GivenInstrumentStatus.Paid
                    && (!throughDate.HasValue || row.OccurredOn <= throughDate.Value))
                .Select(row => new { row.CurrencyId, row.AmountText }).ToListAsync(cancellationToken);
            foreach (var row in givenInstrumentPayments)
            {
                if (row.CurrencyId != currencyId) return null;
                outgoing.Add(row.AmountText);
            }
        }
        else
        {
            // E-35 (FNS-D206/D207): the cash book reads its own cash receipts (and their reversals) and its own cash payments
            // (and their reversals); a bank event never reaches it, nor a cash event the bank book.
            var cashReceipts = await dbContext.MoneyEvents.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.TreasuryKind == TreasuryKinds.Cash
                    && row.TreasuryAccountId == accountId
                    && (!throughDate.HasValue || row.OccurredOn <= throughDate.Value))
                .Select(row => new { row.Kind, row.CurrencyId, row.AmountText, row.PosBankNetAmountText })
                .ToListAsync(cancellationToken);
            foreach (var row in cashReceipts)
            {
                if (row.CurrencyId != currencyId || row.PosBankNetAmountText is not null) return null;
                if (row.Kind == MoneyEventKinds.ManualBankReceiptRecorded) incoming.Add(row.AmountText);
                else if (row.Kind == MoneyEventKinds.ManualBankReceiptReversed) outgoing.Add(row.AmountText);
                else return null;
            }

            if (!await AddPaymentsAsync(TreasuryKinds.Cash)) return null;
        }

        var storedKind = kind == ExpensePaymentSourceKind.Bank
            ? ExpensePaymentSourceKinds.Bank : ExpensePaymentSourceKinds.Cash;
        var expenses = await dbContext.ExpensePayments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.SourceKind == storedKind
                && row.TreasuryAccountId == accountId && row.Status == ExpensePaymentStatuses.Recorded)
            .Where(row => !throughDate.HasValue || row.OccurredOn <= throughDate.Value)
            .Select(row => new { row.CurrencyId, row.AmountText }).ToListAsync(cancellationToken);
        foreach (var row in expenses)
        {
            if (row.CurrencyId != currencyId) return null;
            outgoing.Add(row.AmountText);
        }

        // FNS-D213/D215: a rejected record-first payment stays recorded (its outflow above is unchanged history); its
        // rejection brings the exact amount back into the same account on the rejection day.
        // FNS-D249: a rejection into the payee's receivable brings nothing back; only a reversal is an inflow.
        var expenseRejections = await dbContext.ExpensePaymentRejections.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.SourceKind == storedKind && row.TreasuryAccountId == accountId
                && row.Disposition == ExpensePaymentRejectionDispositions.Reversal)
            .Where(row => !throughDate.HasValue || row.OccurredOn <= throughDate.Value)
            .Select(row => new { row.CurrencyId, row.AmountText }).ToListAsync(cancellationToken);
        foreach (var row in expenseRejections)
        {
            if (row.CurrencyId != currencyId) return null;
            incoming.Add(row.AmountText);
        }
        // İP-15 3b-2 c (additive): an employee advance payment is an outflow of its account and a refund an inflow, from the
        // record (record-first); a rejected one stays (unchanged history) and its reversal moves the amount back on its day.
        // FNS-D249: a receivable opening (no money moved) is not a treasury movement.
        var advanceMovements = await dbContext.EmployeeAdvanceMovements.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.SourceKind == storedKind && row.TreasuryAccountId == accountId
                && row.Kind != FinanceEmployeeAdvanceMovementKinds.Receivable)
            .Select(row => new { row.Kind, row.Status, row.CurrencyId, row.AmountText, row.OccurredOn, row.ReversalOn })
            .ToListAsync(cancellationToken);
        foreach (var row in advanceMovements)
        {
            if (row.CurrencyId != currencyId || row.Kind is not (FinanceEmployeeAdvanceMovementKinds.Payment
                    or FinanceEmployeeAdvanceMovementKinds.Refund)) return null;
            var payment = row.Kind == FinanceEmployeeAdvanceMovementKinds.Payment;
            // kural: an employee advance refund is money in only once an independent person
            // approved it (on the day it was received); a waiting or rejected refund never entered (no reversal either). Only this
            // movement changes; every other record-first movement keeps its rule.
            if (!payment)
            {
                if (row.Status == FinanceEmployeeAdvanceMovementStatuses.Approved && (!throughDate.HasValue || row.OccurredOn <= throughDate.Value))
                    incoming.Add(row.AmountText);
                continue;
            }
            if (!throughDate.HasValue || row.OccurredOn <= throughDate.Value) (payment ? outgoing : incoming).Add(row.AmountText);
            if (row.ReversalOn is { } reversed && (!throughDate.HasValue || reversed <= throughDate.Value))
                (payment ? incoming : outgoing).Add(row.AmountText);
        }

        // FNS-D142 (additive): an approved claim's cash payment is an outflow from the record; its rejection's reversal an inflow.
        var claimPayments = await dbContext.ExpenseClaimCashPayments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.SourceKind == storedKind && row.TreasuryAccountId == accountId)
            .Select(row => new { row.CurrencyId, row.AmountText, row.OccurredOn, row.ReversalOn })
            .ToListAsync(cancellationToken);
        foreach (var row in claimPayments)
        {
            if (row.CurrencyId != currencyId) return null;
            if (!throughDate.HasValue || row.OccurredOn <= throughDate.Value) outgoing.Add(row.AmountText);
            if (row.ReversalOn is { } reversed && (!throughDate.HasValue || reversed <= throughDate.Value)) incoming.Add(row.AmountText);
        }

        var transferKind = kind == ExpensePaymentSourceKind.Bank
            ? CashTransferAccountKinds.Bank : CashTransferAccountKinds.Cash;
        var transfers = await dbContext.CashTransfers.AsNoTracking()
            .Where(row => row.CompanyId == companyId
                && ((row.SourceKind == transferKind && row.SourceAccountId == accountId)
                    || (row.TargetKind == transferKind && row.TargetAccountId == accountId)))
            .Where(row => !throughDate.HasValue || row.OccurredOn <= throughDate.Value)
            .Select(row => new { row.SourceKind, row.SourceAccountId, row.SourceCurrencyId, row.SourceAmountText,
                row.TargetKind, row.TargetAccountId, row.TargetCurrencyId, row.TargetAmountText })
            .ToListAsync(cancellationToken);
        foreach (var row in transfers)
        {
            if (row.SourceKind == transferKind && row.SourceAccountId == accountId)
            {
                if (row.SourceCurrencyId != currencyId) return null;
                outgoing.Add(row.SourceAmountText);
            }
            if (row.TargetKind == transferKind && row.TargetAccountId == accountId)
            {
                if (row.TargetCurrencyId != currencyId) return null;
                incoming.Add(row.TargetAmountText);
            }
        }

        // FNS-D213/D215: a rejected virman's own reversal, dated its rejection day, brings the source leg back to the source
        // account and takes the target leg out of the target account. The legs are the transfer's own (joined, not copied);
        // the transfer itself stays on its own day above, so past days do not change.
        var reversals = await (
                from decision in dbContext.CashTransferDecisions.AsNoTracking()
                join transfer in dbContext.CashTransfers.AsNoTracking()
                    on new { decision.CompanyId, Id = decision.TransferId } equals new { transfer.CompanyId, transfer.Id }
                where decision.CompanyId == companyId && decision.Decision == CashTransferDecisions.Rejected
                    && ((transfer.SourceKind == transferKind && transfer.SourceAccountId == accountId)
                        || (transfer.TargetKind == transferKind && transfer.TargetAccountId == accountId))
                select new { decision.ReversalOccurredOn, transfer.SourceKind, transfer.SourceAccountId, transfer.SourceCurrencyId,
                    transfer.SourceAmountText, transfer.TargetKind, transfer.TargetAccountId, transfer.TargetCurrencyId,
                    transfer.TargetAmountText })
            .ToListAsync(cancellationToken);
        foreach (var row in reversals)
        {
            if (row.ReversalOccurredOn is not { } reversedOn) return null;
            if (throughDate.HasValue && reversedOn > throughDate.Value) continue;
            if (row.SourceKind == transferKind && row.SourceAccountId == accountId)
            {
                if (row.SourceCurrencyId != currencyId) return null;
                incoming.Add(row.SourceAmountText);
            }
            if (row.TargetKind == transferKind && row.TargetAccountId == accountId)
            {
                if (row.TargetCurrencyId != currencyId) return null;
                outgoing.Add(row.TargetAmountText);
            }
        }

        return FinanceTreasuryBalance.TryCreate(incoming, outgoing);

        // A manual payment of this kind is an outflow of its account; its approved reversal brings the amount back.
        async Task<bool> AddPaymentsAsync(int treasuryKind)
        {
            var payments = await dbContext.OutgoingMoneyEvents.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.TreasuryKind == treasuryKind && row.TreasuryAccountId == accountId
                    && (!throughDate.HasValue || row.OccurredOn <= throughDate.Value))
                .Select(row => new { row.CurrencyId, row.AmountText }).ToListAsync(cancellationToken);
            foreach (var row in payments)
            {
                if (row.CurrencyId != currencyId) return false;
                outgoing.Add(row.AmountText);
            }
            var reversals = await dbContext.OutgoingMoneyEventReversals.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.TreasuryKind == treasuryKind && row.TreasuryAccountId == accountId
                    && (!throughDate.HasValue || row.OccurredOn <= throughDate.Value))
                .Select(row => new { row.CurrencyId, row.AmountText }).ToListAsync(cancellationToken);
            foreach (var row in reversals)
            {
                if (row.CurrencyId != currencyId) return false;
                incoming.Add(row.AmountText);
            }
            return true;
        }
    }
}

internal sealed record FinanceTreasuryBalance(FinanceExactDecimalText Incoming, FinanceExactDecimalText Outgoing)
{
    internal bool Covers(FinanceExactDecimalText amount) => Incoming.CompareTo(Outgoing.Add(amount)) >= 0;
    internal bool IsZero => Incoming.CompareTo(Outgoing) == 0;

    internal static FinanceTreasuryBalance? TryCreate(IEnumerable<string> incoming, IEnumerable<string> outgoing)
    {
        var credit = new FinanceExactDecimalText(0, 0);
        var debit = new FinanceExactDecimalText(0, 0);
        foreach (var text in incoming)
        {
            if (!FinanceExactDecimalText.TryParseNonNegative(text, out var value)) return null;
            credit = credit.Add(value);
        }
        foreach (var text in outgoing)
        {
            if (!FinanceExactDecimalText.TryParseNonNegative(text, out var value)) return null;
            debit = debit.Add(value);
        }
        return new FinanceTreasuryBalance(credit, debit);
    }
}

/// <summary>
/// A write guard only inside the caller's SERIALIZABLE Finance transaction. Range locks
/// cover the ledger reads until the same transaction writes the money fact and commits;
/// a read followed by an unrelated SaveChanges transaction is deliberately unavailable.
/// </summary>
public sealed class InternalLedgerTreasuryBalanceGuard(
    FinanceDbContext dbContext, ICompanyContext companyContext) : IFinanceTreasuryBalanceGuard
{
    public async Task<TreasuryBalanceAnswer> CheckOutgoingAsync(
        FinanceContext context, ExpensePaymentSourceKind sourceKind, Guid treasuryAccountId,
        MoneyText money, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (money is null || !dbContext.Database.IsRelational()
            || dbContext.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable
            || !FinanceExactDecimalText.TryParseNonNegative(money.Amount, out var amount))
            return new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Unavailable, TreasuryBalanceAnswer.UnavailableCode);
        var balance = await new FinanceTreasuryLedger(dbContext, companyContext)
            .ReadAsync(context.CompanyId, sourceKind, treasuryAccountId, money.CurrencyId, cancellationToken);
        return Answer(balance is null ? null : balance.Covers(amount));
    }

    /// <summary>
    /// FNS-D214: the outflow is dated <paramref name="day"/>; the balance through that day and the balance with every
    /// recorded movement (a later-dated one included) must both cover it, under the same SERIALIZABLE read.
    /// </summary>
    public async Task<TreasuryBalanceAnswer> CheckOutgoingOnAsync(
        FinanceContext context, ExpensePaymentSourceKind sourceKind, Guid treasuryAccountId,
        MoneyText money, DateOnly day, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (money is null || day == default || !dbContext.Database.IsRelational()
            || dbContext.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable
            || !FinanceExactDecimalText.TryParseNonNegative(money.Amount, out var amount))
            return Answer(null);
        var ledger = new FinanceTreasuryLedger(dbContext, companyContext);
        var onDay = await ledger.ReadAsync(context.CompanyId, sourceKind, treasuryAccountId, money.CurrencyId,
            cancellationToken, day);
        if (onDay is null) return Answer(null);
        var latest = await ledger.ReadAsync(context.CompanyId, sourceKind, treasuryAccountId, money.CurrencyId,
            cancellationToken);
        return Answer(latest is null ? null : onDay.Covers(amount) && latest.Covers(amount));
    }

    private static TreasuryBalanceAnswer Answer(bool? covers) => covers switch
    {
        null => new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Unavailable, TreasuryBalanceAnswer.UnavailableCode),
        true => new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Sufficient, null),
        false => new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Insufficient, TreasuryBalanceAnswer.InsufficientCode),
    };
}
