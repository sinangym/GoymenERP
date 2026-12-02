using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingDbContext
{
    internal DbSet<PurchaseUnorderedPhysicalReceiptRow> UnorderedPhysicalReceipts => Set<PurchaseUnorderedPhysicalReceiptRow>();
    internal DbSet<PurchaseUnorderedPhysicalReceiptAttemptRow> UnorderedPhysicalReceiptAttempts => Set<PurchaseUnorderedPhysicalReceiptAttemptRow>();

    private void ConfigureUnorderedPhysicalReceipts(ModelBuilder builder)
    {
        var receipt = builder.Entity<PurchaseUnorderedPhysicalReceiptRow>();
        receipt.ToTable("UnorderedPhysicalReceipts", Schema, table =>
        {
            table.HasCheckConstraint("CK_UnorderedPhysicalReceipts_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceLineId] <> '00000000-0000-0000-0000-000000000000' AND [ReceiptId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_UnorderedPhysicalReceipts_Record", "ISJSON([RecordJson]) = 1 AND LEN([RecordHash]) = 64");
        });
        receipt.HasKey(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId });
        receipt.HasIndex(x => new { x.CompanyId, x.ReceiptId }).IsUnique();
        receipt.Property(x => x.RecordJson).HasColumnType("nvarchar(max)");
        receipt.Property(x => x.RecordHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        receipt.HasOne<PurchaseUnorderedAcceptanceRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId }).OnDelete(DeleteBehavior.Restrict);
        receipt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
        var attempt = builder.Entity<PurchaseUnorderedPhysicalReceiptAttemptRow>();
        attempt.ToTable("UnorderedPhysicalReceiptAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_UnorderedPhysicalReceiptAttempts_Record", "LEN([KeyHash]) = 64 AND LEN([RequestHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
        });
        attempt.HasKey(x => new { x.CompanyId, x.KeyHash });
        attempt.HasIndex(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId }).IsUnique();
        attempt.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        attempt.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        attempt.Property(x => x.CorrelationId).HasMaxLength(128);
        attempt.HasOne<PurchaseUnorderedPhysicalReceiptRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId }).OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void GuardUnorderedPhysicalReceipts()
    {
        foreach (var entry in ChangeTracker.Entries<PurchaseUnorderedPhysicalReceiptRow>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted) throw new InvalidOperationException("Siparişsiz fiziksel kabul makbuzu değiştirilemez.");
            if (entry.State == EntityState.Added) _ = PurchaseUnorderedPhysicalReceiptStoreV1.Restore(entry.Entity);
        }
        foreach (var entry in ChangeTracker.Entries<PurchaseUnorderedPhysicalReceiptAttemptRow>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted) throw new InvalidOperationException("Siparişsiz fiziksel kabul anahtarı değiştirilemez.");
            if (entry.State == EntityState.Added && (entry.Entity.CompanyId == Guid.Empty || entry.Entity.KeyHash.Length != 64
                || entry.Entity.RequestHash.Length != 64 || string.IsNullOrWhiteSpace(entry.Entity.ActorId)
                || string.IsNullOrWhiteSpace(entry.Entity.CorrelationId))) throw new InvalidOperationException("Siparişsiz fiziksel kabul anahtarı geçersiz.");
        }
    }
}

internal sealed class PurchaseUnorderedPhysicalReceiptRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid AcceptanceId { get; set; }
    public Guid AcceptanceLineId { get; set; }
    public Guid ReceiptId { get; set; }
    public string RecordJson { get; set; } = "";
    public string RecordHash { get; set; } = "";
}
internal sealed class PurchaseUnorderedPhysicalReceiptAttemptRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public string KeyHash { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public Guid AcceptanceId { get; set; }
    public Guid AcceptanceLineId { get; set; }
    public string ActorId { get; set; } = "";
    public string CorrelationId { get; set; } = "";
}
