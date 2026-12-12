using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingDbContext
{
    internal const string InvoiceServiceLineBindingSourceCheck = "[CompanyId] <> " + EmptyGuid + " AND [InvoiceId] <> " + EmptyGuid
        + " AND [InvoiceLineId] <> " + EmptyGuid + " AND [OrderId] <> " + EmptyGuid + " AND [OrderLineId] <> " + EmptyGuid
        + " AND [OrderVersion] > 0 AND [Quantity] > 0";

    /// <summary>B2c-2: invoice shares of service (HZM) order lines, which have no goods receipt.</summary>
    internal DbSet<PurchaseInvoiceServiceLineBindingRow> InvoiceServiceLineBindings => Set<PurchaseInvoiceServiceLineBindingRow>();

    private void ConfigureInvoiceServiceLineBindings(ModelBuilder builder)
    {
        var binding = builder.Entity<PurchaseInvoiceServiceLineBindingRow>();
        binding.ToTable("InvoiceServiceLineBindings", Schema, table =>
            table.HasCheckConstraint("CK_InvoiceServiceLineBindings_Source", InvoiceServiceLineBindingSourceCheck));
        binding.HasKey(x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.OrderId, x.OrderLineId });
        binding.HasIndex(x => new { x.CompanyId, x.OrderId, x.OrderLineId }).HasDatabaseName("IX_InvoiceServiceLineBindings_OrderLine");
        binding.Property(x => x.Quantity).HasPrecision(24, 6);
        binding.HasOne<PurchaseIncomingInvoiceRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.InvoiceId }).OnDelete(DeleteBehavior.Restrict);
        binding.HasOne<PurchaseOrderLineRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.OrderId, x.OrderLineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.OrderId, x.LineId }).OnDelete(DeleteBehavior.Restrict);
        binding.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void GuardInvoiceServiceLineBindings()
    {
        foreach (var entry in ChangeTracker.Entries<PurchaseInvoiceServiceLineBindingRow>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Hizmet satırı fatura eşleme geçmişi değiştirilemez.");
            if (entry.State == EntityState.Added && (entry.Entity.OrderVersion < 1 || entry.Entity.Quantity <= 0))
                throw new InvalidOperationException("Hizmet satırı fatura eşleme kanıtı geçersiz.");
        }
    }
}
