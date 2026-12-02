using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingDbContext
{
    private void ConfigureUnorderedCommercialReviews(ModelBuilder builder)
    {
        var review = builder.Entity<PurchaseUnorderedCommercialReviewRow>();
        review.ToTable("UnorderedCommercialReviews", Schema, table =>
        {
            table.HasCheckConstraint("CK_UnorderedCommercialReviews_Identity",
                "[CompanyId] <> " + EmptyGuid + " AND [ReviewId] <> " + EmptyGuid
                + " AND [InvoiceId] <> " + EmptyGuid + " AND [InvoiceLineId] <> " + EmptyGuid
                + " AND [AcceptanceId] <> " + EmptyGuid + " AND [AcceptanceLineId] <> " + EmptyGuid
                + " AND [InvoiceVersion] > 0 AND [AcceptanceVersion] > 0");
            table.HasCheckConstraint("CK_UnorderedCommercialReviews_Record",
                "ISJSON([RecordJson]) = 1 AND LEN([RecordHash]) = 64 AND LEN([KeyHash]) = 64"
                + " AND LEN([RequestHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
        });
        review.HasKey(x => new { x.CompanyId, x.ReviewId });
        review.HasIndex(x => new { x.CompanyId, x.KeyHash }).IsUnique();
        review.HasIndex(x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.InvoiceVersion,
            x.AcceptanceId, x.AcceptanceLineId, x.AcceptanceVersion }).IsUnique();
        review.Property(x => x.RecordJson).HasColumnType("nvarchar(max)");
        review.Property(x => x.RecordHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        review.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        review.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        review.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        review.Property(x => x.CorrelationId).HasMaxLength(128);
        review.HasOne<PurchaseIncomingInvoiceRevisionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InvoiceId, Version = x.InvoiceVersion })
            .OnDelete(DeleteBehavior.Restrict);
        review.HasOne<PurchaseUnorderedPhysicalReceiptRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId })
            .OnDelete(DeleteBehavior.Restrict);
        review.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void GuardUnorderedCommercialReviews()
    {
        foreach (var entry in ChangeTracker.Entries<PurchaseUnorderedCommercialReviewRow>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Siparişsiz alış ticari kontrol geçmişi değiştirilemez.");
            if (entry.State == EntityState.Added)
                _ = PurchaseUnorderedCommercialReviewServiceV1.Restore(entry.Entity);
        }
    }
}
