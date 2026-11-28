using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseUnorderedServiceBindingPersistenceTests
{
    [Fact]
    public void AddPurchaseUnorderedServiceAndMaterialShares_Down_guards_all_protected_history_before_any_drop()
    {
        var migration = new GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations.AddPurchaseUnorderedServiceAndMaterialShares();
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52376", guard, StringComparison.Ordinal);
        Assert.Contains("UPDLOCK, HOLDLOCK", guard, StringComparison.Ordinal);
        Assert.Contains("[purchasing].[UnorderedServiceControls]", guard, StringComparison.Ordinal);
        Assert.Contains("[purchasing].[InvoiceUnorderedServiceBindings]", guard, StringComparison.Ordinal);
        Assert.Contains("[purchasing].[InvoiceUnorderedMaterialShareBindings]", guard, StringComparison.Ordinal);
        Assert.DoesNotContain(migration.UpOperations, x => x is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
    }

    [Fact]
    public void Service_quantity_claim_uses_real_occurrence_and_reusable_control_without_fake_order_or_stock_FK()
    {
        using var db = Database(); var model = db.GetService<IDesignTimeModel>().Model;
        var claim = model.FindEntityType(typeof(PurchaseInvoiceUnorderedServiceBindingRow))!;
        Assert.Equal(new[] { "CompanyId", "InvoiceId", "InvoiceLineId", "AcceptanceId", "AcceptanceLineId" }, claim.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Contains(claim.GetIndexes(), x => !x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "AcceptanceId", "AcceptanceLineId"]));
        Assert.DoesNotContain(claim.GetIndexes(), x => x.IsUnique && x.Properties.Any(p => p.Name == "ControlId"));
        Assert.Contains(claim.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedAcceptanceRow));
        Assert.Contains(claim.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedServiceControlRow));
        Assert.Contains(claim.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseIncomingInvoiceRevisionRow));
        Assert.DoesNotContain(claim.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseOrderLineRow)
            || x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedPhysicalReceiptRow));
        Assert.All(claim.GetForeignKeys(), x => { Assert.Equal("CompanyId", x.Properties[0].Name); Assert.Equal(DeleteBehavior.Restrict, x.DeleteBehavior); });
        Assert.Single(claim.GetDeclaredQueryFilters());
        var control = model.FindEntityType(typeof(PurchaseUnorderedServiceControlRow))!;
        Assert.DoesNotContain(control.GetProperties(), x => x.Name.Contains("Invoice", StringComparison.Ordinal));
        Assert.Contains(control.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedAcceptanceRow));
        var material = model.FindEntityType(typeof(PurchaseInvoiceUnorderedReceiptBindingRow))!;
        Assert.Contains(material.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "AcceptanceId", "AcceptanceLineId"]));
        Assert.Contains(material.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedPhysicalReceiptRow));
        var ordered = model.FindEntityType(typeof(PurchaseInvoiceReceiptBindingRow))!;
        Assert.Contains(ordered.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseOrderLineRow));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Retained_service_quantity_claim_cannot_be_modified_or_deleted(bool delete)
    {
        using var db = Database(); var row = new PurchaseInvoiceUnorderedServiceBindingRow { CompanyId = Company,
            InvoiceId = Guid.NewGuid(), InvoiceLineId = Guid.NewGuid(), AcceptanceId = Guid.NewGuid(), AcceptanceLineId = Guid.NewGuid() };
        db.Attach(row); if (delete) db.Remove(row); else row.Quantity = 1m;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Retained_service_control_cannot_be_modified_or_deleted(bool delete)
    {
        using var db = Database(); var row = new PurchaseUnorderedServiceControlRow { CompanyId = Company, ControlId = Guid.NewGuid() };
        db.Attach(row); if (delete) db.Remove(row); else row.ActorId = "changed";
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Fact]
    public void Service_claim_tenant_is_not_accepted_from_a_foreign_company()
    {
        using var db = Database(); db.Add(new PurchaseInvoiceUnorderedServiceBindingRow { CompanyId = Guid.NewGuid(),
            InvoiceId = Guid.NewGuid(), InvoiceLineId = Guid.NewGuid(), AcceptanceId = Guid.NewGuid(), AcceptanceLineId = Guid.NewGuid(),
            ControlId = Guid.NewGuid(), SourceInvoiceVersion = 1, AcceptanceVersion = 1, Quantity = 1m, ControlSha256 = new string('a', 64) });
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }
    private static readonly Guid Company = Guid.Parse("39e44a13-1111-4111-8111-000000000001");
    private static PurchasingDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
