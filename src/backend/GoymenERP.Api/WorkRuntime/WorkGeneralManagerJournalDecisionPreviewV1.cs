namespace GoymenERP.Api.WorkRuntime;

/// <summary>
/// WRK-03 slice 3 (KLN-D129, KLN-D136): the authorized human facts of a journal waiting for the General Manager, exactly the
/// owner's General Manager list item (<c>GET /accounting/journal-reversal-proposals/awaiting-general-manager</c>) of the
/// certified cycle; nothing is recomputed here.
/// <list type="bullet">
/// <item><c>RecordKind</c>: the owner's list kind (<c>FinanceRejectionReversal</c>, <c>GeneralReversal</c>,
/// <c>NormalJournalDraft</c>, <c>CashTransferJournal</c>).</item>
/// <item><c>TotalDebit</c>: the step's recorded total debit (invariant decimal text in the journal's own currency
/// <c>CurrencyId</c>, label <c>CurrencyCode</c>), the fact the General Manager rule compared.</item>
/// <item><c>SourceDocumentId</c>: the reversed journal of a proposal, or the source record of a normal draft.</item>
/// <item><c>FirstApprovedBy</c> / <c>FirstApprovedAtUtc</c>: the Accounting Manager who approved first, and when.</item>
/// <item><c>CanDecide</c> / <c>CannotDecideReason</c> (<c>excluded_actor:&lt;qualifier&gt;</c>) / <c>LockoutReason</c>
/// (<c>no_eligible_approver</c>): the owner's hint for the caller; the command checks again.</item>
/// </list>
/// </summary>
public sealed record WorkGeneralManagerJournalDecisionPreviewV1(string RecordKind, Guid RecordId, int Version,
    DateOnly AccountingDate, DateOnly TransactionDate, string TotalDebit, Guid CurrencyId, string? CurrencyCode, string? Reason,
    Guid SourceDocumentId, Guid ProposedBy, Guid FirstApprovedBy, DateTimeOffset FirstApprovedAtUtc,
    Guid? FinanceRejectionEventId, bool CanDecide, string? CannotDecideReason, string? LockoutReason);
