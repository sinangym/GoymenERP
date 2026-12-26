using GoymenERP.Modules.Manufacturing.Domain.Plans;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;

public sealed partial class ManufacturingDbContext
{
    internal const string SalesCancellationDecisionCheck =
        "([Decision] IS NULL AND [DecidedAtUtc] IS NULL AND [DecidedBy] IS NULL) OR ([Decision] BETWEEN 1 AND 3 "
        + "AND [DecidedAtUtc] IS NOT NULL AND [DecidedAtUtc] >= [CancelledAtUtc] AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0)";

    /// <summary>URT-D113: the plans whose sales order was cancelled, with the planner's decision.</summary>
    internal DbSet<SalesCancellationRow> SalesCancellations => Set<SalesCancellationRow>();

    private void ConfigureSalesCancellations(ModelBuilder modelBuilder)
    {
        var row = modelBuilder.Entity<SalesCancellationRow>();
        row.ToTable("SalesCancellations", Schema, table =>
        {
            table.HasCheckConstraint("CK_SalesCancellations_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [SalesOrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SalesOrderLineId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CancelledBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_SalesCancellations_Decision", SalesCancellationDecisionCheck);
        });
        row.HasKey(x => new { x.CompanyId, x.Id });
        row.Property(x => x.CancelledBy).HasMaxLength(PlanSalesOrderLink.LinkedByMaximumLength).IsRequired();
        row.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        row.Property(x => x.DecidedBy).HasMaxLength(PlanSalesOrderLink.LinkedByMaximumLength);
        // Two answers to one question never both commit.
        row.Property(x => x.DecidedAtUtc).IsConcurrencyToken();
        row.HasIndex(x => new { x.CompanyId, x.PlanId }).IsUnique().HasFilter("[Decision] IS NULL");
        row.HasIndex(x => new { x.CompanyId, x.CancelledAtUtc }).HasFilter("[Decision] IS NULL");
        row.HasOne<PlanRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PlanId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
    }
}
