using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

public sealed class PurchaseSupplierConfirmationTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Native_confirmation_is_optional_AI_provenance_and_does_not_approve_or_mutate_the_order(bool ai)
    {
        var record = Record() with { DraftAnswerId = ai ? Guid.NewGuid() : null, DraftAnswerSha256 = ai ? new string('b', 64) : null };
        Assert.True(record.IsValid());
        Assert.False((record with { DraftAnswerId = null, DraftAnswerSha256 = new string('b', 64) }).IsValid());
        Assert.False((record with { DocumentSha256 = new string('A', 64) }).IsValid());
        Assert.False((record with { DocumentVersion = 0 }).IsValid());
        Assert.False((record with { OrderVersion = 0 }).IsValid());
        Assert.DoesNotContain("Approved", JsonSerializer.Serialize(record), StringComparison.Ordinal);
    }
    [Fact]
    public void Confirmation_history_keeps_native_company_order_and_idempotency_boundaries()
    {
        using var db = Database();
        var model = db.GetService<IDesignTimeModel>().Model;
        var row = model.FindEntityType(typeof(PurchaseSupplierConfirmationRow))!;
        Assert.Equal(new[] { "CompanyId", "Id" }, row.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Contains(row.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "KeyHash"]));
        Assert.Contains(row.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseOrderRow)
            && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "OrderId"]) && x.DeleteBehavior == DeleteBehavior.Restrict);
        Assert.Single(row.GetDeclaredQueryFilters());
        Assert.Null(row.FindProperty("Status"));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Confirmation_history_cannot_be_rewritten_or_removed(bool delete)
    {
        using var db = Database(); var row = Row(Record()); db.Attach(row);
        if (delete) db.Remove(row); else row.RecordJson = "{}";
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }
    [Theory]
    [InlineData("company")] [InlineData("order")] [InlineData("version")] [InlineData("actor")] [InlineData("hash")]
    public void Retained_receipt_restoration_refuses_every_broken_native_binding(string defect)
    {
        var row = Row(Record());
        switch (defect) { case "company": row.CompanyId = Guid.NewGuid(); break; case "order": row.OrderId = Guid.NewGuid(); break;
            case "version": row.OrderVersion++; break; case "actor": row.ActorId = "different"; break; default: row.RecordHash = new string('b', 64); break; }
        Assert.Throws<PurchasingServiceException>(() => PurchaseSupplierConfirmationServiceV1.Restore(row));
    }
    [Fact]
    public void Native_migration_matches_runtime_and_Down_checks_retained_history_before_the_first_destructive_operation()
    {
        using var db = Database();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(["20261130014746_RetainPurchaseSupplierConfirmations", "20261209225330_AddPurchaseServiceProductLines",
                "20261210132011_RecordInvoicedServiceQuantitiesOnClosureAndCancel", "20261214125451_AddPurchaseOrderRejection", "20261222125825_AddGoodsReceiptOverdelivery", "20261222145746_AddSupplierReturnInvoices", "20261223050344_AddPurchaseOrderLineApprovals", "20261223092813_AddPurchaseOrderServiceLineApprovals", "20261223105749_AddPurchaseInvoiceClosure", "20261223182208_AddInvoiceWeightSteps", "20261223200245_AddReceiptAdjustmentWeights", "20261223234821_AddOrderJointClosures", "20261224011232_AddPurchaseInvoiceCorrection", "20261224015842_AddPurchaseCertificateRequests", "20261224041045_AddPurchaseReceiptCostClass", "20261224053406_AddOrderRevisions", "20261224084346_AddSupplierReturnShares"], db.Database.GetMigrations().TakeLast(17));
        var migration = new RetainPurchaseSupplierConfirmations();
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
        Assert.Contains("THROW 52190", guard, StringComparison.Ordinal);
        Assert.Contains("[purchasing].[SupplierConfirmations]", guard, StringComparison.Ordinal);
        Assert.IsType<DropTableOperation>(migration.DownOperations[1]);
        Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
    }
    private static readonly Guid Company = Guid.Parse("af3b0000-0000-4000-8000-000000000001");
    private static PurchaseSupplierConfirmation Record() => new(Guid.NewGuid(), Company, Guid.NewGuid(), 7, Guid.NewGuid(), Guid.NewGuid(), 2,
        new string('a', 64), null, null, "SENTETIK-human", DateTimeOffset.UnixEpoch);
    private static PurchaseSupplierConfirmationRow Row(PurchaseSupplierConfirmation value)
    {
        var json = JsonSerializer.Serialize(value, PurchasingJson.Options);
        return new() { CompanyId = value.CompanyId, Id = value.Id, OrderId = value.OrderId, OrderVersion = value.OrderVersion,
            ActorId = value.RecordedBy, CorrelationId = "SENTETIK-original", KeyHash = new string('a', 64), RequestHash = new string('b', 64),
            RecordJson = json, RecordHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(json) };
    }
    private static PurchasingDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
