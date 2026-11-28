using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingDbContext
{
    private void ConfigureUnorderedMaterialShareBindings(ModelBuilder builder)
    {
        var binding = builder.Entity<PurchaseInvoiceUnorderedMaterialShareBindingRow>();
        binding.ToTable("InvoiceUnorderedMaterialShareBindings", Schema, table =>
            table.HasCheckConstraint("CK_InvoiceUnorderedMaterialShareBindings_Source", "[CompanyId] <> " + EmptyGuid
                + " AND [InvoiceId] <> " + EmptyGuid + " AND [InvoiceLineId] <> " + EmptyGuid + " AND [ReviewId] <> " + EmptyGuid
                + " AND [AcceptanceId] <> " + EmptyGuid + " AND [AcceptanceLineId] <> " + EmptyGuid + " AND [ReceiptId] <> " + EmptyGuid
                + " AND [SourceInvoiceVersion] > 0 AND [AcceptanceVersion] > 0 AND [Quantity] > 0 AND LEN([ReviewSha256]) = 64"));
        binding.HasKey(x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.AcceptanceId, x.AcceptanceLineId });
        // The indexed genuine-acceptance range serializes partial claims with legacy whole claims.
        binding.HasIndex(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId });
        binding.HasIndex(x => new { x.CompanyId, x.ReviewId }).IsUnique();
        binding.Property(x => x.Quantity).HasPrecision(24, 6);
        binding.Property(x => x.ReviewSha256).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        binding.HasOne<PurchaseIncomingInvoiceRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.InvoiceId }).OnDelete(DeleteBehavior.Restrict);
        binding.HasOne<PurchaseIncomingInvoiceRevisionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InvoiceId, Version = x.SourceInvoiceVersion }).OnDelete(DeleteBehavior.Restrict);
        binding.HasOne<PurchaseUnorderedCommercialReviewRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReviewId }).OnDelete(DeleteBehavior.Restrict);
        binding.HasOne<PurchaseUnorderedPhysicalReceiptRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId }).OnDelete(DeleteBehavior.Restrict);
        binding.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void GuardUnorderedMaterialShareBindings()
    {
        foreach (var entry in ChangeTracker.Entries<PurchaseInvoiceUnorderedMaterialShareBindingRow>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Siparişsiz alış fatura-kabul eşleme geçmişi değiştirilemez.");
            if (entry.State == EntityState.Added && (entry.Entity.SourceInvoiceVersion < 1 || entry.Entity.AcceptanceVersion < 1
                || entry.Entity.Quantity <= 0 || entry.Entity.ReviewSha256.Length != 64
                || !entry.Entity.ReviewSha256.All(char.IsAsciiHexDigit)))
                throw new InvalidOperationException("Siparişsiz alış fatura-kabul eşleme kanıtı geçersiz.");
        }
    }
}
