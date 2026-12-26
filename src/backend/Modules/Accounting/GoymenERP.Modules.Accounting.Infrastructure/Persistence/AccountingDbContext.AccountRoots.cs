using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// YOL-D151 / kural: one root code of the company and the class of the accounts under it. Only its approved active flag,
/// its waiting change (maker-checker, FNS-D140) and its traces change; another class is a new row.
/// </summary>
internal sealed class AccountingAccountRootRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public string RootCode { get; set; } = string.Empty;
    public string RootClass { get; set; } = string.Empty;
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

public sealed partial class AccountingDbContext
{
    internal const string AccountRootIdentityCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CreatedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [UpdatedByUserId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND LEN([RootCode]) > 0 AND [RootCode] NOT LIKE N'% %' AND [Version] >= 1 "
        + "AND [RootClass] IN (N'" + AccountingAccountRootClassesV1.Stock + "', N'" + AccountingAccountRootClassesV1.Customer
        + "', N'" + AccountingAccountRootClassesV1.Supplier + "')";

    /// <summary>The control-account table's maker-checker rule (FNS-D140): the approver is never the change's preparer.</summary>
    internal const string AccountRootApprovalCheck = SubledgerControlAccountApprovalCheck;

    internal DbSet<AccountingAccountRootRow> AccountRoots => Set<AccountingAccountRootRow>();

    private void ConfigureAccountRoots(ModelBuilder model)
    {
        var entity = model.Entity<AccountingAccountRootRow>();
        entity.ToTable("AccountRoots", Schema, table =>
        {
            table.HasCheckConstraint("CK_AccountRoots_Identity", AccountRootIdentityCheck);
            table.HasCheckConstraint("CK_AccountRoots_Approval", AccountRootApprovalCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.RootCode).HasMaxLength(AccountingAccountRootClassesV1.MaximumRootCodeLength)
            .UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.RootClass).HasMaxLength(32).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        // One ACTIVE row per root code of the company, under any race.
        entity.HasIndex(x => new { x.CompanyId, x.RootCode })
            .IsUnique()
            .HasFilter("[IsActive] = 1")
            .HasDatabaseName("UX_AccountRoots_ActiveRoot");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
