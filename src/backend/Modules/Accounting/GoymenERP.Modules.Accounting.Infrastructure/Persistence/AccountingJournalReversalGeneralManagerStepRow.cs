namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D238 (S26b): the General Manager step of one journal reversal proposal. Written when the Accounting Manager approves
/// a Finance-rejection reversal whose journal needs the General Manager, with the facts the rule was answered from (limit,
/// its Settings version, TRY or not, total debit). Its facts never change; only the decision (<see cref="Status"/>,
/// <see cref="DecidedBy"/>, <see cref="DecidedAtUtc"/>, <see cref="DecisionReason"/>) is written once. Never deleted.
/// </summary>
internal sealed class AccountingJournalReversalGeneralManagerStepRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ProposalId { get; set; }
    public Guid ManagerApprovedBy { get; set; }
    public DateTimeOffset ManagerApprovedAtUtc { get; set; }
    public decimal? LimitTl { get; set; }
    public long LimitVersion { get; set; }
    public bool JournalIsTurkishLira { get; set; }
    public decimal TotalDebit { get; set; }
    public int Status { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
