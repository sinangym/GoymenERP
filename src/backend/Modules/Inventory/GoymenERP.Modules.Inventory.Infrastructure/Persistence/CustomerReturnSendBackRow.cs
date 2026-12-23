using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Rejected goods sent back to the customer (step 1), and that sending cancelled (step 2); never changed, one row per step.</summary>
internal sealed class CustomerReturnSendBackRow : IInventoryTenantRow
{
    public const int Sent = 1;
    public const int Cancelled = 2;

    public Guid CompanyId { get; set; }
    public Guid SendBackId { get; set; }
    public int Step { get; set; }
    public Guid CustomerReturnId { get; set; }
    public Guid MovementId { get; set; }
    public decimal QuantityKg { get; set; }
    public int? PieceCount { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

public sealed partial class InventoryDbContext
{
    internal const string CustomerReturnSendBackCheck =
        "[Step] IN (1, 2) AND [QuantityKg] > 0 AND ([PieceCount] IS NULL OR [PieceCount] > 0) AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0";

    internal DbSet<CustomerReturnSendBackRow> CustomerReturnSendBacks => Set<CustomerReturnSendBackRow>();

    private void ConfigureCustomerReturnSendBacks(ModelBuilder modelBuilder)
    {
        var row = modelBuilder.Entity<CustomerReturnSendBackRow>();
        row.ToTable("CustomerReturnSendBacks", Schema, table => table.HasCheckConstraint("CK_CustomerReturnSendBacks_Values", CustomerReturnSendBackCheck));
        row.HasKey(item => new { item.CompanyId, item.SendBackId, item.Step });
        row.HasIndex(item => new { item.CompanyId, item.MovementId }).IsUnique();
        row.Property(item => item.QuantityKg).HasPrecision(18, 3);
        row.Property(item => item.RecordedBy).HasMaxLength(128);
        row.Property(item => item.CorrelationId).HasMaxLength(128);
        row.HasOne<CustomerReturnStockRow>().WithMany().HasForeignKey(item => new { item.CompanyId, item.CustomerReturnId })
            .OnDelete(DeleteBehavior.Restrict);
        row.HasOne<MovementRow>().WithMany().HasForeignKey(item => new { item.CompanyId, item.MovementId })
            .HasPrincipalKey(item => new { item.CompanyId, item.Id }).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(item => item.CompanyId == companyContext.CompanyId);
    }
}
