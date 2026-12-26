using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>URT-D129: the part of a late price difference that belongs to goods of ours at somebody else, kept per label until they come back.</summary>
internal sealed class OutsideInvoiceShareRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid SourceEventId { get; set; }
    public Guid LabelId { get; set; }
    public decimal QuantityKg { get; set; }
    public string AmountRatioJson { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>What a movement took of that part: goods that came back, were lost or were processed there. Taking a processing back gives it back (negative).</summary>
internal sealed class OutsideInvoiceShareTakeRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid SourceEventId { get; set; }
    public Guid LabelId { get; set; }
    public Guid MovementId { get; set; }
    public int LineNumber { get; set; }
    public string AmountRatioJson { get; set; } = string.Empty;

    /// <summary>The average's version after it took the goods back; null when they never reached one.</summary>
    public long? PoolVersion { get; set; }
}

public sealed partial class InventoryDbContext
{
    internal const string OutsideInvoiceShareCheck = "[QuantityKg] > 0 AND ISJSON([AmountRatioJson], OBJECT) = 1 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0";
    internal const string OutsideInvoiceShareTakeCheck = "[LineNumber] >= 1 AND ISJSON([AmountRatioJson], OBJECT) = 1 AND ([PoolVersion] IS NULL OR [PoolVersion] >= 1)";

    internal DbSet<OutsideInvoiceShareRow> OutsideInvoiceShares => Set<OutsideInvoiceShareRow>();
    internal DbSet<OutsideInvoiceShareTakeRow> OutsideInvoiceShareTakes => Set<OutsideInvoiceShareTakeRow>();

    private void ConfigureOutsideInvoiceShares(ModelBuilder modelBuilder)
    {
        var share = modelBuilder.Entity<OutsideInvoiceShareRow>();
        share.ToTable("OutsideInvoiceShares", Schema, table => table.HasCheckConstraint("CK_OutsideInvoiceShares_Values", OutsideInvoiceShareCheck));
        share.HasKey(row => new { row.CompanyId, row.SourceEventId, row.LabelId });
        share.HasIndex(row => new { row.CompanyId, row.LabelId });
        share.Property(row => row.QuantityKg).HasPrecision(18, 6);
        share.HasOne<PurchaseInvoiceCostApplicationRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.SourceEventId }).OnDelete(DeleteBehavior.Restrict);
        share.HasOne<LabelRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.LabelId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        share.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);

        var take = modelBuilder.Entity<OutsideInvoiceShareTakeRow>();
        take.ToTable("OutsideInvoiceShareTakes", Schema, table => table.HasCheckConstraint("CK_OutsideInvoiceShareTakes_Values", OutsideInvoiceShareTakeCheck));
        take.HasKey(row => new { row.CompanyId, row.SourceEventId, row.LabelId, row.MovementId, row.LineNumber });
        take.HasIndex(row => new { row.CompanyId, row.MovementId, row.LineNumber });
        take.HasOne<OutsideInvoiceShareRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.SourceEventId, row.LabelId }).OnDelete(DeleteBehavior.Restrict);
        take.HasOne<MovementLineRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.MovementId, row.LineNumber }).OnDelete(DeleteBehavior.Restrict);
        take.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
