using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// AG-078: what one instrument or offset movement asks of Accounting, before any account is known. The event is the one source document,
/// so a repeated delivery has the same identity and every later movement of the same instrument is a document of its own.
/// <paramref name="ReversesSourceId"/> names the offset a counter voucher takes back.
/// </summary>
internal sealed record AccountingFinanceMovementVoucherPlanV1(
    string? WaitingReason,
    Guid SourceDocumentId,
    string SourceKind,
    Guid SourceId,
    string SourceVersion,
    DateOnly VoucherDate,
    string Purpose,
    IReadOnlyList<AccountingSourceDocumentPlannedLineV1> Lines,
    Guid? ReversesSourceId)
{
    internal const string DebitKey = "finance-debit";
    internal const string CreditKey = "finance-credit";
    internal const string TlPending = "finance_tl_pending";
    private const string OffsetPurpose = "party-offset";

    /// <summary>
    /// Two equal lines on the accounts the approved mapping will name; no side or account is chosen by status here. An instrument selects
    /// by its status step, so an unmapped step (also one Finance adds later) waits. Null for a receipt or payment: those are not
    /// planned from this event, and a collected cheque is booked by its own movement only.
    /// </summary>
    internal static AccountingFinanceMovementVoucherPlanV1? From(AccountingFinancePartyMovementEventV1 movement)
    {
        ArgumentNullException.ThrowIfNull(movement);
        var reversal = movement.SourceKind == "party-offset-reversal";
        if (!reversal && movement.SourceKind is not ("customer-instrument" or "given-instrument" or OffsetPurpose))
        {
            return null;
        }

        // Without an exact TL amount there are no lines at all; a foreign amount is never booked as TL.
        var posted = AccountingSourceDocumentAmountsV1.TryParse(movement.PostableTlAmount, out var amount) && amount > 0m;
        var step = movement.Instrument is { } instrument ? Step(instrument.FromStatus, instrument.ToStatus!) : null;
        return new(posted ? null : TlPending, movement.EventId, movement.SourceKind!, movement.SourceId, movement.SourceVersion!,
            movement.EconomicDay, reversal ? OffsetPurpose : movement.SourceKind!,
            posted
                ?
                [
                    Line(DebitKey, reversal ? AccountingSourceDocumentSidesV1.Credit : AccountingSourceDocumentSidesV1.Debit),
                    Line(CreditKey, reversal ? AccountingSourceDocumentSidesV1.Debit : AccountingSourceDocumentSidesV1.Credit),
                ]
                : [],
            movement.ReversesSourceId);

        AccountingSourceDocumentPlannedLineV1 Line(string key, int side) => new(key, side, amount, null, null, step, null, null);
    }

    /// <summary>The mapping selector of one status step; the first movement of an instrument starts from <c>New</c>.</summary>
    internal static string Step(string? fromStatus, string toStatus) => $"{fromStatus ?? "New"}-{toStatus}";
}
