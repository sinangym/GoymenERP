namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D224/D235/D236/D237: one received Finance rejection. Its facts never change; only where it stands
/// (<see cref="Status"/>) and the proposal it became (<see cref="ProposalId"/>) move. FNS-D238 (S26b): after a General
/// Manager rejection (status 5) a new proposal may replace <see cref="ProposalId"/>; the rejected proposal row stays.
/// S9b: a virman, an exchange and an exchange's approved book value are rows too (one row per original source).
/// </summary>
internal sealed class AccountingFinanceRejectionReversalRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid EventId { get; set; }
    /// <summary>
    /// S9b: null for the row of a Finance event itself (<see cref="EventId"/> is the event id). For the approved book value
    /// part of an exchange rejection it names that event; <see cref="EventId"/> is then a derived row id.
    /// </summary>
    public Guid? ParentEventId { get; set; }
    public string SourceKind { get; set; } = "";
    public Guid SourceId { get; set; }
    public Guid RejectedBy { get; set; }
    public Guid RecordedBy { get; set; }
    public DateTimeOffset RejectedAtUtc { get; set; }
    public DateOnly ReversalOn { get; set; }
    public string Reason { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public string CorrelationId { get; set; } = "";
    public DateTimeOffset ReceivedAtUtc { get; set; }
    public int Status { get; set; }
    public Guid? ProposalId { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// S9p: set only on a Finance party movement reversal (kinds <c>party-*</c>). <see cref="SourceId"/> is then the original
    /// movement (Finance's <c>reversesSourceId</c>), these name the reversal movement itself and the original's version, and
    /// <see cref="RejectedBy"/> = <see cref="RecordedBy"/> = who recorded the reversal (FNS-D237: the reverser is the preparer).
    /// </summary>
    public Guid? ReversalSourceId { get; set; }
    public long? ReversalSourceVersion { get; set; }
    public long? OriginalSourceVersion { get; set; }

    /// <summary>
    /// S9p / FNS-D237: who recorded the original movement (its posted source voucher's source actor), set once when the
    /// posted original is found; never approves the reversal. Null while the original waits.
    /// </summary>
    public Guid? OriginalRecordedBy { get; set; }

    /// <summary>
    /// S9p part 2b / FNS-D237: a bank receipt's original is a person-prepared normal draft; its preparer is the third person
    /// who never approves the reversal (beside the reverser and the Finance recorder). Null for every other kind.
    /// </summary>
    public Guid? OriginalPreparedBy { get; set; }

    /// <summary>
    /// S9p FNS-D237 ruling: the optional people Finance names in a party reversal event (null on older events): the original's
    /// recorder (entry person), the original's preparer/proposer and the reversal's preparer/proposer. Each never approves.
    /// </summary>
    public Guid? ReversesRecordedBy { get; set; }
    public Guid? ReversesPreparedBy { get; set; }
    public Guid? ReversalPreparedBy { get; set; }

    /// <summary>
    /// S9p: the amount and currency the reversal movement takes back (Finance's <c>money</c>). A posted original of another
    /// amount or currency is never turned around in full: the row waits for review (fail-closed against a partial reversal).
    /// </summary>
    public decimal? ReversalAmount { get; set; }
    public Guid? ReversalCurrencyId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
