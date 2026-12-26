using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>ALS-D176: one signed step of a late price difference. Nothing is changed or deleted; the sum per place is where it is now.</summary>
internal sealed class LateDifferenceEntryRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid SourceEventId { get; set; }
    public int Number { get; set; }
    public int Place { get; set; }
    public bool FromReceipt { get; set; }
    public Guid ProductId { get; set; }
    public Guid LabelId { get; set; }
    public Guid? LocationId { get; set; }
    public int CostClass { get; set; }
    public Guid? MovementId { get; set; }
    public Guid? ManufacturingOrderId { get; set; }

    /// <summary>The order's cost record that took the part on to its goods (negative), or gave it back when the order was opened again.</summary>
    public Guid? GenerationId { get; set; }
    public Guid? CauseMovementId { get; set; }
    public string QuantityKgRatioJson { get; set; } = string.Empty;
    public string AmountRatioJson { get; set; } = string.Empty;
    public long? PoolVersion { get; set; }

    /// <summary>What the average of the place got by this entry itself. Null when the invoice's own record keeps it.</summary>
    public string? PoolEffectRatioJson { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

public sealed partial class InventoryDbContext
{
    internal const string LateDifferenceEntryCheck = "[Number] >= 1 AND [Place] BETWEEN 1 AND 7 AND ISJSON([QuantityKgRatioJson], OBJECT) = 1 "
        + "AND ISJSON([AmountRatioJson], OBJECT) = 1 AND ([PoolVersion] IS NULL OR ([PoolVersion] >= 1 AND [Place] = 1)) "
        + "AND ([PoolEffectRatioJson] IS NULL OR ([PoolVersion] IS NOT NULL AND ISJSON([PoolEffectRatioJson], OBJECT) = 1)) "
        + "AND ([Place] <> 3 OR ([ManufacturingOrderId] IS NOT NULL AND [MovementId] IS NOT NULL)) AND ([GenerationId] IS NULL OR [Place] = 3) "
        + "AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0";

    internal DbSet<LateDifferenceEntryRow> LateDifferenceEntries => Set<LateDifferenceEntryRow>();

    private void ConfigureLateDifferenceEntries(ModelBuilder modelBuilder)
    {
        var entry = modelBuilder.Entity<LateDifferenceEntryRow>();
        entry.ToTable("LateDifferenceEntries", Schema, table => table.HasCheckConstraint("CK_LateDifferenceEntries_Values", LateDifferenceEntryCheck));
        entry.HasKey(row => new { row.CompanyId, row.SourceEventId, row.Number });
        entry.HasIndex(row => new { row.CompanyId, row.MovementId });
        entry.HasIndex(row => new { row.CompanyId, row.ManufacturingOrderId });
        entry.HasIndex(row => new { row.CompanyId, row.CauseMovementId });
        entry.HasIndex(row => new { row.CompanyId, row.LabelId });
        entry.Property(row => row.CorrelationId).HasMaxLength(128);
        entry.HasOne<PurchaseInvoiceCostApplicationRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.SourceEventId }).OnDelete(DeleteBehavior.Restrict);
        entry.HasOne<LabelRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.LabelId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        entry.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
