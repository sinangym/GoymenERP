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

    private static InventoryLabelDetailService PhysicalService(World world, PhysicalReader physical) =>
        new(world.Context, world.User, world.Authority, null, null, physical);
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
        public IReadOnlyList<InventoryLabelBaseUnitCostV2>? Costs { get; set; }
        public Action? DuringCost { get; set; }
        public Task<IReadOnlyList<InventoryLabelBaseUnitCostV2>?> ReadBaseUnitCostsAsync(InventoryLabelPhysicalRecordV2 record, CancellationToken token)
        { CostReads++; var result = Costs; DuringCost?.Invoke(); return Task.FromResult(result); }
        public Task<InventoryLabelPhysicalRecordV2?> ReadPhysicalAsync(Guid companyId, Guid labelId, CancellationToken cancellationToken)
        { Reads++; var result = Record; During?.Invoke(); return Task.FromResult(result); }
    }
}
