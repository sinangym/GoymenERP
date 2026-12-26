using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Inventory.UnitTests;

public sealed class InventoryPurchaseInvoiceCostPersistenceModelTests
{
    [Fact]
    public void The_cost_source_migration_refuses_provenance_loss_and_protects_both_immutable_tables()
    {
        var migration = new AddPurchaseInvoiceCostApplications();
        var down = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51926", down.Sql, StringComparison.Ordinal);
        Assert.Contains("[inventory].[PurchaseInvoiceCostApplications]", down.Sql, StringComparison.Ordinal);
        Assert.Contains("[inventory].[PurchaseInvoiceReceiptCostEffects]", down.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        var immutable = migration.UpOperations.OfType<SqlOperation>().ToArray();
        Assert.Equal(2, immutable.Length);
        Assert.Contains(immutable, operation => operation.Sql.Contains("THROW 51927", StringComparison.Ordinal));
        Assert.Contains(immutable, operation => operation.Sql.Contains("THROW 51928", StringComparison.Ordinal));
        Assert.All(immutable, operation => Assert.Contains("AFTER UPDATE, DELETE", operation.Sql, StringComparison.Ordinal));
        using var db = Context();
        var model = db.GetService<IDesignTimeModel>().Model;
        var source = model.FindEntityType(typeof(PurchaseInvoiceCostApplicationRow))!;
        Assert.Equal(InventoryDbContext.PurchaseInvoiceCostApplicationSourceCheck,
            source.GetCheckConstraints().Single(check => check.Name == "CK_PurchaseInvoiceCostApplications_Source").Sql);
        Assert.Equal(InventoryDbContext.PurchaseInvoiceCostApplicationEnvelopeCheck,
            source.GetCheckConstraints().Single(check => check.Name == "CK_PurchaseInvoiceCostApplications_Envelope").Sql);
        var effect = model.FindEntityType(typeof(PurchaseInvoiceReceiptCostEffectRow))!;
        Assert.Equal(InventoryDbContext.PurchaseInvoiceReceiptCostEffectSourceCheck,
            effect.GetCheckConstraints().Single(check => check.Name == "CK_PurchaseInvoiceReceiptCostEffects_Source").Sql);
        Assert.Equal(InventoryDbContext.PurchaseInvoiceReceiptCostEffectQuantityCheck,
            effect.GetCheckConstraints().Single(check => check.Name == "CK_PurchaseInvoiceReceiptCostEffects_Quantity").Sql);
    }

    [Fact]
    public void The_invoice_receipt_and_acceptance_ranges_are_company_scoped_and_unique()
    {
        using var db = Context();
        foreach (var type in new[] { typeof(PurchaseInvoiceCostApplicationRow), typeof(PurchaseInvoiceReceiptCostEffectRow) })
        {
            var entity = db.Model.FindEntityType(type)!;
            Assert.Equal("inventory", entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
            Assert.Equal("CompanyId", entity.FindPrimaryKey()!.Properties[0].Name);
            Assert.All(entity.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
        }
        var application = db.Model.FindEntityType(typeof(PurchaseInvoiceCostApplicationRow))!;
        Assert.Contains(application.GetIndexes(), index => index.IsUnique && index.Properties.Select(p => p.Name)
            .SequenceEqual(["CompanyId", "InvoiceId"]));
        var effect = db.Model.FindEntityType(typeof(PurchaseInvoiceReceiptCostEffectRow))!;
        Assert.Contains(effect.GetIndexes(), index => index.IsUnique && index.Properties.Select(p => p.Name)
            .SequenceEqual(["CompanyId", "AcceptanceId", "SourceEventId", "InvoiceLineId", "MovementId", "MovementLineNumber"]));
        Assert.Equal(new[] { "CompanyId", "SourceEventId", "AcceptanceId", "InvoiceLineId", "MovementId", "MovementLineNumber" },
            effect.FindPrimaryKey()!.Properties.Select(x => x.Name));
    }

    [Fact]
    public void A_recorded_cost_application_cannot_be_rewritten_or_deleted_even_before_SQL_is_opened()
    {
        using var db = Context();
        var company = new Guid("11000000-0000-0000-0000-000000000001");
        var row = new PurchaseInvoiceCostApplicationRow { CompanyId = company, SourceEventId = Guid.NewGuid(), ResultJson = "{}" };
        db.Attach(row); row.ResultJson = "{\"changed\":true}";
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        db.ChangeTracker.Clear(); db.Attach(row); db.Remove(row);
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Fact]
    public void An_acceptance_cost_effect_of_another_company_is_rejected_before_SQL_is_opened()
    {
        using var db = Context();
        db.PurchaseInvoiceReceiptCostEffects.Add(new() { CompanyId = Guid.NewGuid(), SourceEventId = Guid.NewGuid(), AcceptanceId = Guid.NewGuid() });
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Fact]
    public void Distinct_invoice_line_cost_evidence_has_a_guarded_native_forward_migration_without_rewriting_history()
    {
        using var db = Context();
        Assert.False(db.Database.HasPendingModelChanges());
        var history = db.Database.GetMigrations().ToArray();
        Assert.Equal(new[] { "20261129150137_BindUnorderedBaseCostSharesToInvoiceLines", "20261129203930_BaseUnitTransferPhysicalLabelSplits" }, history.TakeLast(27).Take(2));
        Assert.EndsWith("_BindUnorderedBaseCostSharesToReceiptLines", history[^25], StringComparison.Ordinal);
        Assert.EndsWith("_AddInventoryOpeningBatches", history[^24], StringComparison.Ordinal);
        Assert.EndsWith("_AddOpeningCountPiecesAndBatchFacts", history[^23], StringComparison.Ordinal);
        Assert.EndsWith("_AddDefiniteShipmentReversalMovementKind", history[^22], StringComparison.Ordinal);
        Assert.EndsWith("_AddCustomerGoodsReceipts", history[^21], StringComparison.Ordinal);
        Assert.EndsWith("_AllowShipmentWeightResidue", history[^20], StringComparison.Ordinal);
        Assert.EndsWith("_AddWeighingDifferenceMovementKinds", history[^19], StringComparison.Ordinal);
        Assert.EndsWith("_AddShipmentCostBases", history[^18], StringComparison.Ordinal);
        Assert.EndsWith("_AddShipmentCostCompletions", history[^17], StringComparison.Ordinal);
        Assert.EndsWith("_AddShipmentShortfalls", history[^16], StringComparison.Ordinal);
        Assert.EndsWith("_AddTransferSubcontractOrder", history[^15], StringComparison.Ordinal);
        Assert.EndsWith("_AddPurchaseInvoiceCostReversals", history[^14], StringComparison.Ordinal);
        Assert.EndsWith("_AddTransferCoilExcesses", history[^13], StringComparison.Ordinal);
        Assert.EndsWith("_AddShipmentCostCorrections", history[^12], StringComparison.Ordinal);
        Assert.EndsWith("_AddCustomerReturnStocks", history[^11], StringComparison.Ordinal);
        Assert.EndsWith("_AddCustomerReturnSendBacks", history[^10], StringComparison.Ordinal);
        Assert.EndsWith("_AddSubcontractReturnReviews", history[^9], StringComparison.Ordinal);
        Assert.EndsWith("_AddOutputAccountClasses", history[^8], StringComparison.Ordinal);
        Assert.EndsWith("_KeepPurchaseInvoiceCostReversals", history[^7], StringComparison.Ordinal);
        Assert.EndsWith("_SeparateCostPoolsByClass", history[^6], StringComparison.Ordinal);
        Assert.EndsWith("_AddSubcontractProcessings", history[^5], StringComparison.Ordinal);
        Assert.EndsWith("_AddOutsideInvoiceShares", history[^4], StringComparison.Ordinal);
        Assert.EndsWith("_AddLateDifferenceEntries", history[^3], StringComparison.Ordinal);
        Assert.EndsWith("_AddLotTraces", history[^2], StringComparison.Ordinal);
        Assert.EndsWith("_AddSubcontractOwnerPermissions", history[^1], StringComparison.Ordinal);
        var migration = new BindUnorderedBaseCostSharesToInvoiceLines();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52492", guard);
        Assert.Contains("GROUP BY [CompanyId], [SourceEventId], [AcceptanceId]", guard);
        Assert.Contains("UPDLOCK, HOLDLOCK", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Equal(new[] { "CompanyId", "SourceEventId", "AcceptanceId", "InvoiceLineId" },
            Assert.Single(migration.UpOperations.OfType<AddPrimaryKeyOperation>()).Columns);

        var physical = new BindUnorderedBaseCostSharesToReceiptLines();
        Assert.Empty(physical.UpOperations.OfType<SqlOperation>());
        Assert.Empty(physical.UpOperations.OfType<AddColumnOperation>());
        Assert.Empty(physical.UpOperations.OfType<AlterColumnOperation>());
        var physicalGuard = Assert.IsType<SqlOperation>(physical.DownOperations[0]).Sql;
        Assert.Contains("THROW 52539", physicalGuard);
        Assert.Contains("GROUP BY [CompanyId], [SourceEventId], [AcceptanceId], [InvoiceLineId]", physicalGuard);
        Assert.Contains("UPDLOCK, HOLDLOCK", physicalGuard);
        Assert.Single(physical.DownOperations.OfType<SqlOperation>());
        Assert.Equal(new[] { "CompanyId", "SourceEventId", "AcceptanceId", "InvoiceLineId", "MovementId", "MovementLineNumber" },
            Assert.Single(physical.UpOperations.OfType<AddPrimaryKeyOperation>()).Columns);
    }

    private static InventoryDbContext Context()
    {
        var company = new CompanyContext(); company.Set(new("11000000-0000-0000-0000-000000000001"));
        return new(new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
