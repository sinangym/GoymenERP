using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

internal enum StockCostClassChangeKind
{
    PurposeChange = 1,
    Correction = 2,
    FirstClass = 3,
}

/// <summary>Goods went from the average of one class to that of another (URT-D128); never changed, never deleted.</summary>
internal sealed class StockCostClassChangeRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public int Kind { get; set; }
    public Guid ProductId { get; set; }
    public Guid LocationId { get; set; }
    public int FromClass { get; set; }
    public int ToClass { get; set; }
    public decimal QuantityKg { get; set; }
    /// <summary>What each average gave and got, per currency (<see cref="StoredStockCostClassMove"/>).</summary>
    public string MovesJson { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

internal sealed class StockCostClassChangeLabelRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid ChangeId { get; set; }
    public Guid LabelId { get; set; }
}

/// <param name="Kilograms">With a cost; the same in both averages.</param>
/// <param name="ValueOut">Signed: how the value of the first pool changed.</param>
/// <param name="ValueIn">Signed: how the value of the second pool changed.</param>
internal sealed record StoredStockCostClassMove(Guid CurrencyId, InventoryExactCostRatioV1 Kilograms, InventoryExactCostRatioV1 ValueOut,
    InventoryExactCostRatioV1 ValueIn, long VersionOut, long VersionIn);

public sealed partial class InventoryDbContext
{
    internal const string StockCostClassChangeCheck = "[Kind] IN (1, 2, 3) AND [FromClass] BETWEEN 0 AND 4 AND [ToClass] BETWEEN 1 AND 4 AND [FromClass] <> [ToClass] "
        + "AND (([Kind] = 2 AND [FromClass] <> 0) OR ([Kind] = 3 AND [FromClass] = 0) OR ([Kind] = 1 AND [FromClass] IN (1, 2) AND [ToClass] IN (1, 2) AND [QuantityKg] > 0)) AND [QuantityKg] >= 0 AND ISJSON([MovesJson], ARRAY) = 1 "
        + "AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0";

    internal DbSet<StockCostClassChangeRow> StockCostClassChanges => Set<StockCostClassChangeRow>();

    internal DbSet<StockCostClassChangeLabelRow> StockCostClassChangeLabels => Set<StockCostClassChangeLabelRow>();

    private void ConfigureStockCostClassChanges(ModelBuilder modelBuilder)
    {
        var change = modelBuilder.Entity<StockCostClassChangeRow>();
        change.ToTable("StockCostClassChanges", Schema, table => table.HasCheckConstraint("CK_StockCostClassChanges_State", StockCostClassChangeCheck));
        change.HasKey(row => new { row.CompanyId, row.Id });
        change.Property(row => row.QuantityKg).HasPrecision(18, 3);
        change.Property(row => row.MovesJson).HasColumnType("nvarchar(max)");
        change.Property(row => row.Reason).HasMaxLength(InventoryStockCostClassChangeApiV1.MaximumReasonLength);
        change.Property(row => row.RecordedBy).HasMaxLength(128);
        change.Property(row => row.CorrelationId).HasMaxLength(128);
        change.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);

        var label = modelBuilder.Entity<StockCostClassChangeLabelRow>();
        label.ToTable("StockCostClassChangeLabels", Schema);
        label.HasKey(row => new { row.CompanyId, row.ChangeId, row.LabelId });
        label.HasIndex(row => new { row.CompanyId, row.LabelId });
        label.HasOne<StockCostClassChangeRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.ChangeId }).OnDelete(DeleteBehavior.Restrict);
        LabelOf(label);
        label.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
