namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D224/D235/D236/D237: one received Finance rejection. Its facts never change; only where it stands
/// (<see cref="Status"/>) and the proposal it became (<see cref="ProposalId"/>) move, once each way.
/// </summary>
internal sealed class AccountingFinanceRejectionReversalRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid EventId { get; set; }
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
    public byte[] RowVersion { get; set; } = [];
}
