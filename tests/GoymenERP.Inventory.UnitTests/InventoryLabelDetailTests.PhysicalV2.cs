using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Inventory.UnitTests;

public sealed partial class InventoryLabelDetailTests
{
    [Fact]
    public async Task Physical_V2_returns_frozen_base_unit_and_nullable_kg_without_reading_todays_profile_or_cost()
    {
        var world = new World(); world.Authority.Denied = ErpPermissions.InventoryAverageCostRead;
        var physical = new PhysicalReader { Record = BasePhysicalRecord() };
        var result = await PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id);
        Assert.Equal("BaseUnit", result.QuantityKind);
        Assert.Equal(physical.Record.Label.BaseUnitBinding!.UnitId, result.UnitId);
        Assert.Equal(physical.Record.Label.BaseUnitBinding.ProfileId, result.UnitProfileId);
        Assert.Equal(3L, result.UnitProfileVersion);
        Assert.Equal("10.25", result.PhysicalQuantity);
        Assert.Null(result.QuantityKg);
        Assert.Null(Assert.Single(result.Balances).QuantityKg);
        Assert.Equal("Hidden", result.CostStatus);
        Assert.Equal(0, physical.CostReads);
        Assert.Equal(2, physical.Reads);
        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"quantityKg\":null", json, StringComparison.Ordinal);
        Assert.DoesNotContain("averageCost", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Physical_V2_keeps_real_legacy_kg_but_does_not_infer_a_missing_historical_profile()
    {
        var legacy = Record();
        var result = InventoryLabelDetailService.PhysicalView(new(legacy.Version, legacy.Label, legacy.Balances), Company, legacy.Label.Id);
        Assert.Equal("Kilogram", result.QuantityKind);
        Assert.NotNull(result.QuantityKg);
        Assert.Equal(result.PhysicalQuantity, result.QuantityKg);
        Assert.Null(result.UnitProfileId); Assert.Null(result.UnitProfileVersion); Assert.Null(result.QuantityScale);
    }

    [Theory]
    [InlineData(ErpPermissions.InventoryLabelsRead)]
    [InlineData(ErpPermissions.InventoryBalancesRead)]
    public async Task Physical_V2_requires_each_existing_read_permission_before_touching_the_owner(string permission)
    {
        var world = new World(); world.Authority.Denied = permission;
        var physical = new PhysicalReader { Record = BasePhysicalRecord() };
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id), 403, InventoryLabelDetailCodesV1.Forbidden);
        Assert.Equal(0, physical.Reads);
    }

    [Fact]
    public async Task Physical_V2_revalidates_permission_and_company_after_owner_read()
    {
        var world = new World(); var physical = new PhysicalReader { Record = BasePhysicalRecord() };
        physical.During = () => world.Authority.Denied = ErpPermissions.InventoryLabelsRead;
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id), 403, InventoryLabelDetailCodesV1.Forbidden);
        world = new World(); physical = new PhysicalReader { Record = BasePhysicalRecord() };
        physical.During = () => world.Context.Set(Guid.NewGuid());
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id), 403, InventoryLabelDetailCodesV1.Forbidden);
    }

    [Fact]
    public async Task Physical_V2_refuses_a_version_change_between_owner_snapshots()
    {
        var world = new World(); var physical = new PhysicalReader { Record = BasePhysicalRecord() };
        physical.During = () => physical.Record = physical.Record! with { Version = physical.Record!.Version + 1 };
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id), 409, InventoryLabelDetailCodesV1.ReadConflict);
    }

    [Fact]
    public async Task Physical_V2_missing_label_is_non_disclosing_and_foreign_data_is_unavailable()
    {
        var world = new World(); var physical = new PhysicalReader();
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(Guid.NewGuid()), 404, InventoryLabelDetailCodesV1.NotFound);
        physical.Record = BasePhysicalRecord();
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(Guid.NewGuid()), 503, InventoryLabelDetailCodesV1.Unavailable);
    }

    [Fact]
    public void Native_read_refuses_row_profile_mismatch_instead_of_copying_the_label_profile()
    {
        var record = BasePhysicalRecord(); var binding = record.Label.BaseUnitBinding!; var position = record.Balances[0].Position;
        var row = new BaseUnitBalanceRow { CompanyId = Company, LabelId = record.Label.Id, ProductId = record.Label.ProductId,
            OwnerKind = (int)position.Owner.Kind, OwnerId = position.Owner.Id, CustodianKind = (int)position.Custodian.Kind,
            CustodianId = position.Custodian.Id, LocationId = position.LocationId, Block = (int)position.Block, BaseQuantity = 10.25m,
            UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion + 1, QuantityScale = binding.Scale };
        Assert.Throws<InvalidOperationException>(() => InventoryStore.StoredBalance(row, record.Label));
    }

    [Fact]
    public async Task Physical_V2_returns_stored_base_average_only_with_fresh_cost_authority_and_two_equal_snapshots()
    {
        var world = new World(); var physical = new PhysicalReader { Record = BasePhysicalRecord() };
        var binding = physical.Record.Label.BaseUnitBinding!;
        physical.Costs = [new(physical.Record.Balances[0].Position.LocationId,
            GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira,
            "9007199254740993", binding.UnitId, binding.ProfileId, "3", binding.Scale, "20.5", "123.4567")];
        var result = await PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id);
        Assert.Equal("Known", result.CostStatus); Assert.Equal(physical.Costs, result.BaseUnitCosts);
        Assert.Equal(2, physical.CostReads); Assert.Equal("123.4567", Assert.Single(result.BaseUnitCosts!).AverageCostPerBaseUnit);
        Assert.Null(result.QuantityKg);
    }
    [Fact]
    public async Task Physical_V2_unknown_pool_is_not_zero_and_late_cost_revocation_releases_no_answer()
    {
        var world = new World(); var physical = new PhysicalReader { Record = BasePhysicalRecord() };
        var result = await PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id);
        Assert.Equal("Unavailable", result.CostStatus); Assert.Null(result.BaseUnitCosts);
        physical.DuringCost = () => world.Authority.Denied = ErpPermissions.InventoryAverageCostRead;
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id), 403, InventoryLabelDetailCodesV1.Forbidden);
    }
    [Fact]
    public async Task Physical_V2_does_not_release_changed_cost_pool_version()
    {
        var world = new World(); var physical = new PhysicalReader { Record = BasePhysicalRecord() }; var binding = physical.Record.Label.BaseUnitBinding!;
        var cost = new InventoryLabelBaseUnitCostV2(physical.Record.Balances[0].Position.LocationId,
            GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira, "1", binding.UnitId, binding.ProfileId, "3", binding.Scale, "10.25", "2");
        physical.Costs = [cost]; physical.DuringCost = () => physical.Costs = [cost with { PoolVersion = "2" }];
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id), 409, InventoryLabelDetailCodesV1.ReadConflict);
    }

    [Fact]
    public async Task Physical_V2_retained_invoice_share_does_not_turn_unknown_pool_into_known_cost()
    {
        var world = new World(); var physical = new PhysicalReader { Record = BasePhysicalRecord() };
        var binding = physical.Record.Label.BaseUnitBinding!;
        var share = new InventoryLabelBaseUnitInvoiceShareV2(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(),
            physical.Record.Balances[0].Position.LocationId, binding.UnitId, binding.ProfileId, "3", binding.Scale, "10.25", "2",
            GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira, new("1501", "100"), "15.01");
        physical.Shares = [share];
        var result = await PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id);
        Assert.Equal("Unavailable", result.CostStatus); Assert.Null(result.BaseUnitCosts);
        Assert.Equal(share, Assert.Single(result.BaseUnitInvoiceShares!)); Assert.Equal(2, physical.ShareReads);
        physical.DuringShares = () => world.Authority.Denied = ErpPermissions.InventoryAverageCostRead;
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id), 403, InventoryLabelDetailCodesV1.Forbidden);
        physical.DuringShares = null;
        var hidden = await PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id);
        Assert.Equal("Hidden", hidden.CostStatus); Assert.Null(hidden.BaseUnitInvoiceShares);
    }
    [Fact]
    public async Task Physical_V2_changed_retained_invoice_share_is_a_read_conflict()
    {
        var world = new World(); var physical = new PhysicalReader { Record = BasePhysicalRecord() };
        physical.Shares = [];
        physical.DuringShares = () => physical.Shares = null;
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id), 409, InventoryLabelDetailCodesV1.ReadConflict);
    }
    [Theory]
    [InlineData("valid")][InlineData("company")][InlineData("profile")][InlineData("amount")][InlineData("quantity")][InlineData("product")]
    public void Retained_invoice_share_projection_requires_actual_frozen_receipt_binding(string fault)
    {
        var record = BasePhysicalRecord(); var label = record.Label; var binding = label.BaseUnitBinding!;
        var acceptance = Guid.NewGuid(); var line = Guid.NewGuid(); var receipt = Guid.NewGuid(); var movement = Guid.NewGuid();
        var source = new InventoryUnorderedAcceptanceReceiptSourceV2(label.CompanyId, acceptance, line, "1", label.ProductId,
            label.ProductVersion!, binding.UnitId, binding.ProfileId, binding.ProfileVersion, "10.25", DateTimeOffset.UtcNow, new(2026, 11, 29));
        var request = new InventoryUnorderedGoodsReceiptRequestV2(receipt, source, label.LotId, label.Id, label.Code, null, null, [],
            StockPartyKind.Company, label.CompanyId, StockPartyKind.Company, label.CompanyId, record.Balances[0].Position.LocationId,
            BlockState.Free, movement, null, BaseQuantity: 10.25m);
        var physical = new InventoryUnorderedGoodsReceiptSourceV2(request, new(receipt, source, label.LotId, label.Id, "1", movement, null, null, 10.25m, false, "synthetic"));
        var costSource = new InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1(Guid.NewGuid(), new string('a', 64), 1, acceptance, line, 1,
            receipt, movement, label.Id, "1", label.ProductId, label.ProductVersion!, binding.UnitId, binding.ProfileId, binding.ProfileVersion, binding.Scale, 2m, 10.25m);
        var share = new InventoryUnorderedBaseUnitInvoiceShareV1("inventory.unordered-base-invoice-share.v1", label.CompanyId, Guid.NewGuid(), 1, Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), 1, costSource, 10.25m, 2m, new("1501", "100"), new("2", "1"), new("1501", "100"), "synthetic", "synthetic", false, null);
        if (fault == "company") share = share with { CompanyId = Guid.NewGuid() };
        if (fault == "profile") share = share with { Source = share.Source with { UnitProfileVersion = binding.ProfileVersion + 1 } };
        if (fault == "amount") share = share with { InvoiceValue = new("0", "1") };
        if (fault == "quantity") share = share with { MatchedQuantity = 11m };
        if (fault == "product") share = share with { Source = share.Source with { ProductId = Guid.NewGuid() } };
        var answer = SqlInventoryLabelDetailReader.BaseInvoiceShareView(record, share, physical);
        if (fault == "valid") { Assert.NotNull(answer); Assert.Equal("15.01", answer.ExactInvoiceValue); Assert.Equal("2", answer.MatchedQuantity); }
        else Assert.Null(answer);
    }

    [Fact]
    public async Task Physical_V2_returns_the_actual_typed_genealogy_and_keeps_its_native_window_truth()
    {
        var world = new World(); var physical = new PhysicalReader { Record = BasePhysicalRecord() };
        world.Authority.Denied = ErpPermissions.InventoryAverageCostRead;
        var label = physical.Record.Label; var binding = label.BaseUnitBinding!;
        var root = Guid.NewGuid(); var sibling = Guid.NewGuid(); var transformation = Guid.NewGuid();
        InventoryLabelGenealogyEdgeV1 Edge(Guid output, string outputCode, string quantity) => new(transformation, "Split", new DateTimeOffset(2026, 11, 29, 0, 0, 0, TimeSpan.Zero),
            root, "synthetic-root", "3", null, output, outputCode, "1", null,
            new(binding.UnitId, binding.ProfileId, "3", binding.Scale, "12.25", quantity));
        world.Genealogy.Result = new(label.Id, label.Code, [Edge(label.Id, label.Code, "10.25"), Edge(sibling, "synthetic-sibling", "2")], true);
        var answer = await PhysicalService(world, physical).GetPhysicalAsync(label.Id);
        Assert.Equal(world.Genealogy.Result, answer.BaseUnitGenealogy); Assert.True(answer.BaseUnitGenealogy!.WindowFull);
        Assert.All(answer.BaseUnitGenealogy.Edges, edge => { Assert.Null(edge.SourceQuantityKg); Assert.Null(edge.OutputQuantityKg); Assert.NotNull(edge.BaseQuantity); });
        Assert.Equal(2, world.Genealogy.Reads);
        var json = JsonSerializer.Serialize(answer, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"baseUnitGenealogy\"", json); Assert.Contains("\"sourceQuantityKg\":null", json);
        var legacy = Record();
        Assert.DoesNotContain("baseUnitGenealogy", JsonSerializer.Serialize(InventoryLabelDetailService.PhysicalView(new(legacy.Version, legacy.Label, legacy.Balances), Company, legacy.Label.Id), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    [Theory]
    [InlineData("unavailable")][InlineData("changed")][InlineData("permission")][InlineData("company")][InlineData("profile")][InlineData("fake-kg")][InlineData("foreign-identity")]
    public async Task Physical_V2_never_substitutes_empty_complete_genealogy_for_an_unproved_source(string fault)
    {
        var world = new World(); var physical = new PhysicalReader { Record = BasePhysicalRecord() };
        world.Authority.Denied = ErpPermissions.InventoryAverageCostRead;
        if (fault == "unavailable") world.Genealogy.Result = null;
        if (fault == "foreign-identity") world.Genealogy.Result = world.Genealogy.Result! with { LabelId = Guid.NewGuid() };
        if (fault == "changed") world.Genealogy.During = () => world.Genealogy.Result = world.Genealogy.Result! with { WindowFull = true };
        if (fault == "permission") world.Genealogy.During = () => world.Authority.Denied = ErpPermissions.InventoryLabelsRead;
        if (fault == "company") world.Genealogy.During = () => world.Context.Set(Guid.NewGuid());
        if (fault is "profile" or "fake-kg")
        {
            var label = physical.Record.Label; var binding = label.BaseUnitBinding!;
            var edge = new InventoryLabelGenealogyEdgeV1(Guid.NewGuid(), "Split", new DateTimeOffset(2026, 11, 29, 0, 0, 0, TimeSpan.Zero), Guid.NewGuid(), "synthetic-root", "1", null,
                label.Id, label.Code, "1", null, new(binding.UnitId, binding.ProfileId, "4", binding.Scale, "12.25", "10.25"));
            if (fault == "fake-kg") edge = edge with { SourceQuantityKg = "12.25", OutputQuantityKg = "10.25", BaseQuantity = null };
            world.Genealogy.Result = new(label.Id, label.Code, [edge], false);
        }
        var status = fault is "permission" or "company" ? 403 : fault == "changed" ? 409 : 503;
        var code = status == 403 ? InventoryLabelDetailCodesV1.Forbidden : status == 409 ? InventoryLabelDetailCodesV1.ReadConflict : InventoryLabelDetailCodesV1.Unavailable;
        await Refused(PhysicalService(world, physical).GetPhysicalAsync(physical.Record.Label.Id), status, code);
    }

    private static InventoryLabelDetailService PhysicalService(World world, PhysicalReader physical)
    {
        // This fixture creates independent native labels for the kg and physical readers. Bind only the
        // untouched default empty genealogy to the physical owner; explicit unavailable/foreign evidence stays invalid.
        if (world.Genealogy.Result is { Edges.Count: 0 } genealogy
            && genealogy.LabelId == world.Reader.Record!.Label.Id && physical.Record is { } record)
            world.Genealogy.Result = genealogy with { LabelId = record.Label.Id, LabelCode = record.Label.Code };
        return new(world.Context, world.User, world.Authority, null, world.Genealogy, physical);
    }
    private static InventoryLabelPhysicalRecordV2 BasePhysicalRecord()
    {
        var source = Record(); var binding = new StockBaseUnitBindingV1(Company, Guid.NewGuid(), Guid.NewGuid(), 3, 2);
        var label = MaterialLabel.InBaseUnit(source.Label.Id, Company, source.Label.Code, source.Label.ProductId,
            source.Label.LotId, source.Label.ProductVersion ?? "synthetic-product-v1", binding);
        var original = source.Balances[0].Position;
        var position = new StockPosition(Company, original.Owner, original.Custodian, original.LocationId, label, BlockState.Free);
        return new(source.Version, label, [StockBalance.InBaseUnit(position, binding, 10.25m)]);
    }
    private sealed class PhysicalReader : IInventoryLabelPhysicalReaderV2
    {
        public InventoryLabelPhysicalRecordV2? Record { get; set; }
        public Action? During { get; set; }
        public int Reads { get; private set; }
        public int CostReads { get; private set; }
        public int ShareReads { get; private set; }
        public IReadOnlyList<InventoryLabelBaseUnitInvoiceShareV2>? Shares { get; set; }
        public Action? DuringShares { get; set; }
        public Task<IReadOnlyList<InventoryLabelBaseUnitInvoiceShareV2>?> ReadBaseUnitInvoiceSharesAsync(InventoryLabelPhysicalRecordV2 record, CancellationToken token)
        { ShareReads++; var result = Shares; DuringShares?.Invoke(); return Task.FromResult(result); }
        public IReadOnlyList<InventoryLabelBaseUnitCostV2>? Costs { get; set; }
        public Action? DuringCost { get; set; }
        public Task<IReadOnlyList<InventoryLabelBaseUnitCostV2>?> ReadBaseUnitCostsAsync(InventoryLabelPhysicalRecordV2 record, CancellationToken token)
        { CostReads++; var result = Costs; DuringCost?.Invoke(); return Task.FromResult(result); }
        public Task<InventoryLabelPhysicalRecordV2?> ReadPhysicalAsync(Guid companyId, Guid labelId, CancellationToken cancellationToken)
        { Reads++; var result = Record; During?.Invoke(); return Task.FromResult(result); }
    }
}
