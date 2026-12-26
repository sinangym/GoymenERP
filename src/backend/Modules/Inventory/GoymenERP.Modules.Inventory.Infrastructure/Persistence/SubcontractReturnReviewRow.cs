using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>LOJ-D33: what somebody said about one line that came back from a subcontractor; never changed.</summary>
internal sealed class SubcontractReturnReviewRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    /// <summary>The transfer the goods came back on.</summary>
    public Guid TransferId { get; set; }
    public Guid LineId { get; set; }
    public Guid LabelId { get; set; }
    public Guid ProductId { get; set; }
    public decimal ReturnedKg { get; set; }
    public bool IsUnprocessed { get; set; }
    /// <summary>The dispatch line the goods left on; always known when they came back unprocessed.</summary>
    public Guid? SentTransferId { get; set; }
    public Guid? SentLineId { get; set; }
    public Guid? SubcontractOrderId { get; set; }
    public decimal? SentKg { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

public sealed partial class InventoryDbContext
{
    internal const string SubcontractReturnReviewCheck =
        "[ReturnedKg] > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 "
        + "AND (([SentTransferId] IS NULL AND [SentLineId] IS NULL AND [SubcontractOrderId] IS NULL AND [SentKg] IS NULL AND [IsUnprocessed] = 0) "
        + "OR ([SentTransferId] IS NOT NULL AND [SentLineId] IS NOT NULL AND [SubcontractOrderId] IS NOT NULL AND [SentKg] IS NOT NULL "
        + "AND [SentTransferId] <> [TransferId] AND ([IsUnprocessed] = 0 OR [ReturnedKg] <= [SentKg])))";

    internal DbSet<SubcontractReturnReviewRow> SubcontractReturnReviews => Set<SubcontractReturnReviewRow>();

    private void ConfigureSubcontractReturnReviews(ModelBuilder modelBuilder)
    {
        var review = modelBuilder.Entity<SubcontractReturnReviewRow>();
        review.ToTable("SubcontractReturnReviews", Schema, table => table.HasCheckConstraint("CK_SubcontractReturnReviews_Values", SubcontractReturnReviewCheck));
        review.HasKey(row => new { row.CompanyId, row.TransferId, row.LineId });
        review.HasIndex(row => new { row.CompanyId, row.SubcontractOrderId });
        review.Property(row => row.ReturnedKg).HasPrecision(18, 3);
        review.Property(row => row.SentKg).HasPrecision(18, 3);
        review.Property(row => row.Reason).HasMaxLength(Application.InventorySubcontractReturnApiV1.MaximumReasonLength);
        review.Property(row => row.RecordedBy).HasMaxLength(128);
        review.Property(row => row.CorrelationId).HasMaxLength(128);
        LabelOf(review);
        TransferLineOf(review);
        review.HasOne<InventoryTransferLineRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.SentTransferId, row.SentLineId })
            .HasPrincipalKey(row => new { row.CompanyId, row.TransferId, row.LineId }).OnDelete(DeleteBehavior.Restrict);
        review.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
