using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>SAT-D531: one short weight that waits for, or got, a second person's decision. Only the decision is written later, once.</summary>
internal sealed class ShipmentShortfallRow : IInventoryTenantRow
{
    public const int Pending = 1, Approved = 2, Rejected = 3;

    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AllocationId { get; set; }
    public long AllocationVersion { get; set; }
    public Guid LabelId { get; set; }
    public int PieceCount { get; set; }
    public decimal ReservedKg { get; set; }
    public decimal WeighedKg { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public int Status { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed partial class InventoryDbContext
{
    internal const string ShipmentShortfallValuesCheck =
        "[AllocationVersion] >= 1 AND [PieceCount] > 0 AND [WeighedKg] > 0 AND [WeighedKg] < [ReservedKg] "
        + "AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0";

    internal const string ShipmentShortfallDecisionCheck =
        "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) "
        + "OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL "
        + "AND [DecisionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([DecisionReason]))) > 0 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2)";

    internal DbSet<ShipmentShortfallRow> ShipmentShortfalls => Set<ShipmentShortfallRow>();

    private void ConfigureShipmentShortfalls(ModelBuilder modelBuilder)
    {
        var shortfall = modelBuilder.Entity<ShipmentShortfallRow>();
        shortfall.ToTable("ShipmentShortfalls", Schema, table =>
        {
            table.HasCheckConstraint("CK_ShipmentShortfalls_Values", ShipmentShortfallValuesCheck);
            table.HasCheckConstraint("CK_ShipmentShortfalls_Decision", ShipmentShortfallDecisionCheck);
        });
        shortfall.HasKey(row => new { row.CompanyId, row.Id });
        shortfall.Property(row => row.ReservedKg).HasPrecision(18, 3);
        shortfall.Property(row => row.WeighedKg).HasPrecision(18, 3);
        shortfall.Property(row => row.Reason).HasMaxLength(1000);
        shortfall.Property(row => row.RecordedBy).HasMaxLength(128);
        shortfall.Property(row => row.CorrelationId).HasMaxLength(128);
        shortfall.Property(row => row.DecidedBy).HasMaxLength(128);
        shortfall.Property(row => row.DecisionReason).HasMaxLength(1000);
        shortfall.Property(row => row.RowVersion).IsRowVersion();
        // One open or approved request per weight; after a rejection the same weight may be asked again.
        shortfall.HasIndex(row => new { row.CompanyId, row.AllocationId, row.AllocationVersion, row.WeighedKg }).IsUnique()
            .HasFilter("[Status] IN (1, 2)").HasDatabaseName("UX_ShipmentShortfalls_OpenWeight");
        shortfall.HasIndex(row => new { row.CompanyId, row.Status, row.RecordedAtUtc });
        shortfall.HasOne<AllocationStorageRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.AllocationId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        LabelOf(shortfall);
        shortfall.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
