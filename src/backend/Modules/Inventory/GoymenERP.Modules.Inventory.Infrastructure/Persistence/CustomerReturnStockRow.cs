using GoymenERP.Modules.Inventory.Domain.CustomerReturns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>SAT-D546: how much of one customer return waits, was accepted, was rejected and was sent back.</summary>
internal sealed class CustomerReturnStockRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid CustomerReturnId { get; set; }
    public Guid SourceShipmentId { get; set; }
    public Guid ReturnMovementId { get; set; }
    public Guid LabelId { get; set; }
    public decimal ReturnedKg { get; set; }
    public int? ReturnedPieces { get; set; }
    public decimal AcceptedKg { get; set; }
    public int? AcceptedPieces { get; set; }
    public decimal RejectedKg { get; set; }
    public int? RejectedPieces { get; set; }
    public decimal SentBackKg { get; set; }
    public int? SentBackPieces { get; set; }
    /// <summary>Whoever took the goods in.</summary>
    public string ReceivedBy { get; set; } = string.Empty;
    /// <summary>Whoever asked for the return, when the caller names them.</summary>
    public string? RequestedBy { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; }
    public long Version { get; set; }

    public CustomerReturnStock Stock
    {
        get => new(new(ReturnedKg, ReturnedPieces), new(AcceptedKg, AcceptedPieces), new(RejectedKg, RejectedPieces), new(SentBackKg, SentBackPieces));
        set
        {
            (AcceptedKg, AcceptedPieces) = (value.Accepted.Kilograms, value.Accepted.Pieces);
            (RejectedKg, RejectedPieces) = (value.Rejected.Kilograms, value.Rejected.Pieces);
            (SentBackKg, SentBackPieces) = (value.SentBack.Kilograms, value.SentBack.Pieces);
        }
    }
}

/// <summary>One decision about part of a return; never changed.</summary>
internal sealed class CustomerReturnStockDecisionRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public Guid CustomerReturnId { get; set; }
    public int Sequence { get; set; }
    public decimal AcceptedKg { get; set; }
    public int? AcceptedPieces { get; set; }
    public decimal RejectedKg { get; set; }
    public int? RejectedPieces { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid? ReleaseMovementId { get; set; }
    public string ReceivedBy { get; set; } = string.Empty;
    public string DecidedBy { get; set; } = string.Empty;
    public DateTimeOffset DecidedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

public sealed partial class InventoryDbContext
{
    internal const string CustomerReturnStockCheck =
        "[ReturnedKg] > 0 AND [AcceptedKg] >= 0 AND [SentBackKg] >= 0 AND [SentBackKg] <= [RejectedKg] AND [AcceptedKg] + [RejectedKg] <= [ReturnedKg] "
        + "AND [Version] >= 1 AND LEN([ReceivedBy]) > 0 AND (([ReturnedPieces] IS NULL AND [AcceptedPieces] IS NULL AND [RejectedPieces] IS NULL "
        + "AND [SentBackPieces] IS NULL) OR ([ReturnedPieces] IS NOT NULL AND [AcceptedPieces] IS NOT NULL AND [RejectedPieces] IS NOT NULL "
        + "AND [SentBackPieces] IS NOT NULL AND [AcceptedPieces] >= 0 AND [SentBackPieces] >= 0 AND [SentBackPieces] <= [RejectedPieces] "
        + "AND [AcceptedPieces] + [RejectedPieces] <= [ReturnedPieces]))";

    internal const string CustomerReturnStockDecisionCheck =
        "[Sequence] >= 1 AND [AcceptedKg] >= 0 AND [RejectedKg] >= 0 AND [AcceptedKg] + [RejectedKg] > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 "
        + "AND LEN([CorrelationId]) > 0 AND (([AcceptedKg] > 0 AND [ReleaseMovementId] IS NOT NULL) OR ([AcceptedKg] = 0 AND [ReleaseMovementId] IS NULL)) "
        + "AND LEN([DecidedBy]) > 0 AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ReceivedBy] COLLATE Latin1_General_100_BIN2";

    internal DbSet<CustomerReturnStockRow> CustomerReturnStocks => Set<CustomerReturnStockRow>();
    internal DbSet<CustomerReturnStockDecisionRow> CustomerReturnStockDecisions => Set<CustomerReturnStockDecisionRow>();

    private void ConfigureCustomerReturnStocks(ModelBuilder modelBuilder)
    {
        var stock = modelBuilder.Entity<CustomerReturnStockRow>();
        stock.ToTable("CustomerReturnStocks", Schema, table => table.HasCheckConstraint("CK_CustomerReturnStocks_Values", CustomerReturnStockCheck));
        stock.HasKey(row => new { row.CompanyId, row.CustomerReturnId });
        stock.HasIndex(row => new { row.CompanyId, row.ReturnMovementId }).IsUnique();
        stock.Property(row => row.ReturnedKg).HasPrecision(18, 3);
        stock.Property(row => row.AcceptedKg).HasPrecision(18, 3);
        stock.Property(row => row.RejectedKg).HasPrecision(18, 3);
        stock.Property(row => row.SentBackKg).HasPrecision(18, 3);
        stock.Property(row => row.ReceivedBy).HasMaxLength(128);
        stock.Property(row => row.RequestedBy).HasMaxLength(128);
        stock.Property(row => row.Version).IsConcurrencyToken();
        stock.Ignore(row => row.Stock);
        LabelOf(stock);
        stock.HasOne<MovementRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.ReturnMovementId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        stock.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);

        var decision = modelBuilder.Entity<CustomerReturnStockDecisionRow>();
        decision.ToTable("CustomerReturnStockDecisions", Schema,
            table => table.HasCheckConstraint("CK_CustomerReturnStockDecisions_Values", CustomerReturnStockDecisionCheck));
        decision.HasKey(row => new { row.CompanyId, row.Id });
        decision.HasIndex(row => new { row.CompanyId, row.CustomerReturnId, row.Sequence }).IsUnique();
        decision.Property(row => row.AcceptedKg).HasPrecision(18, 3);
        decision.Property(row => row.RejectedKg).HasPrecision(18, 3);
        decision.Property(row => row.Reason).HasMaxLength(1000);
        decision.Property(row => row.ReceivedBy).HasMaxLength(128);
        decision.Property(row => row.DecidedBy).HasMaxLength(128);
        decision.Property(row => row.CorrelationId).HasMaxLength(128);
        decision.HasOne<CustomerReturnStockRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.CustomerReturnId })
            .OnDelete(DeleteBehavior.Restrict);
        decision.HasOne<MovementRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.ReleaseMovementId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        decision.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
