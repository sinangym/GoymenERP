using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    internal DbSet<AccountingStockClassTransferRow> StockClassTransfers => Set<AccountingStockClassTransferRow>();

    internal const string StockClassTransferIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ChangeId] <> '00000000-0000-0000-0000-000000000000'";

    private void ConfigureStockClassTransfers(ModelBuilder model)
    {
        var row = model.Entity<AccountingStockClassTransferRow>();
        row.ToTable("StockClassTransfers", Schema, table =>
        {
            table.HasCheckConstraint("CK_StockClassTransfers_Identity", StockClassTransferIdentityCheck);
            table.HasCheckConstraint("CK_StockClassTransfers_Source", "ISJSON([SourceJson]) = 1 AND LEN([SourceHash]) = 64");
        });
        row.HasKey(x => new { x.CompanyId, x.Id });
        row.HasIndex(x => new { x.CompanyId, x.ChangeId }).IsUnique();
        row.Property(x => x.SourceHash).HasMaxLength(64).IsFixedLength().UseCollation(IdentityCollation);
        row.Property(x => x.SourceCorrelationId).HasMaxLength(200);
        row.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
        row.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }
}
