using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;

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
    [Fact]
    public void Migration_creates_only_native_binding_history_and_guards_it_before_down_drop()
    {
        var migration = new AddUnorderedInvoiceReceiptBindings();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Equal("purchasing", table.Schema);
        Assert.Equal("InvoiceUnorderedReceiptBindings", table.Name);
        Assert.Equal(new[] { "CompanyId", "InvoiceId", "InvoiceLineId" }, table.PrimaryKey!.Columns);
        Assert.Equal(4, table.ForeignKeys.Count);
        Assert.All(table.ForeignKeys, foreignKey =>
        {
            Assert.Equal("CompanyId", foreignKey.Columns[0]);
            Assert.Equal(Microsoft.EntityFrameworkCore.Migrations.ReferentialAction.Restrict, foreignKey.OnDelete);
        });
        Assert.Equal(3, migration.UpOperations.OfType<CreateIndexOperation>().Count());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains("[purchasing].[InvoiceUnorderedReceiptBindings] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("THROW 52373", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("requires a forward fix", guard.Sql, StringComparison.Ordinal);
        var drop = Assert.IsType<DropTableOperation>(Assert.Single(migration.DownOperations.Skip(1)));
        Assert.Equal(table.Name, drop.Name);
        Assert.Equal(table.Schema, drop.Schema);
    }

    [Fact]
    public void Native_binding_model_matches_generated_snapshot()
    {
        using var db = Database();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(new[]
        {
            "20261128200729_AddUnorderedInvoiceReceiptBindings",
            "20261128215848_AddPurchaseUnorderedServiceAndMaterialShares",
            "20261130014746_RetainPurchaseSupplierConfirmations",
            "20261209225330_AddPurchaseServiceProductLines",
            "20261210132011_RecordInvoicedServiceQuantitiesOnClosureAndCancel",
            "20261214125451_AddPurchaseOrderRejection", "20261222125825_AddGoodsReceiptOverdelivery", "20261222145746_AddSupplierReturnInvoices", "20261223050344_AddPurchaseOrderLineApprovals", "20261223092813_AddPurchaseOrderServiceLineApprovals", "20261223105749_AddPurchaseInvoiceClosure", "20261223182208_AddInvoiceWeightSteps", "20261223200245_AddReceiptAdjustmentWeights", "20261223234821_AddOrderJointClosures", "20261224011232_AddPurchaseInvoiceCorrection", "20261224015842_AddPurchaseCertificateRequests", "20261224041045_AddPurchaseReceiptCostClass", "20261224053406_AddOrderRevisions", "20261224084346_AddSupplierReturnShares",
        }, db.Database.GetMigrations().TakeLast(19));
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
