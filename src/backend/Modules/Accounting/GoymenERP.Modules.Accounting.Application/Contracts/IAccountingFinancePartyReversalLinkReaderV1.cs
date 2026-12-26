namespace GoymenERP.Modules.Accounting.Application.Contracts;

/// <summary>
/// S9p: where Accounting stands with one Finance party movement reversal, keyed by the reversal movement itself
/// (<see cref="ReversalSourceId"/> = the event's <c>sourceId</c>). The admission's <c>finance_reversal_pending</c> row of the
/// same reversal closes from this read, never from a new event or a write to the admission row.
/// <see cref="Status"/> is the <see cref="Inbox.AccountingFinanceRejectionReversalStatusV1"/> name; <see cref="ProposalStatus"/>
/// the linked proposal's status name; <see cref="ReversalJournalId"/> is set only once the reversal journal is posted.
/// </summary>
public sealed record AccountingFinancePartyReversalLinkV1(
    Guid CompanyId,
    Guid ReversalSourceId,
    long ReversalSourceVersion,
    string SourceKind,
    Guid ReversesSourceId,
    long ReversesSourceVersion,
    Guid EventId,
    string Status,
    Guid? ProposalId,
    string? ProposalStatus,
    Guid? ReversalJournalId);

/// <summary>
/// S9p read port (no authority, no write): reads only the resolved company's rows. A reversal Accounting has not received
/// yet is absent from the answer, never reported as resolved.
/// </summary>
public interface IAccountingFinancePartyReversalLinkReaderV1
{
    Task<IReadOnlyList<AccountingFinancePartyReversalLinkV1>> ReadPartyReversalLinksAsync(IReadOnlyCollection<Guid> reversalSourceIds,
        CancellationToken cancellationToken = default);
}
