using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// Peşin sevk ödeme kapısı: one append-only row per definite cash shipment (<see cref="ShipmentCashUseKinds.Use"/>) and at most one
/// reversal per cancelled shipment (<see cref="ShipmentCashUseKinds.Reversal"/>). A use carries what the shipment took from the
/// customer's usable collections (<c>CoveredAmount</c>) and what became the customer's weighing difference debt
/// (<c>WeighingDebtAmount</c>); the vehicle's first definite line carries the whole vehicle, a later line only the change. A
/// reversal releases the cancelled shipment's own value (<c>ReleasedAmount</c>, never above what its vehicle still holds).
/// Amounts are VAT inclusive in the order currency. Rows are never updated or deleted; the Down refuses with THROW 52655.
/// </summary>
public sealed class ShipmentCashUseRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ShipmentId { get; set; }
    public int Kind { get; set; }
    public Guid LoadingInstructionId { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public decimal CoveredAmount { get; set; }
    public decimal WeighingDebtAmount { get; set; }
    public decimal ShipmentValueAmount { get; set; }
    public decimal ReleasedAmount { get; set; }
    public Guid? ReversesId { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string PermissionCode { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>
    /// inceleme N3 / P2-1: the SHA-256 (lower-case hex) of the request a use answered — the definite shipment line and its quantity and
    /// kilograms, the vehicle (loading instruction), customer, account and every line's order line, unit, planned and loaded quantity
    /// and kilograms (decimals normalized) — so a later call for the same shipment is the earlier decision only for the same request;
    /// required on a use, null on a reversal (CHECK).
    /// </summary>
    public string? VehicleHash { get; set; }
}

public static class ShipmentCashUseKinds
{
    public const int Use = 1;
    public const int Reversal = 2;
}

public sealed partial class SalesDbContext
{
    internal DbSet<ShipmentCashUseRow> ShipmentCashUses => Set<ShipmentCashUseRow>();

    internal const string ShipmentCashUseCheck =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ShipmentId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [LoadingInstructionId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [CoveredAmount] >= 0 AND [WeighingDebtAmount] >= 0 AND [ShipmentValueAmount] >= 0 AND [ReleasedAmount] >= 0 "
        + "AND (([Kind] = 1 AND [ReversesId] IS NULL AND [ReleasedAmount] = 0 AND [VehicleHash] IS NOT NULL AND LEN([VehicleHash]) = 64) "
        + "OR ([Kind] = 2 AND [ReversesId] IS NOT NULL AND [CoveredAmount] = 0 AND [WeighingDebtAmount] = 0 AND [VehicleHash] IS NULL))";

    private void ConfigureShipmentCashUses(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<ShipmentCashUseRow>();
        entity.ToTable("ShipmentCashUses", Schema, table => table.HasCheckConstraint("CK_ShipmentCashUses_Shape", ShipmentCashUseCheck));
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.HasIndex(x => new { x.CompanyId, x.ShipmentId, x.Kind }).IsUnique().HasDatabaseName("UX_ShipmentCashUses_Shipment");
        entity.HasIndex(x => new { x.CompanyId, x.CompanyAccountId }).HasDatabaseName("IX_ShipmentCashUses_Account");
        entity.HasIndex(x => new { x.CompanyId, x.LoadingInstructionId }).HasDatabaseName("IX_ShipmentCashUses_Instruction");
        foreach (var amount in new[] { nameof(ShipmentCashUseRow.CoveredAmount), nameof(ShipmentCashUseRow.WeighingDebtAmount),
                     nameof(ShipmentCashUseRow.ShipmentValueAmount), nameof(ShipmentCashUseRow.ReleasedAmount) })
        {
            entity.Property(amount).HasPrecision(38, 8);
        }

        entity.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.PermissionCode).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
        entity.Property(x => x.VehicleHash).HasMaxLength(64);
        entity.HasOne<ShipmentCashUseRow>().WithMany().HasForeignKey(x => x.ReversesId).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
