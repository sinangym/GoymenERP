using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseUnorderedServiceBindingPersistenceTests
{
    [Fact]
    public void Material_share_claim_retains_genuine_physical_receipt_FK_and_company_range_without_rewriting_whole_history()
    {
        using var db = Database(); var model = db.GetService<IDesignTimeModel>().Model;
        var share = model.FindEntityType(typeof(PurchaseInvoiceUnorderedMaterialShareBindingRow))!;
        Assert.Equal(new[] { "CompanyId", "InvoiceId", "InvoiceLineId", "AcceptanceId", "AcceptanceLineId" }, share.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Contains(share.GetIndexes(), x => !x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "AcceptanceId", "AcceptanceLineId"]));
        Assert.Contains(share.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedPhysicalReceiptRow));
        Assert.Contains(share.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedCommercialReviewRow));
        Assert.Contains(share.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseIncomingInvoiceRevisionRow));
        Assert.All(share.GetForeignKeys(), x => { Assert.Equal("CompanyId", x.Properties[0].Name); Assert.Equal(DeleteBehavior.Restrict, x.DeleteBehavior); });
        Assert.Single(share.GetDeclaredQueryFilters());
        var whole = model.FindEntityType(typeof(PurchaseInvoiceUnorderedReceiptBindingRow))!;
        Assert.Contains(whole.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "AcceptanceId", "AcceptanceLineId"]));
        Assert.Contains(whole.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedPhysicalReceiptRow));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Material_quantity_share_history_cannot_be_modified_or_deleted(bool delete)
    {
        using var db = Database(); var row = new PurchaseInvoiceUnorderedMaterialShareBindingRow { CompanyId = Company,
            InvoiceId = Guid.NewGuid(), InvoiceLineId = Guid.NewGuid(), AcceptanceId = Guid.NewGuid(), AcceptanceLineId = Guid.NewGuid() };
        db.Attach(row); if (delete) db.Remove(row); else row.Quantity = 1m;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }
}
