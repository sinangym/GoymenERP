using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingDbContext
{
    private void ConfigureUnorderedServiceControls(ModelBuilder builder)
    {
        var review = builder.Entity<PurchaseUnorderedServiceControlRow>();
        review.ToTable("UnorderedServiceControls", Schema, table => table.HasCheckConstraint("CK_UnorderedServiceControls_Source",
            "[CompanyId] <> " + EmptyGuid + " AND [ControlId] <> " + EmptyGuid + " AND [AcceptanceId] <> " + EmptyGuid + " AND [AcceptanceLineId] <> " + EmptyGuid
            + " AND [AcceptanceVersion] > 0 AND LEN([RecordHash]) = 64 AND ISJSON([RecordJson]) = 1"
            + " AND LEN([KeyHash]) = 64 AND LEN([RequestHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0"));
        review.HasKey(x => new { x.CompanyId, x.ControlId });
        review.HasIndex(x => new { x.CompanyId, x.KeyHash }).IsUnique();
        review.HasIndex(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId, x.AcceptanceVersion }).IsUnique();
        foreach (var name in new[] { nameof(PurchaseUnorderedServiceControlRow.KeyHash), nameof(PurchaseUnorderedServiceControlRow.RequestHash), nameof(PurchaseUnorderedServiceControlRow.RecordHash) })
            review.Property<string>(name).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        review.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        review.Property(x => x.CorrelationId).HasMaxLength(128);
        review.Property(x => x.RecordJson).HasColumnType("nvarchar(max)");
        review.HasOne<PurchaseUnorderedAcceptanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId }).OnDelete(DeleteBehavior.Restrict);
        review.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var claim = builder.Entity<PurchaseInvoiceUnorderedServiceBindingRow>();
        claim.ToTable("InvoiceUnorderedServiceBindings", Schema, table => table.HasCheckConstraint("CK_InvoiceUnorderedServiceBindings_Source",
            "[CompanyId] <> " + EmptyGuid + " AND [InvoiceId] <> " + EmptyGuid + " AND [InvoiceLineId] <> " + EmptyGuid
            + " AND [AcceptanceId] <> " + EmptyGuid + " AND [AcceptanceLineId] <> " + EmptyGuid + " AND [ControlId] <> " + EmptyGuid
            + " AND [SourceInvoiceVersion] > 0 AND [AcceptanceVersion] > 0 AND [Quantity] > 0 AND LEN([ControlSha256]) = 64"));
        claim.HasKey(x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.AcceptanceId, x.AcceptanceLineId });
        // Non-unique range key: every share is serialized against the same genuine occurrence, never its caller's remaining amount.
        claim.HasIndex(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId });
        claim.HasIndex(x => new { x.CompanyId, x.ControlId });
        claim.Property(x => x.Quantity).HasPrecision(24, 6);
        claim.Property(x => x.ControlSha256).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        claim.HasOne<PurchaseIncomingInvoiceRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.InvoiceId }).OnDelete(DeleteBehavior.Restrict);
        claim.HasOne<PurchaseIncomingInvoiceRevisionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InvoiceId, Version = x.SourceInvoiceVersion }).OnDelete(DeleteBehavior.Restrict);
        claim.HasOne<PurchaseUnorderedAcceptanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId }).OnDelete(DeleteBehavior.Restrict);
        claim.HasOne<PurchaseUnorderedServiceControlRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ControlId }).OnDelete(DeleteBehavior.Restrict);
        claim.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void GuardUnorderedServiceControls()
    {
        foreach (var entry in ChangeTracker.Entries<PurchaseUnorderedServiceControlRow>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("SipariÅŸsiz hizmet kontrol geÃ§miÅŸi deÄŸiÅŸtirilemez.");
            if (entry.State == EntityState.Added) _ = PurchaseUnorderedServiceControlServiceV1.Restore(entry.Entity);
        }
        foreach (var entry in ChangeTracker.Entries<PurchaseInvoiceUnorderedServiceBindingRow>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("SipariÅŸsiz hizmet miktar payÄ± geÃ§miÅŸi deÄŸiÅŸtirilemez.");
            if (entry.State == EntityState.Added && (entry.Entity.SourceInvoiceVersion < 1 || entry.Entity.AcceptanceVersion < 1
                || entry.Entity.Quantity <= 0 || entry.Entity.ControlSha256 is not { Length: 64 }
                || !entry.Entity.ControlSha256.All(char.IsAsciiHexDigit)))
                throw new InvalidOperationException("SipariÅŸsiz hizmet miktar payÄ± kanÄ±tÄ± geÃ§ersiz.");
        }
    }
}
