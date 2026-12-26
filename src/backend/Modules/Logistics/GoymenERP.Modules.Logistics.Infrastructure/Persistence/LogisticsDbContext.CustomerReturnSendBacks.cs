using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

public sealed partial class LogisticsDbContext
{
    internal const string CustomerReturnSendBackStateCheck = "([Status] = 1 AND [Version] = 1 AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL "
        + "AND [CancellationReason] IS NULL AND [CancelKeyHash] IS NULL AND [CancelRequestHash] IS NULL AND [CancelCorrelationId] IS NULL) "
        + "OR ([Status] = 2 AND [Version] = 2 AND [CancelledBy] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL AND [CancellationReason] IS NOT NULL "
        + "AND [CancelKeyHash] IS NOT NULL AND [CancelRequestHash] IS NOT NULL AND [CancelCorrelationId] IS NOT NULL)";

    private void ConfigureCustomerReturnSendBacks(ModelBuilder modelBuilder)
    {
        var item = modelBuilder.Entity<CustomerReturnSendBackRow>();
        item.ToTable("CustomerReturnSendBacks", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerReturnSendBacks_Quantity",
                "[QuantityUnit] IN (1, 2) AND [Quantity] > 0 AND ([PieceCount] IS NULL OR [PieceCount] > 0) "
                + "AND ([MeasuredKg] IS NULL OR ([QuantityUnit] = 2 AND [MeasuredKg] > 0))");
            table.HasCheckConstraint("CK_CustomerReturnSendBacks_State", CustomerReturnSendBackStateCheck);
            table.HasCheckConstraint("CK_CustomerReturnSendBacks_Actors", "LEN([Reason]) > 0 AND LEN([RecordedBy]) > 0");
        });
        item.HasKey(x => new { x.CompanyId, x.SendBackId });
        item.Property(x => x.Version).IsConcurrencyToken();
        item.Property(x => x.RowVersion).IsRowVersion();
        item.Property(x => x.Quantity).HasPrecision(18, 3);
        item.Property(x => x.MeasuredKg).HasPrecision(18, 3);
        item.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        item.Property(x => x.CancellationReason).HasMaxLength(1000);
        item.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        item.Property(x => x.CancelledBy).HasMaxLength(128);
        item.Property(x => x.CreateKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        item.Property(x => x.CancelKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        item.Property(x => x.CreateRequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        item.Property(x => x.CancelRequestHash).HasMaxLength(64).IsUnicode(false);
        item.Property(x => x.CreateCorrelationId).HasMaxLength(128).IsRequired();
        item.Property(x => x.CancelCorrelationId).HasMaxLength(128);
        item.HasIndex(x => new { x.CompanyId, x.CreateKeyHash }).IsUnique().HasDatabaseName("UX_CustomerReturnSendBacks_CreateKey");
        item.HasIndex(x => new { x.CompanyId, x.CancelKeyHash }).IsUnique().HasFilter("[CancelKeyHash] IS NOT NULL")
            .HasDatabaseName("UX_CustomerReturnSendBacks_CancelKey");
        item.HasIndex(x => new { x.CompanyId, x.CustomerReturnId }).HasDatabaseName("IX_CustomerReturnSendBacks_Return");
        item.HasOne<CustomerReturnRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CustomerReturnId }).OnDelete(DeleteBehavior.Restrict);
        item.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
