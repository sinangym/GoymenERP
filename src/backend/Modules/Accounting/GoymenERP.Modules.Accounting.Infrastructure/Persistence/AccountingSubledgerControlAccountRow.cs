namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// İP-08 / M1: one control account of the company and the sub-ledger it is reconciled against. Only its approved active
/// flag, its waiting change (maker-checker, FNS-D140) and its traces change; a different kind, scope or currency is a new
/// row. <see cref="IsActive"/> becomes true only through an approval by someone other than the change's preparer.
/// </summary>
internal sealed class AccountingSubledgerControlAccountRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string AccountCode { get; set; } = string.Empty;
    public string SubledgerKind { get; set; } = string.Empty;
    public Guid? ScopeId { get; set; }
    public Guid? CurrencyId { get; set; }
    public bool IsActive { get; set; }
    public long Version { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public Guid UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public bool? PendingIsActive { get; set; }
    public Guid? RequestedByUserId { get; set; }
    public DateTimeOffset? RequestedAtUtc { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public Guid? ApprovedRequestedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
