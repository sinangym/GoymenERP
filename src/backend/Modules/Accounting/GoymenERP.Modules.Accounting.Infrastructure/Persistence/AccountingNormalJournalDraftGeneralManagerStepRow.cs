namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// S26c (FNS-D136): the General Manager step of one normal journal draft. Only a manual draft (no Finance source behind it)
/// and the virman journal can have one (<c>AccountingStore.NormalDraftRequiresGeneralManagerScope</c>); other Finance source
/// drafts never wait. Written when the Accounting Manager approves a draft whose journal needs the General Manager,
/// with the period the manager chose and the facts the rule was answered from (limit, its Settings version, TRY or not, total
/// debit). Its facts never change; only the decision (<see cref="Status"/>, <see cref="DecidedBy"/>,
/// <see cref="DecidedAtUtc"/>, <see cref="DecisionReason"/>) is written once. Never deleted.
/// </summary>
internal sealed class AccountingNormalJournalDraftGeneralManagerStepRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public Guid ManagerApprovedBy { get; set; }
    public DateTimeOffset ManagerApprovedAtUtc { get; set; }
    public Guid PeriodId { get; set; }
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
