using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace GoymenERP.Purchasing.UnitTests;

public sealed class PurchaseUnorderedInvoiceBindingPersistenceTests
{
    [Fact]
    public void Whole_receipt_claim_preserves_company_scoped_real_source_foreign_keys_without_weakening_PO_bindings()
    {
        using var db = Database(); var model = db.GetService<IDesignTimeModel>().Model;
        var binding = model.FindEntityType(typeof(PurchaseInvoiceUnorderedReceiptBindingRow))!;
        Assert.Equal(new[] { "CompanyId", "InvoiceId", "InvoiceLineId" }, binding.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Contains(binding.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "AcceptanceId", "AcceptanceLineId"]));
        Assert.Contains(binding.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "ReviewId"]));
        Assert.Contains(binding.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedCommercialReviewRow));
        Assert.Contains(binding.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedPhysicalReceiptRow));
        Assert.Contains(binding.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseIncomingInvoiceRevisionRow));
        Assert.All(binding.GetForeignKeys(), x => Assert.Equal("CompanyId", x.Properties[0].Name));
        Assert.All(binding.GetForeignKeys(), x => Assert.Equal(DeleteBehavior.Restrict, x.DeleteBehavior));
        Assert.Single(binding.GetDeclaredQueryFilters());
        var ordered = model.FindEntityType(typeof(PurchaseInvoiceReceiptBindingRow))!;
        Assert.Contains(ordered.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseOrderLineRow));
        Assert.Contains(ordered.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseAcceptanceRow));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Claim_history_cannot_be_modified_or_deleted(bool deleted)
    {
        using var db = Database();
        var row = new PurchaseInvoiceUnorderedReceiptBindingRow { CompanyId = Company, InvoiceId = Guid.NewGuid(), InvoiceLineId = Guid.NewGuid() };
        db.Attach(row); if (deleted) db.Remove(row); else row.Quantity = 2m;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }
    private static readonly Guid Company = Guid.Parse("39e44a13-1111-4111-8111-000000000001");
    private static PurchasingDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
