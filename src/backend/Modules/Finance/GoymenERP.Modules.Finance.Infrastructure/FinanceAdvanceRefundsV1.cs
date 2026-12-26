using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D263: money a supplier pays back out of an advance. A receipt can be marked "avans iadesi" and names the advance
/// (a recorded supplier payment) it pays back; a receipt that is not marked is never recorded as a certain refund — only the
/// part that may overlap the account's open advances waits for review, and that part is used nowhere twice.
/// <list type="bullet">
/// <item><b>Marked:</b> the refund part is frozen on the receipt in its recording save (<c>AdvanceAmountText</c>) under the
/// account's lock: at most what the named advance still has. It lowers only that advance; the rest of the receipt, if any,
/// is unmarked money.</item>
/// <item><b>Customer receipt:</b> chosen on purpose, with the open advances shown and confirmed; it is never held and holds
/// nothing back.</item>
/// <item><b>Unmarked:</b> of the account's unmarked, unallocated receipts together, the lower of that total and the open
/// advances is under review. Advance 200,000.00 and receipt 300,000.00: 200,000.00 waits, 100,000.00 is free.</item>
/// </list>
/// Amounts are derived from the rows each time: a reversed or rejected receipt gives its advance back by itself. Every
/// caller that writes from an answer holds <see cref="FinancePassivePartyGate.LockAccountAsync"/> of the account first.
/// </summary>
internal static class FinanceAdvanceRefundsV1
{
    /// <summary>An advance with what is left of it after its marked refunds, in the order refunds are spread.</summary>
    internal sealed record OpenAdvance(Guid PaymentId, FinanceExactDecimalText Left, FinanceExactDecimalText Refunded);

    /// <summary>
    /// The account's advances in one currency: recorded, unreversed supplier payments that are not an invoice payment (or are
    /// linked to a purchase order) and were not transferred; order-linked ones first, in link order. Null when an amount is
    /// unreadable.
    /// </summary>
    internal static async Task<IReadOnlyList<OpenAdvance>?> OpenAdvancesAsync(FinanceDbContext database, Guid companyId,
        Guid companyAccountId, Guid currencyId, CancellationToken cancellationToken)
    {
        var recorded = ManualBankPaymentStatuses.Recorded;
        var supplier = (int)ManualBankPaymentPurpose.SupplierPayment;
        const int paymentAssignment = FinanceBalanceAssignmentKinds.Payment;
        var rows = await database.ManualBankPayments.AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.CompanyAccountId == companyAccountId && p.CurrencyId == currencyId
                && p.Status == recorded
                && !database.OutgoingMoneyEventReversals.Any(r => r.CompanyId == companyId && r.PaymentId == p.Id)
                && !database.PartyBalanceAssignments.Any(a => a.CompanyId == companyId && a.Kind == paymentAssignment
                    && a.SourceId == p.Id))
            .Select(p => new
            {
                p.Id, p.AmountText, p.RecordedAtUtc,
                Advance = p.Purpose == supplier && p.LinkedDocumentId == null,
                LinkedAtUtc = database.SupplierAdvanceLinks.Where(l => l.CompanyId == companyId && l.PaymentId == p.Id)
                    .Select(l => (DateTimeOffset?)l.LinkedAtUtc).FirstOrDefault(),
                Unallocated = database.PaymentAllocationStates.Where(s => s.CompanyId == companyId && s.PaymentId == p.Id)
                    .Select(s => s.UnallocatedAmountText).FirstOrDefault(),
            })
            .Where(p => p.Advance || p.LinkedAtUtc != null)
            // Id order as the store sorts it, the same tie-break proposal generation uses.
            .OrderBy(p => p.LinkedAtUtc == null ? 1 : 0).ThenBy(p => p.LinkedAtUtc).ThenBy(p => p.RecordedAtUtc).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0) return [];
        if (await MarkedAsync(database, companyId, rows.Select(p => p.Id).ToArray(), cancellationToken) is not { } marked)
            return null;
        var advances = new List<OpenAdvance>();
        foreach (var row in rows)
        {
            if (!FinanceExactDecimalText.TryParseNonNegative(row.Unallocated ?? row.AmountText, out var unallocated)) return null;
            var refunded = marked.TryGetValue(row.Id, out var part) ? part : Zero();
            advances.Add(new OpenAdvance(row.Id, Less(unallocated, refunded), refunded));
        }
        return advances;
    }

    /// <summary>The marked refunds of each payment: recorded receipts naming it that are neither reversed nor rejected.</summary>
    private static async Task<IReadOnlyDictionary<Guid, FinanceExactDecimalText>?> MarkedAsync(FinanceDbContext database,
        Guid companyId, Guid[] paymentIds, CancellationToken cancellationToken)
    {
        var rows = await ActiveRefunds(database, companyId)
            .Where(x => paymentIds.Contains(x.RefundsAdvanceId!.Value))
            .Select(x => new { PaymentId = x.RefundsAdvanceId!.Value, x.AdvanceAmountText }).ToListAsync(cancellationToken);
        var totals = new Dictionary<Guid, FinanceExactDecimalText>();
        foreach (var row in rows)
        {
            if (!FinanceExactDecimalText.TryParseNonNegative(row.AdvanceAmountText ?? string.Empty, out var part)) return null;
            totals[row.PaymentId] = totals.TryGetValue(row.PaymentId, out var before) ? before.Add(part) : part;
        }
        return totals;
    }

    private static IQueryable<ReceiptDraftRow> ActiveRefunds(FinanceDbContext database, Guid companyId)
    {
        var refund = (int)ManualReceiptPurposeV1.SupplierAdvanceRefund;
        var approved = ReversalProposalStatuses.Approved;
        return database.ReceiptDrafts.AsNoTracking().Where(x => x.CompanyId == companyId && x.Purpose == refund
            && x.RefundsAdvanceId != null && x.Stage == ReceiptStages.Recorded
            && !database.ReversalProposals.Any(r => r.CompanyId == companyId && r.Status == approved && r.OriginalSourceId == x.Id)
            && !database.ReceiptRejections.Any(r => r.CompanyId == companyId && r.OriginalSourceId == x.Id));
    }

    /// <summary>Whether a marked refund of the payment is still in force: the payment is not reversed before it.</summary>
    internal static Task<bool> HasActiveRefundAsync(FinanceDbContext database, Guid companyId, Guid paymentId,
        CancellationToken cancellationToken) =>
        ActiveRefunds(database, companyId).AnyAsync(x => x.RefundsAdvanceId == paymentId, cancellationToken);

    /// <summary>
    /// The account's unmarked, unallocated incoming money: recorded receipts and cheque / note collections, without reversed
    /// and rejected ones and without the refund part of a marked receipt. <c>Receipts</c> is the manual receipts' share of
    /// <c>Total</c> (a collection has no purpose to choose, so its allocation is never held for review). Null: unreadable.
    /// </summary>
    internal static async Task<(FinanceExactDecimalText Total, FinanceExactDecimalText Receipts)?> UnmarkedAsync(
        FinanceDbContext database, Guid companyId, Guid companyAccountId, Guid currencyId, CancellationToken cancellationToken)
    {
        var receipt = MoneyEventKinds.ManualBankReceiptRecorded;
        var collected = MoneyEventKinds.CustomerInstrumentCollected;
        var approved = ReversalProposalStatuses.Approved;
        var rows = await database.MoneyEvents.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.CompanyAccountId == companyAccountId && x.CurrencyId == currencyId
                && (x.Kind == receipt || x.Kind == collected)
                && !database.ReversalProposals.Any(r => r.CompanyId == companyId && r.Status == approved
                    && r.OriginalSourceId == x.SourceId)
                && !database.ReceiptRejections.Any(r => r.CompanyId == companyId && r.OriginalSourceId == x.SourceId))
            .Select(x => new
            {
                x.Kind,
                Unallocated = database.SourceAllocationStates.Where(s => s.CompanyId == companyId && s.SourceId == x.SourceId)
                    .Select(s => s.UnallocatedAmountText).FirstOrDefault() ?? x.AmountText,
                Source = database.ReceiptDrafts.Where(s => s.CompanyId == companyId && s.Id == x.SourceId)
                    .Select(s => new { s.Purpose, s.AdvanceAmountText }).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var total = Zero();
        var receipts = Zero();
        foreach (var row in rows)
        {
            if (Unmarked(row.Source?.Purpose, row.Source?.AdvanceAmountText, row.Unallocated) is not { } part) return null;
            total = total.Add(part);
            if (row.Kind == receipt) receipts = receipts.Add(part);
        }
        return (total, receipts);
    }

    /// <summary>The part of a receipt's unallocated amount nobody has said is a refund; null when an amount is unreadable.</summary>
    internal static FinanceExactDecimalText? Unmarked(int? purpose, string? refundPart, string unallocatedText)
    {
        if (!FinanceExactDecimalText.TryParseNonNegative(unallocatedText, out var unallocated)) return null;
        if (purpose == (int)ManualReceiptPurposeV1.CustomerReceipt) return Zero();
        if (!IsMarkedRefund(purpose)) return unallocated;
        return FinanceExactDecimalText.TryParseNonNegative(refundPart ?? string.Empty, out var part) ? Less(unallocated, part) : null;
    }

    /// <summary>The part of the money that is a marked refund: it never counts as the customer's own payment.</summary>
    internal static FinanceExactDecimalText? RefundPart(int? purpose, string? refundPart)
    {
        if (!IsMarkedRefund(purpose)) return Zero();
        return FinanceExactDecimalText.TryParseNonNegative(refundPart ?? string.Empty, out var part) ? part : null;
    }

    /// <summary>Money a supplier paid back, marked by a person: an advance's refund, or (FNS-D312) a return's.</summary>
    internal static bool IsMarkedRefund(int? purpose) => purpose is (int)ManualReceiptPurposeV1.SupplierAdvanceRefund
        or (int)ManualReceiptPurposeV1.SupplierReturnRefund;

    /// <summary>Of <paramref name="unmarked"/> money, what may be a refund of <paramref name="advances"/> still open.</summary>
    internal static FinanceExactDecimalText UnderReview(FinanceExactDecimalText unmarked, FinanceExactDecimalText advances) =>
        unmarked.CompareTo(advances) <= 0 ? unmarked : advances;

    /// <summary>
    /// What one receipt can still give an invoice: its own unmarked part, and never so much that the account's unmarked
    /// receipts left would no longer cover the amount under review.
    /// </summary>
    internal static FinanceExactDecimalText Free(FinanceExactDecimalText own, FinanceExactDecimalText accountUnmarked,
        FinanceExactDecimalText advances)
    {
        var free = Less(accountUnmarked, UnderReview(accountUnmarked, advances));
        return own.CompareTo(free) <= 0 ? own : free;
    }

    /// <summary>A recorded receipt's own part under review now (zero when no advance is open); null when unreadable.</summary>
    internal static async Task<FinanceExactDecimalText?> ReviewOfAsync(FinanceDbContext database, ReceiptDraftRow source,
        string unallocatedText, CancellationToken cancellationToken)
    {
        if (await MeasureAsync(database, source, unallocatedText, cancellationToken) is not { } measured) return null;
        return Less(measured.Own, measured.Free);
    }

    /// <summary>Refuses (policy) an allocation of a receipt's money that is a marked refund or under review.</summary>
    internal static async Task RequireFreeAsync(FinanceDbContext database, ReceiptDraftRow source, string unallocatedText,
        string sourceAmount, CancellationToken cancellationToken)
    {
        if (!FinanceExactDecimalText.TryParsePositive(sourceAmount, out var amount)
            || await MeasureAsync(database, source, unallocatedText, cancellationToken) is not { } measured)
            throw new FinanceAllocationPolicyException("sourceId", ManualReceiptPurposeCodesV1.AmountUnreadable);
        if (amount.CompareTo(measured.Own) > 0)
            throw new FinanceAllocationPolicyException("amount", source.Purpose == (int)ManualReceiptPurposeV1.SupplierReturnRefund
                ? ManualReceiptPurposeCodesV1.IsReturnRefund : ManualReceiptPurposeCodesV1.IsAdvanceRefund);
        if (amount.CompareTo(measured.Free) > 0)
            throw new FinanceAllocationPolicyException("amount", ManualReceiptPurposeCodesV1.UnderReview);
    }

    private static async Task<(FinanceExactDecimalText Own, FinanceExactDecimalText Free)?> MeasureAsync(FinanceDbContext database,
        ReceiptDraftRow source, string unallocatedText, CancellationToken cancellationToken)
    {
        if (Unmarked(source.Purpose, source.AdvanceAmountText, unallocatedText) is not { } own
            || await OpenAdvancesAsync(database, source.CompanyId, source.CompanyAccountId, source.CurrencyId, cancellationToken)
                is not { } advances
            || await UnmarkedAsync(database, source.CompanyId, source.CompanyAccountId, source.CurrencyId, cancellationToken)
                is not { } unmarked)
            return null;
        return (own, Free(own, unmarked.Receipts, Left(advances)));
    }

    /// <summary>
    /// Whether an allocation of the receipt has to be measured under the account's lock: it is a marked refund, or its
    /// account has an advance in its currency. A collection's receipt source is not held.
    /// </summary>
    internal static async Task<bool> NeedsMeasureAsync(FinanceDbContext database, ReceiptDraftRow source,
        CancellationToken cancellationToken)
    {
        if (source.Purpose == (int)ManualReceiptPurposeV1.CustomerReceipt) return false;
        var receipt = MoneyEventKinds.ManualBankReceiptRecorded;
        if (!await database.MoneyEvents.AsNoTracking().AnyAsync(x => x.CompanyId == source.CompanyId && x.SourceId == source.Id
                && x.Kind == receipt, cancellationToken)) return false;
        return IsMarkedRefund(source.Purpose)
            || await OpenAdvancesAsync(database, source.CompanyId, source.CompanyAccountId, source.CurrencyId, cancellationToken)
                is not { Count: 0 };
    }

    /// <summary>
    /// The refund part of a receipt of <paramref name="amountText"/> marked as paying <paramref name="advanceId"/> back, or
    /// the refusal code: the advance is not an open one of this account and currency, or nothing of it is left.
    /// </summary>
    internal static async Task<(string? Part, string? Refusal)> RefundPartAsync(FinanceDbContext database, Guid companyId,
        Guid companyAccountId, Guid currencyId, Guid advanceId, string amountText, CancellationToken cancellationToken)
    {
        if (await OpenAdvancesAsync(database, companyId, companyAccountId, currencyId, cancellationToken) is not { } advances
            || !FinanceExactDecimalText.TryParsePositive(amountText, out var amount))
            return (null, ManualReceiptPurposeCodesV1.AmountUnreadable);
        if (advances.SingleOrDefault(x => x.PaymentId == advanceId) is not { } advance)
            return (null, ManualReceiptPurposeCodesV1.AdvanceNotFound);
        if (advance.Left.IsZero) return (null, ManualReceiptPurposeCodesV1.AdvanceUsedUp);
        return ((amount.CompareTo(advance.Left) <= 0 ? amount : advance.Left).Text, null);
    }

    /// <summary>
    /// FNS-D263 (a): "müşteri tahsilatı" on an account with open advances stands only with their present total confirmed.
    /// Null when it does; otherwise the refusal code.
    /// </summary>
    internal static async Task<string?> ConfirmationRefusalAsync(FinanceDbContext database, Guid companyId, Guid companyAccountId,
        Guid currencyId, string? confirmed, CancellationToken cancellationToken)
    {
        if (await OpenAdvancesAsync(database, companyId, companyAccountId, currencyId, cancellationToken) is not { } advances)
            return ManualReceiptPurposeCodesV1.AmountUnreadable;
        var open = Left(advances);
        if (confirmed is null) return open.IsZero ? null : ManualReceiptPurposeCodesV1.ConfirmationRequired;
        return FinanceExactDecimalText.TryParseNonNegative(confirmed, out var seen) && seen.CompareTo(open) == 0
            ? null : ManualReceiptPurposeCodesV1.ConfirmationChanged;
    }

    /// <summary>
    /// What a receipt being recorded adds to the account's money under review, told to Accounting once; null for none. Read
    /// before the receipt's own rows are saved.
    /// </summary>
    internal static async Task<(bool Readable, string? Amount)> AddedReviewAsync(FinanceDbContext database, ReceiptDraftRow source,
        CancellationToken cancellationToken)
    {
        if (Unmarked(source.Purpose, source.AdvanceAmountText, source.AmountText) is not { } own
            || await OpenAdvancesAsync(database, source.CompanyId, source.CompanyAccountId, source.CurrencyId, cancellationToken)
                is not { } advances
            || await UnmarkedAsync(database, source.CompanyId, source.CompanyAccountId, source.CurrencyId, cancellationToken)
                is not { } unmarked)
            return (false, null);
        // This receipt's own refund part is not in the stored rows yet: it leaves its advance first.
        var open = Zero();
        foreach (var advance in advances)
            open = open.Add(advance.PaymentId == source.RefundsAdvanceId
                && FinanceExactDecimalText.TryParseNonNegative(source.AdvanceAmountText ?? string.Empty, out var part)
                    ? Less(advance.Left, part) : advance.Left);
        var added = Less(UnderReview(unmarked.Receipts.Add(own), open), UnderReview(unmarked.Receipts, open));
        return (true, added.IsZero ? null : added.Text);
    }

    internal static FinanceExactDecimalText Left(IReadOnlyList<OpenAdvance> advances) =>
        advances.Aggregate(Zero(), (sum, advance) => sum.Add(advance.Left));

    private static FinanceExactDecimalText Less(FinanceExactDecimalText amount, FinanceExactDecimalText taken) =>
        amount.CompareTo(taken) <= 0 ? Zero() : amount.Subtract(taken);

    private static FinanceExactDecimalText Zero() => new(System.Numerics.BigInteger.Zero, 0);
}
