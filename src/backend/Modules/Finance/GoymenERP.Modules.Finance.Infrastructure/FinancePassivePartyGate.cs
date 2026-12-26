using System.Data;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// Pasif cari çekirdeği (proje kuralı rule, 23 December 2026; ALS-D99 (3)): a passive party account (the account or the
/// party itself not active) still takes NEW money that does not exceed its open items in that direction: incoming money (cash
/// or bank receipt, a new customer cheque or note) up to what the party still owes on its open receivable items, outgoing money
/// (bank or cash payment, a given cheque or note, a cheque endorsed to it) up to what the company still owes it on its open
/// payable items, a customer advance refund up to the customer's refundable money as the opening lane's ONE measure gives it
/// (<see cref="FinanceCustomerRefundCashUseGuard.MeasureAsync"/>: collected − reserved refund requests − cash used by
/// shipments, never below zero; not known → refused 503, <see cref="RefundShippedPrepaymentUnavailableCode"/>; above it →
/// the measure's own refusal, <see cref="FinanceCustomerRefundCashUseGuard.ExceedsCode"/>). This is the ONE check those commands
/// use; a cheque taken before the party went passive (its collection, deposit, dishonour, return and the customer side of its
/// endorsement) is not measured at all. Since Soru 9 the INCOMING side only warns
/// (<see cref="IncomingWarningAsync"/>): money from a passive account is always recorded, the excess is shown and refundable.
/// <para>
/// Each direction is measured on its own, never netted: a dual-role account that is owed 100,000.00 and owes 60,000.00 takes
/// 100,000.00 and is paid 60,000.00 (only an offset the user records nets them). The open items come from the same summary
/// the Cari ekstre shows (<see cref="PartyLedgerService"/>, its open receivable / open payable), never a second formula.
/// </para>
/// <para>
/// What is already taken against those items but not yet allocated to them is subtracted, so nothing is used twice: incoming
/// — the unallocated part of recorded receipts and collections and of endorsements, and instruments still in the portfolio or
/// at the bank; outgoing — the unallocated part of recorded payments, approved payments not yet recorded, given instruments not
/// returned or cancelled, and instruments endorsed to the account. The command's own row never counts against itself.
/// </para>
/// <para>
/// In a relational transaction the account lock (<c>finance.passive-party:{company}:{account}:{currency}</c>) is the
/// transaction's first step, and the final step of every such command measures again. A balance that cannot be read refuses
/// with <see cref="UnavailableCode"/> — unavailable when a retry may help (lock, failed read), validation failed when it will
/// not (an unreadable stored amount, a ledger over its fact bound); nothing is guessed. Still refused: outgoing money past
/// the open payable items or with none (Soru 9 keeps it). Incoming money is recorded with a warning (Soru 9).
/// </para>
/// </summary>
internal static class FinancePassivePartyGate
{
    internal const string NoOpenBalanceCode = "passive_party_has_no_open_balance";
    internal const string ExceedsCode = "passive_party_amount_exceeds_open_balance";
    internal const string UnavailableCode = "passive_party_open_balance_unavailable";

    /// <summary>
    /// kural, Soru 9 (23 December 2026): money FROM a passive account is always recorded. The part past what the party still
    /// owes is not refused; the successful answer carries this warning ("pasif cariden fazla tahsilat") and the part stays
    /// the party's unallocated receipt, refundable later through the customer advance refund (<see cref="Direction.OutgoingRefund"/>).
    /// </summary>
    internal const string IncomingExcessCode = "passive_party_receipt_exceeds_open_balance";

    /// <summary>
    /// A customer advance refund on a passive account while the refundable money cannot be measured
    /// (<see cref="FinanceCustomerRefundCashUseGuard.MeasureStatus"/> not Known: no cash-use source composed, the shipment owner
    /// or Finance's own figure unreadable, or the lock not granted): a TEMPORARY refusal (<see cref="CommandOutcome.Unavailable"/>,
    /// 503) — money does not leave while the measure is unknown; nothing is written (FNS-D245, FNS-D270).
    /// </summary>
    internal const string RefundShippedPrepaymentUnavailableCode = FinanceCustomerRefundProblemCodesV1.CashUseUnavailable;

    internal enum Direction
    {
        /// <summary>Money the party pays the company: reduces the debit (borç) balance.</summary>
        Incoming = 1,

        /// <summary>Money the company pays the party against what it owes the party: its open payable items.</summary>
        Outgoing = 2,

        /// <summary>
        /// A customer advance refund: money the company pays back out of the party's own unallocated receipts (the credit
        /// a customer left), not out of payable items.
        /// </summary>
        OutgoingRefund = 3,
    }

    private const string LockStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', "
        + "@LockTimeout = @timeout; "
        + "SELECT @result;";

    private const int LockTimeoutMilliseconds = 15000;

    internal static bool IsPassive(bool accountIsActive, bool partyIsActive) => !accountIsActive || !partyIsActive;

    /// <summary>
    /// What a customer advance refund (<see cref="Direction.OutgoingRefund"/>) is measured with: the company context the cash
    /// cover reads under, the host-composed cash-use owner (<see cref="IFinanceCustomerCashUsePortV1"/>, null = not composed)
    /// and the business day of the measure.
    /// </summary>
    internal sealed record RefundMeasure(ICompanyContext CompanyContext, IFinanceCustomerCashUsePortV1? CashUses, DateOnly AsOf);

    /// <summary>
    /// The refusal for <paramref name="amountText"/> in <paramref name="direction"/> on a passive account, or null when it
    /// fits. Takes the account lock first when a relational transaction is open; a lock not granted is unavailable. A
    /// customer advance refund (<see cref="Direction.OutgoingRefund"/>) is measured by
    /// <see cref="FinanceCustomerRefundCashUseGuard.MeasureAsync"/> through <paramref name="refund"/>: none, no cash-use
    /// owner or a measure that is not Known refuses it as unavailable (<see cref="RefundShippedPrepaymentUnavailableCode"/>, 503).
    /// </summary>
    internal static async Task<(CommandOutcome Outcome, ValidationIssue Issue)?> RefusalAsync(FinanceDbContext database,
        Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId, string amountText, Direction direction,
        string field, Guid? exceptSourceId, CancellationToken cancellationToken, RefundMeasure? refund = null)
    {
        if (!FinanceExactDecimalText.TryParsePositive(amountText, out var amount))
            return (CommandOutcome.ValidationFailed, new ValidationIssue(field, UnavailableCode));
        if (direction == Direction.OutgoingRefund)
        {
            var (read, view) = await AccountViewAsync(database, companyId, partyId, companyAccountId, currencyId, cancellationToken);
            if (view is null) return (read, new ValidationIssue(field, UnavailableCode));
            if (view.Currencies.Count(row => row.CurrencyId == currencyId) > 1)
                return (CommandOutcome.ValidationFailed, new ValidationIssue(field, UnavailableCode));
            return await RefundRefusalAsync(database, refund, companyId, partyId, companyAccountId, currencyId, amount, field,
                exceptSourceId, cancellationToken);
        }

        var (outcome, room) = await RoomAsync(database, companyId, partyId, companyAccountId, currencyId, direction, exceptSourceId,
            cancellationToken);
        if (room is not { } usable) return (outcome, new ValidationIssue(field, UnavailableCode));
        if (usable.IsZero) return (CommandOutcome.ValidationFailed, new ValidationIssue(field, NoOpenBalanceCode));
        return amount.CompareTo(usable) > 0
            ? (CommandOutcome.ValidationFailed, new ValidationIssue(field, ExceedsCode))
            : null;
    }

    /// <summary>
    /// What new money in <paramref name="direction"/> may still use: the open items less what is already taken against them,
    /// never below zero, under the account lock. The one measure of a passive account and of a supplier's new advance
    /// (<see cref="FinanceSupplierRefundDebt"/>). A null room carries why it could not be measured. Without
    /// <paramref name="countApproved"/> payments approved and not yet recorded are left out (a record that measures itself: two
    /// approved payments would otherwise stop each other for good). A customer refund has its own measure
    /// (<see cref="RefundRefusalAsync"/>) and no room here.
    /// </summary>
    internal static async Task<(CommandOutcome Outcome, FinanceExactDecimalText? Room)> RoomAsync(FinanceDbContext database,
        Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId, Direction direction, Guid? exceptSourceId,
        CancellationToken cancellationToken, bool countApproved = true)
    {
        if (direction == Direction.OutgoingRefund) throw new ArgumentOutOfRangeException(nameof(direction));
        var (outcome, view) = await AccountViewAsync(database, companyId, partyId, companyAccountId, currencyId, cancellationToken);
        if (view is null) return (outcome, null);
        if (OpenItems(view, currencyId, direction) is not { } open) return (CommandOutcome.ValidationFailed, null);
        var used = direction == Direction.Incoming
            ? await IncomingUsedAsync(database, companyId, partyId, companyAccountId, currencyId, exceptSourceId,
                cancellationToken)
            : await OutgoingUsedAsync(database, companyId, partyId, companyAccountId, currencyId, exceptSourceId,
                countApproved, cancellationToken);
        if (used is not { } taken) return (CommandOutcome.ValidationFailed, null);
        return (CommandOutcome.Succeeded, open.CompareTo(taken) <= 0 ? Zero() : open.Subtract(taken));
    }

    /// <summary>
    /// The account's summary under its lock. A lock not granted or a failed read may pass on a retry: unavailable (503). A balance
    /// the ledger cannot give (an unreadable stored amount, an account over the fact bound) will not: refused with the same reason
    /// code, so the screen can say why (422). Neither is ever guessed.
    /// </summary>
    private static async Task<(CommandOutcome Outcome, PartyBalanceView? View)> AccountViewAsync(FinanceDbContext database,
        Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId, CancellationToken cancellationToken)
    {
        if (!await LockAsync(database, companyId, companyAccountId, currencyId, cancellationToken))
            return (CommandOutcome.Unavailable, null);
        PartyBalanceResult summary;
        try
        {
            summary = await PartyLedgerService.SummarizeForGateAsync(database, companyId, partyId, companyAccountId,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (CommandOutcome.Unavailable, null);
        }

        return summary is { Outcome: PartyBalanceOutcome.Found, Balance: { } view } && view.CompanyId == companyId
            && view.PartyId == partyId && view.CompanyAccountId == companyAccountId
                ? (CommandOutcome.Succeeded, view)
                : (CommandOutcome.ValidationFailed, null);
    }

    /// <summary>
    /// A passive customer's advance refund against the opening lane's ONE measure (S10 / FNS-D270, proje 23 Aralık 2026:
    /// <see cref="FinanceCustomerRefundCashUseGuard.MeasureAsync"/>, the same function the active refund gate calls; Finance
    /// keeps no second formula). Lock order as the active gate's caller (<see cref="ManualBankPaymentService"/>): the payment's
    /// own lock and then the customer-account lock (<see cref="IFinanceCustomerCashUsePortV1.LockResource"/>) are taken by the
    /// command before it gets here; the account lock is taken again here (re-entrant, no cost) so the measure never runs
    /// outside it. Not Known (or no owner, no lock) → 503 <see cref="RefundShippedPrepaymentUnavailableCode"/>; above
    /// <see cref="FinanceCustomerRefundCashUseGuard.Measure.Refundable"/> by even 0.01 → the measure's own refusal (409,
    /// <see cref="FinanceCustomerRefundCashUseGuard.ExceedsCode"/>), exactly what the active gate answers for the same amount.
    /// The payment being checked never reserves against itself (<paramref name="exceptPaymentId"/>).
    /// </summary>
    private static async Task<(CommandOutcome Outcome, ValidationIssue Issue)?> RefundRefusalAsync(FinanceDbContext database,
        RefundMeasure? refund, Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
        FinanceExactDecimalText amount, string field, Guid? exceptPaymentId, CancellationToken cancellationToken)
    {
        var unavailable = (CommandOutcome.Unavailable, new ValidationIssue(field, RefundShippedPrepaymentUnavailableCode));
        if (refund is not { CashUses: { } port }) return unavailable;
        if (!await FinanceCustomerRefundCashUseGuard.LockAsync(database, port, companyId, companyAccountId,
                (int)ManualBankPaymentPurpose.CustomerAdvanceRefund, cancellationToken))
            return unavailable;
        var measure = await FinanceCustomerRefundCashUseGuard.MeasureAsync(database, refund.CompanyContext, port, companyId,
            partyId, companyAccountId, currencyId, refund.AsOf, cancellationToken, exceptPaymentId);
        if (measure.Status != FinanceCustomerRefundCashUseGuard.MeasureStatus.Known || measure.Refundable is not { } refundable)
            return unavailable;
        return amount.CompareTo(refundable) > 0
            ? (CommandOutcome.VersionConflict, new ValidationIssue(field, FinanceCustomerRefundCashUseGuard.ExceedsCode))
            : null;
    }

    /// <summary>
    /// Soru 9: incoming money on a passive account is never refused. The same measure as <see cref="RefusalAsync"/> (lock
    /// first, the Cari ekstre's open receivable items less what is already taken) only says whether the amount passes what
    /// the party owes: then the warning <see cref="IncomingExcessCode"/>, else null. A balance that cannot be read or locked
    /// does not stop the money either: the answer then warns <see cref="UnavailableCode"/> (the excess is unknown, nothing
    /// is guessed).
    /// </summary>
    internal static async Task<ValidationIssue?> IncomingWarningAsync(FinanceDbContext database, Guid companyId, Guid partyId,
        Guid companyAccountId, Guid currencyId, string amountText, string field, Guid? exceptSourceId,
        CancellationToken cancellationToken) =>
        await RefusalAsync(database, companyId, partyId, companyAccountId, currencyId, amountText, Direction.Incoming, field,
                exceptSourceId, cancellationToken) switch
        {
            { Issue.Code: ExceedsCode or NoOpenBalanceCode } => new ValidationIssue(field, IncomingExcessCode),
            { Issue.Code: UnavailableCode } => new ValidationIssue(field, UnavailableCode),
            _ => null,
        };

    /// <summary>
    /// The open items on the side <paramref name="direction"/> uses, from the same summary the Cari ekstre shows: what the
    /// party still owes on open receivable items (incoming), what the company still owes it on open payable items
    /// (outgoing). Zero when the currency has no row; null when an amount is not disclosed or readable. (A refund's base is
    /// not an item: it is the party's unallocated receipts.)
    /// </summary>
    internal static FinanceExactDecimalText? OpenItems(PartyBalanceView view, Guid currencyId, Direction direction)
    {
        var rows = view.Currencies.Where(row => row.CurrencyId == currencyId).ToList();
        if (rows.Count == 0) return Zero();
        if (rows.Count > 1) return null;
        var side = direction == Direction.Incoming ? rows[0].OpenReceivable : rows[0].OpenPayable;
        return side is { Disclosure: AmountDisclosure.Visible, Money: { } money } && money.CurrencyId == currencyId
            && FinanceExactDecimalText.TryParseNonNegative(money.Amount, out var value)
                ? value
                : null;
    }

    /// <summary>
    /// Both account locks of a command that touches two accounts (an endorsement: the customer and the supplier), taken in
    /// one fixed order (the account ids' order) before either balance is read, so two crossing commands never wait on each
    /// other. The gate's own lock is re-entrant for the same transaction.
    /// </summary>
    internal static async Task<bool> LockPairAsync(FinanceDbContext database, Guid companyId, Guid firstAccountId,
        Guid secondAccountId, Guid currencyId, CancellationToken cancellationToken)
    {
        var (low, high) = firstAccountId.CompareTo(secondAccountId) <= 0
            ? (firstAccountId, secondAccountId)
            : (secondAccountId, firstAccountId);
        return await LockAsync(database, companyId, low, currencyId, cancellationToken)
            && (low == high || await LockAsync(database, companyId, high, currencyId, cancellationToken));
    }

    /// <summary>
    /// The account lock alone, for a command's transaction to take FIRST — right after it reads its own row and before it
    /// reads any range — so two commands of the same account queue on the lock instead of deadlocking on the ranges they
    /// read before it (the loser then gets the gate's clear refusal, not a 1205). Re-entrant; a no-op outside a relational
    /// transaction.
    /// </summary>
    internal static Task<bool> LockAccountAsync(FinanceDbContext database, Guid companyId, Guid companyAccountId,
        Guid currencyId, CancellationToken cancellationToken) =>
        LockAsync(database, companyId, companyAccountId, currencyId, cancellationToken);

    private static async Task<bool> LockAsync(FinanceDbContext database, Guid companyId, Guid companyAccountId,
        Guid currencyId, CancellationToken cancellationToken)
    {
        if (!database.Database.IsRelational() || database.Database.CurrentTransaction is not { } transaction) return true;
        var connection = database.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = LockStatement;
        command.CommandTimeout = LockTimeoutMilliseconds / 1000 + 5;
        var resource = command.CreateParameter();
        resource.ParameterName = "@resource";
        resource.DbType = DbType.String;
        resource.Value = $"finance.passive-party:{companyId:N}:{companyAccountId:N}:{currencyId:N}";
        command.Parameters.Add(resource);
        var timeout = command.CreateParameter();
        timeout.ParameterName = "@timeout";
        timeout.DbType = DbType.Int32;
        timeout.Value = LockTimeoutMilliseconds;
        command.Parameters.Add(timeout);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is int code && code >= 0;
    }

    /// <summary>
    /// Incoming money already taken against the open receivable items but not yet allocated to them: recorded receipts and
    /// collections (their unallocated part; a reversed or rejected one has none) and endorsements of this customer's
    /// instruments (their unallocated part), both where a balance transfer put them now, and instruments still
    /// in the portfolio or at the bank (the whole face value;
    /// <paramref name="exceptSourceId"/> never counts against itself).
    /// </summary>
    private static async Task<FinanceExactDecimalText?> IncomingUsedAsync(FinanceDbContext database, Guid companyId, Guid partyId,
        Guid companyAccountId, Guid currencyId, Guid? exceptSourceId, CancellationToken cancellationToken)
    {
        if (await UnallocatedCreditAsync(database, companyId, partyId, companyAccountId, currencyId, includeEndorsements: true,
                cancellationToken) is not { } receipts)
            return null;
        var inPortfolio = (int)CustomerInstrumentStatus.InPortfolio;
        var atBank = (int)CustomerInstrumentStatus.AtBankForCollection;
        var waiting = await database.CustomerInstruments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.PartyId == partyId && row.CompanyAccountId == companyAccountId
                && row.CurrencyId == currencyId
                && (row.Status == inPortfolio || row.Status == atBank)
                && (exceptSourceId == null || row.Id != exceptSourceId))
            .Select(row => row.AmountText)
            .ToListAsync(cancellationToken);
        return Sum(waiting) is { } rest ? receipts.Add(rest) : null;
    }

    /// <summary>
    /// Outgoing money already given against the open payable items but not allocated to them: recorded supplier payments
    /// (their unallocated part), approved payments not yet recorded (except <paramref name="exceptSourceId"/>), instruments
    /// given and not returned or cancelled, and customer instruments endorsed to this account. A customer advance refund
    /// pays no payable item and is not counted here.
    /// </summary>
    private static async Task<FinanceExactDecimalText?> OutgoingUsedAsync(FinanceDbContext database, Guid companyId, Guid partyId,
        Guid companyAccountId, Guid currencyId, Guid? exceptSourceId, bool countApproved, CancellationToken cancellationToken)
    {
        if (await FinanceSupplierReturnPaymentCap.RecordedUnsettledAsync(database, companyId, partyId, companyAccountId, currencyId,
                exceptSourceId, cancellationToken) is not { } recorded)
            return null;
        var refund = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund;
        var approved = await database.ManualBankPayments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.PartyId == partyId && row.CompanyAccountId == companyAccountId
                && row.CurrencyId == currencyId
                && countApproved && row.Status == ManualBankPaymentStatuses.Approved && (row.Purpose == null || row.Purpose != refund)
                && (exceptSourceId == null || row.Id != exceptSourceId))
            .Select(row => row.AmountText)
            .ToListAsync(cancellationToken);
        var issued = (int)GivenInstrumentStatus.Issued;
        var paid = (int)GivenInstrumentStatus.Paid;
        var given = await database.GivenInstruments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.PartyId == partyId && row.CompanyAccountId == companyAccountId
                && row.CurrencyId == currencyId
                && (row.Status == issued || row.Status == paid))
            .Select(row => row.AmountText)
            .ToListAsync(cancellationToken);
        var endorsed = (int)CustomerInstrumentStatus.Endorsed;
        var settled = (int)CustomerInstrumentStatus.EndorsementSettled;
        var endorsedHere = await database.CustomerInstruments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.EndorseeCompanyAccountId == companyAccountId && row.CurrencyId == currencyId
                && (row.Status == endorsed || row.Status == settled))
            .Select(row => row.AmountText)
            .ToListAsync(cancellationToken);
        return Sum(approved.Concat(given).Concat(endorsedHere)) is { } rest ? recorded.Add(rest) : null;
    }

    /// <summary>
    /// The account's unallocated receipt credit in <paramref name="currencyId"/>, read the same way the sales risk port reads
    /// it (<see cref="FinanceSalesPartyRiskReadPortV1.UnallocatedReceiptCreditAsync"/>): balance transfers (KLN-D38) move it
    /// to the account that holds it now, an approved reversal or a rejected cash receipt leaves none.
    /// </summary>
    private static async Task<FinanceExactDecimalText?> UnallocatedCreditAsync(FinanceDbContext database, Guid companyId,
        Guid partyId, Guid companyAccountId, Guid currencyId, bool includeEndorsements, CancellationToken cancellationToken)
    {
        var sums = await FinanceSalesPartyRiskReadPortV1.UnallocatedReceiptCreditAsync(database, companyId, partyId,
            companyAccountId, includeEndorsements, cancellationToken);
        return sums is null ? null : sums.TryGetValue(currencyId, out var credit) ? credit : Zero();
    }

    private static FinanceExactDecimalText? Sum(IEnumerable<string> texts)
    {
        var total = Zero();
        foreach (var text in texts)
        {
            if (!FinanceExactDecimalText.TryParseNonNegative(text, out var value)) return null;
            total = total.Add(value);
        }
        return total;
    }

    private static FinanceExactDecimalText Zero()
    {
        FinanceExactDecimalText.TryParseNonNegative("0", out var zero);
        return zero;
    }
}
