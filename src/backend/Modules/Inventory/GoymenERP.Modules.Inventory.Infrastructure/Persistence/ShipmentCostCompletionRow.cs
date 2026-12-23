using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// The cost a waiting shipment got (SAT-D534), written once and never changed; its original stamp stays as it was. One movement has
/// one completion, so the same cost is never completed twice.
/// </summary>
internal sealed class ShipmentCostCompletionRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid MovementId { get; set; }
    public Guid Id { get; set; }
    public decimal UnitCostPerKg { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CompletedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset CompletedAtUtc { get; set; }
}

/// <summary>The stored amounts of one completion; the pool values say what the same step did to today's average.</summary>
internal sealed record StoredShipmentCostCompletion(int FormatVersion, InventoryExactCostRatioV1 ShipmentValue,
    InventoryExactCostRatioV1 WeighingEntryValue, InventoryExactCostRatioV1 PoolValueOut, InventoryExactCostRatioV1 RecognizedShare,
    InventoryExactCostRatioV1 PoolDifference, InventoryExactCostRatioV1 AbsorbedDifference,
    InventoryExactCostRatioV1 UnabsorbedDifference, InventoryExactCostRatioV1 RecordedPoolValueEffect,
    InventoryExactCostRatioV1 CostOfSalesAdjustment, long PoolVersion, InventoryExactCostRatioV1 RoundingLeftInStock)
{
    /// <summary>2: the rounding left in the stock is part of the stored amounts. Format 1 lacks it and is refused, never read as zero.</summary>
    public const int CurrentFormat = 2;
    public const string UnsupportedFormat = "inventory_shipment_cost_completion_format_unsupported";

    public static StoredShipmentCostCompletion Read(string json, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize<StoredShipmentCostCompletion>(json, options) is { FormatVersion: CurrentFormat, RoundingLeftInStock: not null } stored
            ? stored : throw new InventoryStoreException(UnsupportedFormat, "Sevk maliyeti kaydı bu sürümün okuyabildiği biçimde değil.");
}

public sealed partial class InventoryDbContext
{
    internal const string ShipmentCostCompletionCheck =
        "[UnitCostPerKg] >= 0 AND ISJSON([ResultJson], OBJECT) = 1 AND LEN([CompletedBy]) > 0 AND DATEPART(TZOFFSET,[CompletedAtUtc]) = 0";

    internal DbSet<ShipmentCostCompletionRow> ShipmentCostCompletions => Set<ShipmentCostCompletionRow>();

    private void ConfigureShipmentCostCompletions(ModelBuilder modelBuilder)
    {
        var completion = modelBuilder.Entity<ShipmentCostCompletionRow>();
        completion.ToTable("ShipmentCostCompletions", Schema,
            table => table.HasCheckConstraint("CK_ShipmentCostCompletions_Values", ShipmentCostCompletionCheck));
        completion.HasKey(row => new { row.CompanyId, row.MovementId });
        completion.HasIndex(row => new { row.CompanyId, row.Id }).IsUnique();
        completion.Property(row => row.UnitCostPerKg).HasPrecision(18, 4);
        completion.Property(row => row.ResultJson).HasColumnType("nvarchar(max)");
        completion.Property(row => row.CompletedBy).HasMaxLength(128);
        completion.Property(row => row.CorrelationId).HasMaxLength(128);
        completion.HasOne<ShipmentCostBasisRow>().WithOne().HasForeignKey<ShipmentCostCompletionRow>(row => new { row.CompanyId, row.MovementId })
            .OnDelete(DeleteBehavior.Restrict);
        completion.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
