namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// Q-19 küçük paket (a): the company's opening cutoff date definition, one row per company. <see cref="CutoffDate"/> is the
/// approved, effective date (null until the first approval); <see cref="ProposedCutoffDate"/> and its proposer are the latest
/// proposal (waiting while <see cref="Status"/> is <c>Proposed</c>). Only the maker-checker columns and the update trace
/// change; the row is never deleted.
/// </summary>
internal sealed class AccountingOpeningCutoffDateRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public DateOnly? CutoffDate { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateOnly ProposedCutoffDate { get; set; }
    public Guid ProposedByUserId { get; set; }
    public DateTimeOffset ProposedAtUtc { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public Guid? ApprovedProposedByUserId { get; set; }
    public long Version { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public Guid UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
