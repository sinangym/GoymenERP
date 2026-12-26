using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    internal DbSet<AccountingPurchaseCostReversalRow> PurchaseCostReversals => Set<AccountingPurchaseCostReversalRow>();

    internal const string PurchaseCostReversalIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [CancellationId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND ([ReversedDifferenceEventId] IS NULL OR [ReversedDifferenceEventId] <> '00000000-0000-0000-0000-000000000000')";

    private void ConfigurePurchaseCostReversals(ModelBuilder model)
    {
        var row = model.Entity<AccountingPurchaseCostReversalRow>();
        row.ToTable("PurchaseCostReversals", Schema, table =>
        {
            table.HasCheckConstraint("CK_PurchaseCostReversals_Identity", PurchaseCostReversalIdentityCheck);
            table.HasCheckConstraint("CK_PurchaseCostReversals_Source", "ISJSON([SourceJson]) = 1 AND LEN([SourceHash]) = 64");
        });
        row.HasKey(x => new { x.CompanyId, x.Id });
        // An invoice is cancelled once and takes one cost difference back once.
        row.HasIndex(x => new { x.CompanyId, x.InvoiceId }).IsUnique();
        row.HasIndex(x => new { x.CompanyId, x.CancellationId }).IsUnique();
        row.HasIndex(x => new { x.CompanyId, x.ReversedDifferenceEventId }).IsUnique().HasFilter("[ReversedDifferenceEventId] IS NOT NULL");
        row.Property(x => x.SourceHash).HasMaxLength(64).IsFixedLength().UseCollation(IdentityCollation);
        row.Property(x => x.SourceCorrelationId).HasMaxLength(200);
        row.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
        row.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }
}
