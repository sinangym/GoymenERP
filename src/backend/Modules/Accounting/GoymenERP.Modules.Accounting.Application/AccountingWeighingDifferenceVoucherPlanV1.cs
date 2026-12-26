using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>The voucher already made for a weighing-difference entry; only a posted one can be taken back.</summary>
internal sealed record AccountingWeighingDifferenceOriginalV1(Guid SourceDocumentId, bool IsPosted,
    IReadOnlyList<AccountingWeighingDifferencePostedLineV1> Lines);

/// <summary>One line as the ledger holds it: the account it was really booked on, not the key that found the account.</summary>
internal sealed record AccountingWeighingDifferencePostedLineV1(Guid AccountId, int Side, decimal Amount);

/// <summary>
/// SAT-D319/SAT-D323: what one weighing-difference entry asks of Accounting. Pure: it reads nothing and is bound to no consumer yet.
/// The entry adds stock, so the stock key is the debit; both accounts come from the approved mapping and none is named here.
/// A reversal asks no mapping: <see cref="ReversalLines"/> name the original's own accounts and <see cref="Lines"/> stays empty.
/// </summary>
internal sealed record AccountingWeighingDifferenceVoucherPlanV1(string? WaitingReason, Guid SourceDocumentId, DateOnly VoucherDate,
    IReadOnlyList<AccountingSourceDocumentPlannedLineV1> Lines, AccountingInventoryCostRoundingV1? Rounding, Guid? ReversesSourceDocumentId,
    IReadOnlyList<AccountingWeighingDifferencePostedLineV1> ReversalLines)
{
    internal const string Purpose = "weighing-difference";
    internal const string StockKey = "weighing-difference-stock";
    internal const string CounterKey = "weighing-difference-counter";
    internal const string RoundedZero = "weighing_difference_rounded_zero";
    internal const string AmountUnaccepted = "weighing_difference_amount_unaccepted";
    internal const string OriginalPending = "weighing_difference_original_pending";

    /// <summary>
    /// The exact amount is rounded once, with the rule of the shipment cost. An amount that is not in the company's TL, does not fit or
    /// rounds to zero makes no line and stays visible with its reason.
    /// </summary>
    internal static AccountingWeighingDifferenceVoucherPlanV1 From(AccountingWeighingDifferenceValuedEventV1 entry, Guid functionalCurrencyId, int scale)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var id = DocumentId(Purpose, entry.EntryMovementId, entry.EntryMovementLineNumber);
        if (entry.CurrencyId != functionalCurrencyId)
        {
            return new(AccountingFinanceMovementVoucherPlanV1.TlPending, id, entry.SaleDate, [], null, null, []);
        }

        if (entry.AmountRatio is not { } exact
            || !AccountingInventoryCostRoundingV1Rules.TryRound(exact, entry.CurrencyId, scale, out var amount, out var rounding) || amount < 0m)
        {
            return new(AmountUnaccepted, id, entry.SaleDate, [], null, null, []);
        }

        return amount == 0m
            ? new(RoundedZero, id, entry.SaleDate, [], rounding, null, [])
            : new(null, id, entry.SaleDate,
                [Line(StockKey, AccountingSourceDocumentSidesV1.Debit, amount), Line(CounterKey, AccountingSourceDocumentSidesV1.Credit, amount)],
                rounding, null, []);
    }

    /// <summary>
    /// The mirror of the original voucher on its own accounts with its own amounts, never calculated or mapped again: a mapping changed in
    /// between must not leave the original's accounts open. Without a posted original there is nothing to
    /// take back yet, so the reversal waits; that also covers a reversal that arrives first.
    /// </summary>
    internal static AccountingWeighingDifferenceVoucherPlanV1 From(AccountingWeighingDifferenceReversedEventV1 entry,
        AccountingWeighingDifferenceOriginalV1? original)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var id = DocumentId(Purpose + "-reversal", entry.EntryMovementId, entry.EntryMovementLineNumber);
        var reversed = DocumentId(Purpose, entry.EntryMovementId, entry.EntryMovementLineNumber);
        if (original is not null && original.SourceDocumentId != reversed)
        {
            throw new ArgumentException("The original voucher belongs to another entry.", nameof(original));
        }

        if (original is { IsPosted: true } && original.Lines.Any(line => line.AccountId == Guid.Empty))
        {
            throw new ArgumentException("A posted line names its account.", nameof(original));
        }

        return original is { IsPosted: true, Lines.Count: > 0 }
            ? new(null, id, entry.ReversedOn, [], null, reversed, [.. original.Lines.Select(line => line with { Side = Opposite(line.Side) })])
            : new(OriginalPending, id, entry.ReversedOn, [], null, reversed, []);
    }

    /// <summary>One entry line is one document: the same line published again under a new event id or version keeps its identity.</summary>
    internal static Guid DocumentId(string kind, Guid movementId, int lineNumber)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"goymenerp.accounting.weighing-difference.v1|{kind}|{movementId:N}|{lineNumber}")))[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    private static int Opposite(int side) =>
        side == AccountingSourceDocumentSidesV1.Debit ? AccountingSourceDocumentSidesV1.Credit : AccountingSourceDocumentSidesV1.Debit;

    private static AccountingSourceDocumentPlannedLineV1 Line(string key, int side, decimal amount) => new(key, side, amount, null, null, null, null, null);
}
