using System.Data;
using System.Data.Common;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// AG-080 / R6: the cap a payment allocation must respect on a purchase invoice's payable installment while returned goods
/// await their return invoice. The cap is the invoice's outstanding payable less the pending return value Purchasing reports,
/// never below zero; the allocation may close at most that much on the invoice. Only a purchase invoice installment is
/// capped, and only when the host composed <see cref="IFinanceSupplierReturnPendingPortV1"/>.
/// </summary>
internal static class FinanceSupplierReturnPaymentCap
{
    internal const string ExceedsCode = "finance_payment_exceeds_supplier_return_cap";
    internal const string UnavailableCode = "finance_supplier_return_pending_unavailable";

    /// <summary>
    /// P1 (Q-06 item 4; kural evening: "two concurrent payments may not exceed what remains after the pending
    /// return"): the account lock taken right before the cap is read in a relational transaction, so two payments, card spends
    /// or offsets of the same supplier account and currency are measured one after the other. Released with the transaction.
    /// </summary>
    private const string LockStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', "
        + "@LockTimeout = @timeout; "
        + "SELECT @result;";

    private const int LockTimeoutMilliseconds = 15000;

    /// <summary>
    /// Takes the supplier account lock in the caller's open relational transaction. False when it is not granted (the caller
    /// refuses as unavailable and writes nothing). Only the synthetic in-memory store has nothing to serialize and answers
    /// true; a relational store without an open transaction answers false: a lock held by no transaction
    /// would end at once and serialize nothing, so the caller refuses rather than measuring unlocked.
    /// </summary>
    internal static async Task<bool> LockAccountAsync(FinanceDbContext database, Guid companyId, Guid companyAccountId,
        Guid currencyId, CancellationToken cancellationToken)
    {
        if (!database.Database.IsRelational()) return true;
        if (database.Database.CurrentTransaction is not { } transaction) return false;
        var connection = database.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = LockStatement;
        command.CommandTimeout = LockTimeoutMilliseconds / 1000 + 5;
        var resource = command.CreateParameter();
        resource.ParameterName = "@resource";
        resource.DbType = DbType.String;
        resource.Value = $"finance.supplier-return-cap:{companyId:N}:{companyAccountId:N}:{currencyId:N}";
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
    /// P1 (Q-06 item 4): the part of the account's RECORDED supplier payments (same party, account and currency) not yet settled
    /// against an invoice — the payment's unallocated amount (its whole amount before any allocation). A reversed payment has
    /// none (its reversal barrier sets it to zero); an allocated part is already in the invoice's outstanding and is not
    /// counted twice; a customer advance refund pays no supplier invoice. Approved but unrecorded payments are not counted.
    /// FNS-D262 (FNS-D263): the part of an
    /// advance its supplier has paid back — its recorded, unreversed, unrejected marked refunds, from
    /// <see cref="FinanceAdvanceRefundsV1.OpenAdvancesAsync"/> — no longer uses the payable. A draft or a refund waiting for
    /// approval does not count, nor does unmarked money. One place for the AG-080 account limit and the passive supplier gate.
    /// </summary>
    internal static async Task<FinanceExactDecimalText?> RecordedUnsettledAsync(FinanceDbContext database, Guid companyId, Guid partyId,
        Guid companyAccountId, Guid currencyId, Guid? exceptPaymentId, CancellationToken cancellationToken)
    {
        var refund = (int)ManualBankPaymentPurpose.CustomerAdvanceRefund;
        var rows = await database.ManualBankPayments.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.PartyId == partyId && x.CompanyAccountId == companyAccountId
                && x.CurrencyId == currencyId && x.Status == ManualBankPaymentStatuses.Recorded && (x.Purpose == null || x.Purpose != refund)
                && (exceptPaymentId == null || x.Id != exceptPaymentId))
            .Select(x => new
            {
                x.Id,
                x.AmountText,
                Unallocated = database.PaymentAllocationStates.Where(state => state.CompanyId == companyId && state.PaymentId == x.Id)
                    .Select(state => state.UnallocatedAmountText).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0) return Zero();
        if (await FinanceAdvanceRefundsV1.OpenAdvancesAsync(database, companyId, companyAccountId, currencyId, cancellationToken)
            is not { } advances)
            return null;
        var paidBack = advances.ToDictionary(x => x.PaymentId, x => x.Refunded);
        var total = Zero();
        foreach (var row in rows)
        {
            if (!FinanceExactDecimalText.TryParseNonNegative(row.Unallocated ?? row.AmountText, out var open)) return null;
            if (paidBack.TryGetValue(row.Id, out var back))
                open = open.CompareTo(back) <= 0 ? Zero() : open.Subtract(back);
            total = total.Add(open);
        }
        return total;
    }

    /// <summary>Throws <see cref="FinanceAllocationPolicyException"/> when <paramref name="itemAmount"/> would overpay.</summary>
    internal static async Task RequireAsync(FinanceDbContext database, IFinanceSupplierReturnPendingPortV1? port,
        Guid companyId, FinanceOpenItemRow item, string itemAmount, CancellationToken cancellationToken, bool accountWide = false)
    {
        if (port is null || item.SourceKind != FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment
            || item.Direction != FinanceOpenItemDirectionCodes.Payable)
            return;
        // P1: cash, bank, card and offset share ONE limit — every path takes the same
        // supplier account lock before it reads, so any mix of them is measured in turn.
        if (accountWide && !await LockAccountAsync(database, companyId, item.CompanyAccountId, item.CurrencyId, cancellationToken))
            throw new FinanceAllocationPolicyException("openItemId", UnavailableCode);
        var invoiceId = item.SourceId;
        FinanceSupplierReturnPendingResultV1 answer;
        try
        {
            answer = await port.ReadAsync(companyId, [invoiceId], cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new FinanceAllocationPolicyException("openItemId", UnavailableCode);
        }
        var pending = answer.Available ? answer.Invoices.Where(x => x.InvoiceId == invoiceId).ToArray() : [];
        if (pending.Length != 1 || pending[0].CurrencyId != item.CurrencyId
            || !FinanceExactDecimalText.TryParseNonNegative(pending[0].PendingPayable, out var pendingValue))
            throw new FinanceAllocationPolicyException("openItemId", UnavailableCode);
        // AG-080 bridge read order: the pending answer (producer, then Finance's acceptances) first, the payable LAST — an
        // acceptance landing in between lowers what is read here and is still pending above, so it can only hold back more.
        // The installment itself is read again too and the lower of the stored and the caller's value counts.
        var rows = await database.OpenItems.AsNoTracking()
            .Where(x => x.SourceKind == item.SourceKind && x.SourceId == invoiceId)
            .Select(x => new { x.Id, x.OutstandingAmountText }).ToListAsync(cancellationToken);
        var outstanding = rows.Where(x => x.Id != item.Id).Select(x => x.OutstandingAmountText).ToList();
        outstanding.Add(Lower(item.OutstandingAmountText, rows.Where(x => x.Id == item.Id).Select(x => x.OutstandingAmountText).FirstOrDefault()));
        if (Cap(outstanding, pendingValue) is not { } cap || !FinanceExactDecimalText.TryParsePositive(itemAmount, out var amount))
            throw new FinanceAllocationPolicyException("openItemId", UnavailableCode);
        if (amount.CompareTo(cap) > 0)
            throw new FinanceAllocationPolicyException("amount", ExceedsCode);
        // P1 (Q-06 item 4): a card spend or an offset is new use of the supplier's payable; the account's recorded payments
        // that are not yet settled against an invoice already use it. (An allocation settles one of those payments and is not
        // measured again here.)
        // The account rule runs whenever the ACCOUNT has a pending return (AccountRefusalAsync answers null otherwise), not
        // only when this invoice has one.
        if (!accountWide) return;
        if (await AccountRefusalAsync(database, port, companyId, item.PartyId, item.CompanyAccountId, item.CurrencyId, itemAmount,
                cancellationToken) is { } refusal)
            throw new FinanceAllocationPolicyException(refusal.Issue.Field == "money.amount" ? "amount" : refusal.Issue.Field,
                refusal.Issue.Code);
    }

    /// <summary>
    /// AG-080 / Q-06: the account-level check of a payment that names a supplier account but no
    /// invoice (a manual payment at approval and right before its record). Usable payable =
    /// Σ over the account's open purchase invoices in the payment's currency of max(0, outstanding − pending return). With no
    /// pending return the earlier behaviour holds (null); otherwise a payment above the usable payable is refused — the part
    /// above it would pay goods already returned. Other suppliers, accounts and currencies are never read.
    /// </summary>
    internal static async Task<(CommandOutcome Outcome, ValidationIssue Issue)?> AccountRefusalAsync(FinanceDbContext database,
        IFinanceSupplierReturnPendingPortV1? port, Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
        string amountText, CancellationToken cancellationToken, Guid? paymentId = null)
    {
        if (port is null) return null;
        var items = await database.OpenItems.AsNoTracking()
            .Where(x => x.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment
                && x.Direction == FinanceOpenItemDirectionCodes.Payable && x.PartyId == partyId
                && x.CompanyAccountId == companyAccountId && x.CurrencyId == currencyId
                && x.Status == FinanceOpenItemStatuses.Open)
            .Select(x => new { x.SourceId, x.OutstandingAmountText }).ToListAsync(cancellationToken);
        if (items.Count == 0) return null;
        var invoices = items.Select(x => x.SourceId).Distinct().ToArray();
        FinanceSupplierReturnPendingResultV1 answer;
        try
        {
            answer = await port.ReadAsync(companyId, invoices, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (CommandOutcome.Unavailable, new ValidationIssue("money.amount", UnavailableCode));
        }
        if (!answer.Available)
            return (CommandOutcome.Unavailable, new ValidationIssue("money.amount", UnavailableCode));
        // AG-080 bridge read order: the payable is read again AFTER the pending answer, so an acceptance between the two
        // reads lowers the payable while it still counts as pending (too much held back, never too little).
        items = await database.OpenItems.AsNoTracking()
            .Where(x => x.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment
                && x.Direction == FinanceOpenItemDirectionCodes.Payable && x.PartyId == partyId
                && x.CompanyAccountId == companyAccountId && x.CurrencyId == currencyId
                && x.Status == FinanceOpenItemStatuses.Open && invoices.Contains(x.SourceId))
            .Select(x => new { x.SourceId, x.OutstandingAmountText }).ToListAsync(cancellationToken);
        FinanceExactDecimalText.TryParseNonNegative("0", out var usable);
        FinanceExactDecimalText.TryParseNonNegative("0", out var pendingInUse);
        foreach (var invoice in invoices)
        {
            var pending = answer.Invoices.Where(x => x.InvoiceId == invoice).ToArray();
            if (pending.Length != 1 || pending[0].CurrencyId != currencyId
                || !FinanceExactDecimalText.TryParseNonNegative(pending[0].PendingPayable, out var pendingValue))
                return (CommandOutcome.Unavailable, new ValidationIssue("money.amount", UnavailableCode));
            var outstanding = items.Where(x => x.SourceId == invoice).Select(x => x.OutstandingAmountText).ToArray();
            if (Cap(outstanding, pendingValue) is not { } cap || Cap(outstanding, Zero()) is not { } total)
                return (CommandOutcome.Unavailable, new ValidationIssue("money.amount", UnavailableCode));
            usable = usable.Add(cap);
            pendingInUse = pendingInUse.Add(total.Subtract(cap));
        }
        if (pendingInUse.IsZero) return null;
        // The account's opening payable invoices (carried over, no Purchasing record) are never asked of the producer — one
        // unknown id would fail its whole part — but they are payable all the same: added with nothing pending, read last too.
        var opening = await database.OpenItems.AsNoTracking()
            .Where(x => x.SourceKind == FinanceOpenItemSourceKinds.OpeningPayableInvoice
                && x.Direction == FinanceOpenItemDirectionCodes.Payable && x.PartyId == partyId
                && x.CompanyAccountId == companyAccountId && x.CurrencyId == currencyId
                && x.Status == FinanceOpenItemStatuses.Open)
            .Select(x => x.OutstandingAmountText).ToListAsync(cancellationToken);
        if (Cap(opening, Zero()) is not { } openingPayable)
            return (CommandOutcome.Unavailable, new ValidationIssue("money.amount", UnavailableCode));
        usable = usable.Add(openingPayable);
        if (!FinanceExactDecimalText.TryParsePositive(amountText, out var amount))
            return (CommandOutcome.ValidationFailed, new ValidationIssue("money.amount", UnavailableCode));
        // P1 (Q-06 item 4): recorded supplier payments not yet settled against an invoice already use the payable.
        if (await RecordedUnsettledAsync(database, companyId, partyId, companyAccountId, currencyId, paymentId, cancellationToken) is not { } used)
            return (CommandOutcome.Unavailable, new ValidationIssue("money.amount", UnavailableCode));
        usable = usable.CompareTo(used) <= 0 ? Zero() : usable.Subtract(used);
        return amount.CompareTo(usable) > 0
            ? (CommandOutcome.ValidationFailed, new ValidationIssue("money.amount", ExceedsCode))
            : null;
    }

    /// <summary>The invoice's outstanding payable less the pending return value, never below zero; null when unreadable.</summary>
    internal static FinanceExactDecimalText? Cap(IEnumerable<string> outstandingTexts, FinanceExactDecimalText pending)
    {
        FinanceExactDecimalText.TryParseNonNegative("0", out var total);
        foreach (var text in outstandingTexts)
        {
            if (!FinanceExactDecimalText.TryParseNonNegative(text, out var value)) return null;
            total = total.Add(value);
        }
        return total.CompareTo(pending) <= 0 ? Zero() : total.Subtract(pending);
    }

    /// <summary>The lower of the caller's and the stored outstanding text; an unreadable one is kept, so Cap refuses it.</summary>
    private static string Lower(string callerText, string? storedText)
    {
        if (storedText is null) return callerText;
        if (!FinanceExactDecimalText.TryParseNonNegative(storedText, out var stored)) return storedText;
        if (!FinanceExactDecimalText.TryParseNonNegative(callerText, out var caller)) return callerText;
        return stored.CompareTo(caller) < 0 ? storedText : callerText;
    }

    private static FinanceExactDecimalText Zero()
    {
        FinanceExactDecimalText.TryParseNonNegative("0", out var zero);
        return zero;
    }
}
