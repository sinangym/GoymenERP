using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
namespace GoymenERP.Inventory.UnitTests;
public sealed class InventoryTransferBaseUnitContractTestsV2
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    [Fact]
    public void Existing_KG_list_wire_stays_unchanged_and_only_real_base_headers_advertise_the_typed_workspace()
    {
        var id = Guid.NewGuid();
        var legacy = new InventoryTransferListItemV1(id, id, "9007199254740993", "Planned", id, id, DateTimeOffset.UnixEpoch, null);
        Assert.DoesNotContain("quantityKind", JsonSerializer.Serialize(legacy, Json));
        var encoded = JsonSerializer.Serialize(legacy with { QuantityKind = "BaseUnit" }, Json);
        Assert.Equal("BaseUnit", JsonSerializer.Deserialize<InventoryTransferListItemV1>(encoded, Json)!.QuantityKind);
        Assert.Contains("9007199254740993", encoded, StringComparison.Ordinal);
        Assert.DoesNotContain("quantityKg", encoded);
    }
    [Fact]
    public void Typed_plan_acceptance_and_receipt_document_quantities_are_text_and_cannot_take_a_kilogram_field()
    {
        var id = Guid.NewGuid(); var request = new PlanInventoryTransferV2(id, id, "Company", id, Guid.NewGuid(), "Company", id,
            DateTimeOffset.UtcNow, [new(id, id, "9007199254740993", "0.123456789012345678")]);
        var text = JsonSerializer.Serialize(request, Json); var restored = JsonSerializer.Deserialize<PlanInventoryTransferV2>(text, Json)!;
        Assert.Equal("9007199254740993", restored.Lines[0].ExpectedLabelVersion); Assert.Equal("0.123456789012345678", restored.Lines[0].PlannedQuantity);
        Assert.DoesNotContain("plannedKg", text);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PlanInventoryTransferLineV2>("{\"lineId\":\"" + id + "\",\"labelId\":\"" + id + "\",\"expectedLabelVersion\":\"1\",\"plannedQuantity\":\"1\",\"plannedKg\":\"1\"}", Json));
        var accept = new AcceptInventoryTransferLineV2("9007199254740993", DateTimeOffset.UtcNow, new("inventory.transfer.incoming", id, id), "2", "2.5");
        Assert.Equal("2.5", JsonSerializer.Deserialize<AcceptInventoryTransferLineV2>(JsonSerializer.Serialize(accept, Json), Json)!.ReceivedQuantity);
        Assert.Equal(52380, InventoryTransferPhysicalMigrationGuardV2.ThrowCode);
    }
    [Fact]
    public void Reverse_contract_binds_real_acceptance_occurrence_and_keeps_versions_and_quantities_lossless()
    {
        var line = new ReverseInventoryTransferLineV2(Guid.NewGuid(), Guid.NewGuid(), 2, "9007199254740993", "0.123456789012345678");
        var request = new ReverseInventoryTransferV2(Guid.NewGuid(), "9007199254740994", DateTimeOffset.UtcNow,
            "SENTETIK gerçek kabul iadesi", [line]);
        var encoded = JsonSerializer.Serialize(request, Json);
        var decoded = JsonSerializer.Deserialize<ReverseInventoryTransferV2>(encoded, Json)!;
        Assert.Equal(request, decoded with { Lines = request.Lines });
        Assert.Equal(line, Assert.Single(decoded.Lines));
        Assert.DoesNotContain("plannedKg", encoded); Assert.DoesNotContain("quantityKg", encoded);
        var received = new AcceptInventoryTransferLineV2("3", DateTimeOffset.UtcNow, new("inventory.transfer.incoming", Guid.NewGuid(), Guid.NewGuid()), "2", "1");
        Assert.DoesNotContain("buckets", JsonSerializer.Serialize(received, Json));
        Assert.Equal(2, JsonSerializer.Deserialize<AcceptInventoryTransferLineV2>(JsonSerializer.Serialize(received with { Buckets = [new(2, "1")] }, Json), Json)!.Buckets![0].Sequence);
    }
    [Fact]
    public void Same_transfer_tables_keep_nullable_kg_and_typed_frozen_quantities_with_strict_sequence_history()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer("Server=unused;Database=SyntheticModel;Integrated Security=True;TrustServerCertificate=True").Options, company);
        var model = db.Model; var lines = model.FindEntityType(typeof(InventoryTransferLineRow))!;
        Assert.Equal("TransferLines", lines.GetTableName()); Assert.Null(lines.FindProperty(nameof(InventoryTransferLineRow.PlannedKg)));
        var kg = lines.FindProperty(nameof(InventoryTransferLineRow.StoredPlannedKg))!;
        Assert.True(kg.IsNullable); Assert.Equal("PlannedKg", kg.GetColumnName()); Assert.Equal(18, kg.GetPrecision()); Assert.Equal(3, kg.GetScale());
        var physical = lines.FindProperty(nameof(InventoryTransferLineRow.PlannedBaseQuantity))!;
        Assert.True(physical.IsNullable); Assert.Equal(38, physical.GetPrecision()); Assert.Equal(18, physical.GetScale());
        var accept = model.FindEntityType(typeof(InventoryTransferAcceptanceRow))!;
        Assert.Equal(new[] { "CompanyId", "TransferId", "LineId", "Sequence" }, accept.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Equal(1, accept.FindProperty(nameof(InventoryTransferAcceptanceRow.Sequence))!.GetDefaultValue());
        Assert.True(accept.FindProperty(nameof(InventoryTransferAcceptanceRow.AcceptedBucketsJson))!.IsNullable);
        Assert.Equal(4000, accept.FindProperty(nameof(InventoryTransferAcceptanceRow.AcceptedBucketsJson))!.GetMaxLength());
        Assert.Contains(lines.GetForeignKeys(), fk => fk.Properties.Select(x => x.Name).SequenceEqual(new[] { "CompanyId", "LabelId", "QuantityKind" }));
        Assert.Throws<InvalidOperationException>(() => new InventoryTransferLineRow { QuantityKind = 2, PlannedBaseQuantity = 1m }.PlannedKg);
        Assert.Throws<InvalidOperationException>(() => new InventoryTransferBucketRow { QuantityKind = 2, BaseQuantity = 1m }.QuantityKg);
    }
}
