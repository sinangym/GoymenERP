namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// İP-08 / M1: one control account of the company and the sub-ledger it is reconciled against. Only its active flag
/// and its update trace change; a different kind, scope or currency is a new row.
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
    public byte[] RowVersion { get; set; } = [];
}
