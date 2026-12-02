using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GoymenERP.Purchasing.UnitTests;

public sealed class PurchaseUnorderedPhysicalReceiptPersistenceTests
{
    [Fact]
    public void Migration_creates_only_native_owner_claims_and_guards_both_histories_before_any_down_drop()
    {
        var migration = new GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations.AddUnorderedPhysicalReceiptClaims();
        Assert.Equal(new[] { "UnorderedPhysicalReceipts", "UnorderedPhysicalReceiptAttempts" }.Order(),
            migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.CreateTableOperation>().Select(x => x.Name).Order());
        Assert.Empty(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52371", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[purchasing].[UnorderedPhysicalReceipts] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[purchasing].[UnorderedPhysicalReceiptAttempts] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        Assert.Equal(2, migration.DownOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropTableOperation>().Count());
        Assert.Equal(52371, PurchaseUnorderedPhysicalReceiptContractV1.DownDataGuard);
    }

    [Fact]
    public void Commercial_review_history_migration_guards_its_reviews_and_replay_history_before_the_down_drop()
    {
        var migration = new GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations.AddUnorderedCommercialReviewHistory();
        var created = Assert.Single(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.CreateTableOperation>());
        Assert.Equal(("purchasing", "UnorderedCommercialReviews"), (created.Schema, created.Name));
        Assert.Empty(migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>());
        // The guard runs first and refuses (52372) while any review or its replay history exists; only then the table drops.
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52372", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[purchasing].[UnorderedCommercialReviews] WITH (UPDLOCK, HOLDLOCK)", guard.Sql, StringComparison.Ordinal);
        var drop = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropTableOperation>(Assert.Single(migration.DownOperations.Skip(1)));
        Assert.Equal(("purchasing", "UnorderedCommercialReviews"), (drop.Schema, drop.Name));
    }

    [Fact]
    public void Whole_occurrence_line_and_genuine_receipt_are_unique_company_scoped_claims_without_order_fields()
    {
        using var db = Database(); var model = db.GetService<IDesignTimeModel>().Model;
        var receipt = model.FindEntityType(typeof(PurchaseUnorderedPhysicalReceiptRow))!;
        Assert.Equal(new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" }, receipt.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Contains(receipt.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "ReceiptId"]));
        var attempt = model.FindEntityType(typeof(PurchaseUnorderedPhysicalReceiptAttemptRow))!;
        Assert.Contains(attempt.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "AcceptanceId", "AcceptanceLineId"]));
        foreach (var entity in new[] { receipt, attempt })
        {
            Assert.Single(entity.GetDeclaredQueryFilters());
            Assert.DoesNotContain(entity.GetProperties(), x => x.Name.Contains("Order", StringComparison.Ordinal));
            Assert.Contains(entity.GetForeignKeys(), x => x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "AcceptanceId", "AcceptanceLineId"]));
        }
    }

    [Theory]
    [InlineData("company")] [InlineData("source-line")] [InlineData("receipt")] [InlineData("quantity")]
    [InlineData("unit-profile")] [InlineData("business-day")] [InlineData("movement")] [InlineData("hash")]
    public void Retained_physical_receipt_refuses_mixed_or_tampered_immutable_owners(string defect)
    {
        var record = Record(); var source = record.Occurrence.Source;
        record = defect switch
        {
            "company" => record with { Stock = record.Stock with { CompanyId = Guid.NewGuid() } },
            "source-line" => record with { Stock = record.Stock with { AcceptanceLineId = Guid.NewGuid() } },
            "receipt" => record with { Stock = record.Stock with { ReceiptId = Guid.NewGuid() } },
            "quantity" => record with { Stock = record.Stock with { AcceptedQuantity = "9" } },
            "unit-profile" => record with { Stock = record.Stock with { UnitProfileVersion = 2 } },
            "business-day" => record with { Stock = record.Stock with { BusinessDate = record.Stock.BusinessDate.AddDays(1) } },
            "movement" => record with { Stock = record.Stock with { MovementId = Guid.NewGuid() } }, _ => record,
        };
        var row = Row(record); if (defect == "hash") row.RecordHash = new string('0', 64);
        Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedPhysicalReceiptStoreV1.Restore(row));
    }

    [Fact]
    public void Original_physical_receipt_is_lossless_append_only_and_never_rewrites_its_occurrence()
    {
        var record = Record(); var row = Row(record);
        var restored = PurchaseUnorderedPhysicalReceiptStoreV1.Restore(row);
        Assert.Equal(JsonSerializer.Serialize(record, PurchasingJson.Options), JsonSerializer.Serialize(restored, PurchasingJson.Options));
        using var db = Database(); db.Attach(row); row.RecordHash = new string('a', 64);
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges()); db.ChangeTracker.Clear();
        var attempt = new PurchaseUnorderedPhysicalReceiptAttemptRow { CompanyId = Company, KeyHash = new string('a', 64),
            AcceptanceId = record.Occurrence.Source.AcceptanceId, AcceptanceLineId = record.Occurrence.Source.AcceptanceLineId };
        db.Attach(attempt); db.Remove(attempt); Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        Assert.Equal("10", record.Occurrence.Source.AcceptedQuantity);
        Assert.Equal("10", record.Occurrence.Source.UninvoicedQuantity);
    }

    [Fact]
    public void Physical_command_hash_binds_every_explicit_fact_and_actual_occurrence_line()
    {
        var record = Record(); var request = record.Physical; var source = record.Occurrence.Source;
        var original = PurchaseUnorderedPhysicalReceiptContractV1.Hash(source.AcceptanceId, source.AcceptanceLineId, request);
        foreach (var changed in new[] { request with { ReceiptId = Guid.NewGuid() }, request with { ExpectedAcceptanceVersion = "2" },
            request with { MeasuredQuantityKg = "11" }, request with { LocationId = Guid.NewGuid() }, request with { PieceCount = 1 } })
            Assert.NotEqual(original, PurchaseUnorderedPhysicalReceiptContractV1.Hash(source.AcceptanceId, source.AcceptanceLineId, changed));
        Assert.NotEqual(original, PurchaseUnorderedPhysicalReceiptContractV1.Hash(source.AcceptanceId, Guid.NewGuid(), request));
        Assert.False(PurchaseUnorderedPhysicalReceiptContractV1.Valid(request with { ExpectedAcceptanceVersion = "01" }));
        Assert.False(PurchaseUnorderedPhysicalReceiptContractV1.Valid(request with { MeasuredQuantityKg = "0" }));
    }

    [Fact]
    public void Base_receipt_binds_the_entire_frozen_quantity_without_kg_and_preserves_legacy_json_hash_shape()
    {
        var legacy = Record();
        var legacyJson = JsonSerializer.Serialize(legacy, PurchasingJson.Options);
        Assert.DoesNotContain("baseQuantity", legacyJson, StringComparison.OrdinalIgnoreCase);
        var record = legacy with { Physical = legacy.Physical with { MeasuredQuantityKg = null, BaseQuantity = "10" },
            Stock = legacy.Stock with { QuantityKg = null, BaseQuantity = "10" } };
        Assert.Equal(JsonSerializer.Serialize(record, PurchasingJson.Options),
            JsonSerializer.Serialize(PurchaseUnorderedPhysicalReceiptStoreV1.Restore(Row(record)), PurchasingJson.Options));
        Assert.False(PurchaseUnorderedPhysicalReceiptContractV1.Valid(record.Physical with { MeasuredQuantityKg = "10" }));
        Assert.False(PurchaseUnorderedPhysicalReceiptContractV1.Valid(record.Physical with { PieceCount = 10 }));
        Assert.False(PurchaseUnorderedPhysicalReceiptContractV1.Valid(record.Physical with { BaseQuantity = "0" }));
        Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedPhysicalReceiptStoreV1.Restore(Row(record with
            { Physical = record.Physical with { BaseQuantity = "9" }, Stock = record.Stock with { BaseQuantity = "9" } })));
    }

    private static readonly Guid Company = Guid.Parse("ad50b302-0000-4000-8000-000000000001");
    private static PurchaseUnorderedPhysicalReceiptRecordV1 Record()
    {
        var now = new DateTimeOffset(2026, 11, 28, 23, 30, 0, TimeSpan.Zero);
        var source = new PurchaseUnorderedAcceptanceSourceV1(Company, Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(),
            new PurchaseUnorderedGoodsSubjectV1(Guid.NewGuid(), "7"), Guid.NewGuid(), "10", "10", now,
            new(Guid.NewGuid(), 1, new string('a', 64), "actual-line"), []) { Declaration = new(new(2026, 11, 27), "raw") };
        var occurrence = new PurchaseUnorderedAcceptanceRecordV1(source, "1", "1", new(Guid.NewGuid(), 1), "actual-actor", now);
        var physical = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), "NATIVE-LABEL",
            null, null, Guid.NewGuid(), Guid.NewGuid(), "10");
        var goods = (PurchaseUnorderedGoodsSubjectV1)source.Subject;
        var stock = new PurchaseUnorderedPhysicalStockResultV1(Company, physical.ReceiptId, source.AcceptanceId, source.AcceptanceLineId,
            "1", goods.ProductId, goods.ProductVersion, source.UnitId, occurrence.UnitProfile.ProfileId, 1, "10", source.Declaration.BusinessDate,
            now, physical.LotId, physical.LabelId, "1", physical.MovementId, "10", null, "original-correlation");
        return new(occurrence, physical, stock, "actual-actor", now);
    }
    private static PurchaseUnorderedPhysicalReceiptRow Row(PurchaseUnorderedPhysicalReceiptRecordV1 record)
    {
        var json = JsonSerializer.Serialize(record, PurchasingJson.Options); var source = record.Occurrence.Source;
        return new() { CompanyId = source.CompanyId, AcceptanceId = source.AcceptanceId, AcceptanceLineId = source.AcceptanceLineId,
            ReceiptId = record.Physical.ReceiptId, RecordJson = json, RecordHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(json) };
    }
    private static PurchasingDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
