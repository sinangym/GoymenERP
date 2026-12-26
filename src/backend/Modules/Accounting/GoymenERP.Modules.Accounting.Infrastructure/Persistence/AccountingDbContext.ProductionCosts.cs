using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    internal DbSet<AccountingProductionCostFactRow> ProductionCostFacts => Set<AccountingProductionCostFactRow>();

    internal const string ProductionCostFactIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [OrderId] <> '00000000-0000-0000-0000-000000000000' AND [SubjectId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [Kind] IN (1, 2) AND [Revision] >= 1";

    private void ConfigureProductionCostFacts(ModelBuilder model)
    {
        var row = model.Entity<AccountingProductionCostFactRow>();
        row.ToTable("ProductionCostFacts", Schema, table =>
        {
            table.HasCheckConstraint("CK_ProductionCostFacts_Identity", ProductionCostFactIdentityCheck);
            table.HasCheckConstraint("CK_ProductionCostFacts_Source", "ISJSON([SourceJson]) = 1 AND LEN([SourceHash]) = 64");
        });
        row.HasKey(x => new { x.CompanyId, x.Id });
        row.HasIndex(x => new { x.CompanyId, x.Kind, x.SubjectId, x.Revision }).IsUnique();
        row.Property(x => x.SourceHash).HasMaxLength(64).IsFixedLength().UseCollation(IdentityCollation);
        row.Property(x => x.SourceCorrelationId).HasMaxLength(128);
        row.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
        row.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }
}
