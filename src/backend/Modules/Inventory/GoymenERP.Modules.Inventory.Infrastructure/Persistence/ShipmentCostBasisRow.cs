using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// The stock a shipment without a cost in Turkish lira left behind and took from, written once with the shipment and never changed:
/// it cannot be rebuilt later. Exactly one of <see cref="BasisJson"/> and <see cref="ManualReason"/> is set.
/// </summary>
internal sealed class ShipmentCostBasisRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid MovementId { get; set; }
    public Guid? WeighingEntryMovementId { get; set; }
    public decimal WeighingEntryKg { get; set; }
    public string? BasisJson { get; set; }
    public string? ManualReason { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>The stored form of <see cref="ShipmentCostBasis"/>.</summary>
internal sealed record StoredShipmentCostBasis(int FormatVersion, decimal PhysicalKg, InventoryExactCostRatioV1 PricedKg,
    InventoryExactCostRatioV1 PricedValue, IReadOnlyList<StoredShipmentCostBasisPart> Unpriced)
{
    public const int CurrentFormat = 1;

    public ShipmentCostBasis ToBasis() => FormatVersion == CurrentFormat
        ? new(PhysicalKg, PricedKg.Value(), PricedValue.Value(),
            [.. Unpriced.Select(part => new ShipmentCostBasisPart(part.MovementId, part.LineNumber, part.UnpricedKg.Value()))])
        : throw new InvalidOperationException("The recorded shipment cost basis has an unknown format.");
}

/// <param name="UnpricedShare">The share of the whole entry that had no cost.</param>
/// <param name="CountedInvoiceEvents">The purchase invoices that had priced the rest of the entry; a later one prices this part.</param>
internal sealed record StoredShipmentCostBasisPart(Guid MovementId, int LineNumber, InventoryExactCostRatioV1 UnpricedKg,
    InventoryExactCostRatioV1 UnpricedShare, IReadOnlyList<Guid> CountedInvoiceEvents);

public sealed partial class InventoryDbContext
{
    internal static readonly string ShipmentCostBasisStateCheck =
        "(([BasisJson] IS NOT NULL AND ISJSON([BasisJson], OBJECT) = 1 AND [ManualReason] IS NULL) "
        + "OR ([BasisJson] IS NULL AND [ManualReason] IS NOT NULL AND LEN([ManualReason]) > 0)) "
        + "AND (([WeighingEntryMovementId] IS NULL AND [WeighingEntryKg] = 0) "
        + "OR ([WeighingEntryMovementId] IS NOT NULL AND [WeighingEntryKg] > 0)) AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0";

    internal DbSet<ShipmentCostBasisRow> ShipmentCostBases => Set<ShipmentCostBasisRow>();

    private void ConfigureShipmentCostBases(ModelBuilder modelBuilder)
    {
        var basis = modelBuilder.Entity<ShipmentCostBasisRow>();
        basis.ToTable("ShipmentCostBases", Schema, table => table.HasCheckConstraint("CK_ShipmentCostBases_State", ShipmentCostBasisStateCheck));
        basis.HasKey(row => new { row.CompanyId, row.MovementId });
        basis.Property(row => row.WeighingEntryKg).HasPrecision(18, 3);
        basis.Property(row => row.BasisJson).HasColumnType("nvarchar(max)");
        basis.Property(row => row.ManualReason).HasMaxLength(64).IsUnicode(false);
        MovementOf(basis);
        basis.HasOne<MovementRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.WeighingEntryMovementId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        basis.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
