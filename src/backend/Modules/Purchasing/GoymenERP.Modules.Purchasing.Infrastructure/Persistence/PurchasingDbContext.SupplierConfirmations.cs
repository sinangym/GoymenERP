using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingDbContext
{
    private void ConfigureSupplierConfirmations(ModelBuilder builder)
    {
        var row = builder.Entity<PurchaseSupplierConfirmationRow>();
        row.ToTable("SupplierConfirmations", Schema, table => table.HasCheckConstraint("CK_SupplierConfirmations_Record",
            "[CompanyId] <> " + EmptyGuid + " AND [Id] <> " + EmptyGuid + " AND [OrderId] <> " + EmptyGuid
            + " AND [OrderVersion] > 0 AND ISJSON([RecordJson])=1 AND LEN([RecordHash])=64"
            + " AND LEN([KeyHash])=64 AND LEN([RequestHash])=64 AND LEN([ActorId])>0 AND LEN([CorrelationId])>0"));
        row.HasKey(value => new { value.CompanyId, value.Id });
        row.HasIndex(value => new { value.CompanyId, value.KeyHash }).IsUnique();
        row.HasIndex(value => new { value.CompanyId, value.OrderId, value.OrderVersion, value.Id });
        row.Property(value => value.RecordJson).HasColumnType("nvarchar(max)");
        foreach (var name in new[] { nameof(PurchaseSupplierConfirmationRow.RecordHash), nameof(PurchaseSupplierConfirmationRow.KeyHash), nameof(PurchaseSupplierConfirmationRow.RequestHash) })
            row.Property<string>(name).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        row.Property(value => value.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        row.Property(value => value.CorrelationId).HasMaxLength(128);
        row.HasOne<PurchaseOrderRow>().WithMany().HasForeignKey(value => new { value.CompanyId, Id = value.OrderId })
            .HasPrincipalKey(value => new { value.CompanyId, value.Id }).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(value => value.CompanyId == companyContext.CompanyId);
    }
    private void GuardSupplierConfirmations()
    {
        foreach (var entry in ChangeTracker.Entries<PurchaseSupplierConfirmationRow>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Supplier confirmation evidence is immutable.");
            if (entry.State == EntityState.Added) _ = PurchaseSupplierConfirmationServiceV1.Restore(entry.Entity);
        }
    }
}
