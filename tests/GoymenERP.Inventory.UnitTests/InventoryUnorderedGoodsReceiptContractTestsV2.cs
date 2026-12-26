using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using static GoymenERP.Inventory.UnitTests.InventoryFixture;

namespace GoymenERP.Inventory.UnitTests;

public sealed class InventoryUnorderedGoodsReceiptContractTestsV2
{
    [Fact]
    public void Genuine_unordered_source_needs_no_purchase_order_identity_and_keeps_declared_business_date()
    {
        var request = Request();
        InventoryGoodsReceiptParticipant.ValidateUnorderedRequest(request, Metadata(), CompanyA);
        Assert.NotEqual(DateOnly.FromDateTime(request.Source.OccurredAtUtc.UtcDateTime), request.Source.BusinessDate);
        Assert.Equal(12.345m, decimal.Parse(request.QuantityKg!, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("company")]
    [InlineData("acceptance")]
    [InlineData("line")]
    [InlineData("profile")]
    [InlineData("profile-version")]
    [InlineData("business-date")]
    [InlineData("acceptance-version")]
    public void Missing_or_foreign_native_source_is_refused(string mismatch)
    {
        var request = Request(); var source = request.Source;
        source = mismatch switch
        {
            "company" => source with { CompanyId = CompanyB },
            "acceptance" => source with { AcceptanceId = Guid.Empty },
            "line" => source with { AcceptanceLineId = Guid.Empty },
            "profile" => source with { UnitProfileId = Guid.Empty },
            "profile-version" => source with { UnitProfileVersion = 0 },
            "business-date" => source with { BusinessDate = default },
            _ => source with { ExpectedAcceptanceVersion = "01" },
        };
        Assert.Throws<InventoryGoodsReceiptException>(() => InventoryGoodsReceiptParticipant.ValidateUnorderedRequest(
            request with { Source = source }, Metadata(), CompanyA));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("12.3450")]
    [InlineData("12.3456")]
    [InlineData("12,345")]
    public void Missing_actual_kg_or_noncanonical_quantity_never_creates_a_physical_receipt(string? value) =>
        Assert.Throws<InventoryGoodsReceiptException>(() => InventoryGoodsReceiptParticipant.ValidateUnorderedRequest(
            Request() with { QuantityKg = value }, Metadata(), CompanyA));

    [Fact]
    public void Only_bought_kilograms_of_our_own_take_a_cost_class()
    {
        InventoryGoodsReceiptParticipant.ValidateUnorderedRequest(Request() with { CostClass = "Trade" }, Metadata(), CompanyA);
        InventoryGoodsReceiptParticipant.ValidateUnorderedRequest(Request() with { CostClass = "Production" }, Metadata(), CompanyA);
        foreach (var wrong in new[]
        {
            Request() with { CostClass = "FinishedProduced" },
            Request() with { CostClass = "Unknown" },
            Request() with { CostClass = "Trade", OwnerKind = StockPartyKind.Counterparty, OwnerId = Guid.NewGuid() },
            Request() with { CostClass = "Trade", QuantityKg = null, BaseQuantity = 2m },
        })
            Assert.Throws<InventoryGoodsReceiptException>(() => InventoryGoodsReceiptParticipant.ValidateUnorderedRequest(wrong, Metadata(), CompanyA));
    }

    [Fact]
    public void Neutral_receipt_uses_whole_actual_accepted_quantity_without_a_kg_placeholder()
    {
        var request = Request() with { QuantityKg = null, BaseQuantity = 2m };
        InventoryGoodsReceiptParticipant.ValidateUnorderedRequest(request, Metadata(), CompanyA);
        Assert.Throws<InventoryGoodsReceiptException>(() => InventoryGoodsReceiptParticipant.ValidateUnorderedRequest(
            request with { BaseQuantity = 1m }, Metadata(), CompanyA));
        Assert.Throws<InventoryGoodsReceiptException>(() => InventoryGoodsReceiptParticipant.ValidateUnorderedRequest(
            request with { QuantityKg = "2" }, Metadata(), CompanyA));
        Assert.Throws<InventoryGoodsReceiptException>(() => InventoryGoodsReceiptParticipant.ValidateUnorderedRequest(
            request with { PieceCount = 2 }, Metadata(), CompanyA));
    }

    [Fact]
    public void Kg_and_piece_receipts_preserve_the_entire_accepted_line_without_converting_the_actual_weight()
    {
        var kg = Request();
        kg = kg with { Source = kg.Source with { UnitId = SettingsUnitIdentitiesV1.Kilogram, AcceptedQuantity = kg.QuantityKg! } };
        InventoryGoodsReceiptParticipant.ValidateUnorderedPhysicalQuantity(kg, true);
        Assert.Throws<InventoryGoodsReceiptException>(() => InventoryGoodsReceiptParticipant.ValidateUnorderedPhysicalQuantity(
            kg with { QuantityKg = "1" }, true));
        var pieces = Request();
        pieces = pieces with { Source = pieces.Source with { UnitId = SettingsUnitIdentitiesV1.Piece }, PieceCount = 2 };
        InventoryGoodsReceiptParticipant.ValidateUnorderedPhysicalQuantity(pieces, false);
        Assert.Equal("12.345", pieces.QuantityKg);
        Assert.Throws<InventoryGoodsReceiptException>(() => InventoryGoodsReceiptParticipant.ValidateUnorderedPhysicalQuantity(
            pieces with { PieceCount = 1 }, false));
        Assert.Throws<InventoryGoodsReceiptException>(() => InventoryGoodsReceiptParticipant.ValidateUnorderedPhysicalQuantity(
            pieces with { PieceCount = null }, false));
    }

    private static InventoryUnorderedGoodsReceiptRequestV2 Request() => new(Guid.NewGuid(),
        new InventoryUnorderedAcceptanceReceiptSourceV2(CompanyA, Guid.NewGuid(), Guid.NewGuid(), "1", BandProduct,
            "product-v1", Guid.NewGuid(), Guid.NewGuid(), 3, "2", At, new DateOnly(2026, 9, 17)),
        Lot1, Label1, "SYN-NOPO-PHYSICAL", null, null, [], StockPartyKind.Company, CompanyA,
        StockPartyKind.Company, CompanyA, Warehouse1, BlockState.Free, Guid.NewGuid(), "12.345");
    private static InventoryCommandMetadata Metadata() => new("synthetic-actor", "purchasing.goods-receipts.record", [],
        "synthetic-correlation", null, "synthetic-key", "test");
}
