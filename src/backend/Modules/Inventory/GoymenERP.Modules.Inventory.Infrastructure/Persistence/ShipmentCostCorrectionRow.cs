using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

internal enum ShipmentCostCorrectionKind
{
    /// <summary>The invoice that had set the cost was cancelled: another known cost, or none (the shipment waits).</summary>
    InvoiceCancelled = 1,
    /// <summary>A shipment that waited after a cancellation got its cost.</summary>
    CostGiven = 2,
    /// <summary>Goods of a wrong class left the average (URT-D128): the cost the sale should have had.</summary>
    ClassCorrected = 3,
}

/// <summary>
/// SAT-D544: what happened to the cost of a shipment after it had one, in order, never changed; the stamp and the first completion stay as
/// recorded. The last row is the cost in force.
/// </summary>
internal sealed class ShipmentCostCorrectionRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid MovementId { get; set; }
    public int Sequence { get; set; }
    public Guid Id { get; set; }
    public int Kind { get; set; }
    /// <summary>InvoiceCancelled: the finalized event of that invoice; its reversal row names the cancellation.</summary>
    public Guid? CancelledInvoiceEventId { get; set; }
    /// <summary>ClassCorrected: the change that corrected it.</summary>
    public Guid? CostClassChangeId { get; set; }
    public decimal? PreviousUnitCostPerKg { get; set; }
    public decimal? UnitCostPerKg { get; set; }
    public string CostOfSalesAdjustmentJson { get; set; } = string.Empty;
    /// <summary>The stock of the day of the sale, while the shipment waits.</summary>
    public string? BasisJson { get; set; }
    /// <summary>CostGiven: the same amounts as a first completion.</summary>
    public string? ResultJson { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string? CausationId { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }

    public bool Waits => BasisJson is not null;

    public ShipmentCostCompletionRow AsCompletion() => new()
    {
        CompanyId = CompanyId, MovementId = MovementId, Id = Id, UnitCostPerKg = UnitCostPerKg!.Value, ResultJson = ResultJson!,
        CompletedBy = RecordedBy, CorrelationId = CorrelationId, CompletedAtUtc = RecordedAtUtc,
    };
}

public sealed partial class InventoryDbContext
{
    internal const string ShipmentCostCorrectionCheck =
        "[Sequence] >= 1 AND ISJSON([CostOfSalesAdjustmentJson], OBJECT) = 1 AND LEN([RecordedBy]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0 "
        + "AND (([Kind] = 1 AND [CostClassChangeId] IS NULL AND [CancelledInvoiceEventId] IS NOT NULL AND [PreviousUnitCostPerKg] >= 0 AND [ResultJson] IS NULL "
        + "AND (([UnitCostPerKg] >= 0 AND [BasisJson] IS NULL) OR ([UnitCostPerKg] IS NULL AND [BasisJson] IS NOT NULL AND ISJSON([BasisJson], OBJECT) = 1))) "
        + "OR ([Kind] = 2 AND [CostClassChangeId] IS NULL AND [CancelledInvoiceEventId] IS NULL AND [PreviousUnitCostPerKg] IS NULL AND [UnitCostPerKg] >= 0 "
        + "AND [BasisJson] IS NULL AND [ResultJson] IS NOT NULL AND ISJSON([ResultJson], OBJECT) = 1) "
        + "OR ([Kind] = 3 AND [CostClassChangeId] IS NOT NULL AND [CancelledInvoiceEventId] IS NULL AND [PreviousUnitCostPerKg] >= 0 "
        + "AND [UnitCostPerKg] >= 0 AND [BasisJson] IS NULL AND [ResultJson] IS NULL))";

    internal DbSet<ShipmentCostCorrectionRow> ShipmentCostCorrections => Set<ShipmentCostCorrectionRow>();

    private void ConfigureShipmentCostCorrections(ModelBuilder modelBuilder)
    {
        var correction = modelBuilder.Entity<ShipmentCostCorrectionRow>();
        correction.ToTable("ShipmentCostCorrections", Schema,
            table => table.HasCheckConstraint("CK_ShipmentCostCorrections_State", ShipmentCostCorrectionCheck));
        correction.HasKey(row => new { row.CompanyId, row.MovementId, row.Sequence });
        correction.HasIndex(row => new { row.CompanyId, row.Id }).IsUnique();
        // One cancelled invoice corrects one shipment once.
        correction.HasIndex(row => new { row.CompanyId, row.CancelledInvoiceEventId, row.MovementId }).IsUnique()
            .HasFilter("[CancelledInvoiceEventId] IS NOT NULL");
        correction.Property(row => row.PreviousUnitCostPerKg).HasPrecision(18, 4);
        correction.Property(row => row.UnitCostPerKg).HasPrecision(18, 4);
        correction.Property(row => row.CostOfSalesAdjustmentJson).HasColumnType("nvarchar(max)");
        correction.Property(row => row.BasisJson).HasColumnType("nvarchar(max)");
        correction.Property(row => row.ResultJson).HasColumnType("nvarchar(max)");
        correction.Property(row => row.RecordedBy).HasMaxLength(128);
        correction.Property(row => row.CorrelationId).HasMaxLength(128);
        correction.Property(row => row.CausationId).HasMaxLength(128);
        correction.Ignore(row => row.Waits);
        MovementOf(correction);
        correction.HasOne<StockCostClassChangeRow>().WithMany()
            .HasForeignKey(row => new { row.CompanyId, row.CostClassChangeId }).OnDelete(DeleteBehavior.Restrict);
        correction.HasOne<PurchaseInvoiceCostReversalRow>().WithMany()
            .HasForeignKey(row => new { row.CompanyId, row.CancelledInvoiceEventId }).OnDelete(DeleteBehavior.Restrict);
        correction.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}

public sealed partial class InventoryStore
{
    /// <summary>The last correction of a shipment, which is its cost in force; null when nothing touched it.</summary>
    internal static async Task<ShipmentCostCorrectionRow?> LastCorrectionAsync(InventoryDbContext context, Guid movementId, CancellationToken token) =>
        await context.ShipmentCostCorrections.AsNoTracking().Where(row => row.MovementId == movementId)
            .OrderByDescending(row => row.Sequence).FirstOrDefaultAsync(token);

    internal static InventoryShipmentCostCorrectionV1 CorrectionView(ShipmentCostCorrectionRow row, Guid shipmentId, Guid productId,
        DateTimeOffset occurredAtUtc, decimal kilograms) => new(row.Id, shipmentId, row.MovementId, row.Sequence, productId,
            InventoryWeighingDifferenceOutbox.BusinessDate(occurredAtUtc), Domain.Quantities.Kilograms.Of(kilograms).ToString(),
            row.PreviousUnitCostPerKg!.Value, row.UnitCostPerKg,
            JsonSerializer.Deserialize<InventoryExactCostRatioV1>(row.CostOfSalesAdjustmentJson, CostJson)!);
}
