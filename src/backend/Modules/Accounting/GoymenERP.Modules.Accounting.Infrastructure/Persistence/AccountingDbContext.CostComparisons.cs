using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// YOL-D258: one act on one month range, an entry of Mikro's figures (1) or the control of the entry just before it (2). Never changed:
/// a correction is the next entry and needs its own control.
/// </summary>
internal sealed class AccountingCostComparisonRecordRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public DateOnly FromMonth { get; set; }
    public DateOnly ToMonth { get; set; }
    public long Sequence { get; set; }
    public int Kind { get; set; }
    public string? MikroLinesJson { get; set; }
    /// <summary>The ERP figures the person had in front of them.</summary>
    public string ErpFiguresJson { get; set; } = "";
    public Guid ActorUserId { get; set; }
    public Guid? EntryActorUserId { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed partial class AccountingDbContext
{
    internal DbSet<AccountingCostComparisonRecordRow> CostComparisonRecords => Set<AccountingCostComparisonRecordRow>();

    internal const string CostComparisonIdentityCheck = "[CompanyId] <> " + EmptyId + " AND [Id] <> " + EmptyId + " AND [ActorUserId] <> " + EmptyId
        + " AND [Sequence] >= 1 AND DATEPART(DAY, [FromMonth]) = 1 AND DATEPART(DAY, [ToMonth]) = 1 AND [ToMonth] >= [FromMonth]"
        + " AND ISJSON([ErpFiguresJson]) = 1";

    /// <summary>A control names the person who entered, and it is not the same person.</summary>
    internal const string CostComparisonActCheck = "([Kind] = 1 AND [EntryActorUserId] IS NULL AND [MikroLinesJson] IS NOT NULL AND ISJSON([MikroLinesJson]) = 1) OR "
        + "([Kind] = 2 AND [Sequence] >= 2 AND [MikroLinesJson] IS NULL AND [EntryActorUserId] IS NOT NULL AND [EntryActorUserId] <> [ActorUserId])";

    private void ConfigureCostComparisons(ModelBuilder model)
    {
        var row = model.Entity<AccountingCostComparisonRecordRow>();
        row.ToTable("CostComparisonRecords", Schema, table =>
        {
            table.HasCheckConstraint("CK_CostComparisonRecords_Identity", CostComparisonIdentityCheck);
            table.HasCheckConstraint("CK_CostComparisonRecords_Act", CostComparisonActCheck);
        });
        row.HasKey(x => new { x.CompanyId, x.Id });
        row.HasIndex(x => new { x.CompanyId, x.FromMonth, x.ToMonth, x.Sequence }).IsUnique();
        row.Property(x => x.Note).HasMaxLength(500);
        row.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
        row.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }
}
