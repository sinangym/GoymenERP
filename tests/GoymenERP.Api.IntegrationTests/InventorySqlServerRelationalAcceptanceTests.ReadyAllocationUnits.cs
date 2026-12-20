using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S17 (Sinan, 20 Dec 2026, KARARLAR.md on claude/pano-kararlar-20261219 @ 3fa2db1f): "Hazır miktar tahsisin kendi birimiyle
/// gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." On REAL SQL Server with Inventory's own writers: the per-unit
/// <see cref="InventorySalesOrderAllocationReadPortV3"/> answers an order's kilogram allocation and its base-unit (metre)
/// allocation side by side, each in its own unit, never converted or added; a released allocation is not active; company B's rows
/// naming the same order are invisible to A (and A's to B); the read writes nothing. The V1 kilogram read still refuses the order.
/// SENTETIK / NOT_ENV: the metre allocation is a native piece allocation whose unit is set to the Settings metre identity by a
/// synthetic UPDATE (no company metre profile exists on this fixture).
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_per_unit_sales_allocation_read_answers_kilograms_and_a_metre_allocation_apart_for_its_own_company_only_on_real_SQL()
    {
        await using var run = await Run.StartAsync();
        var order = Guid.NewGuid();
        var (kgLine, metreLine, pieceLine) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        // Two native base-unit allocations of company A's piece label: 2 on one line (made a metre allocation below), 1 on another.
        // The piece label is received at A's second location (a location's product cost pool is either kilograms or a base unit).
        var receipt = await NativeBaseReceiptAsync(run, "READY-UNITS", locationId: await TransferLocationAsync(run, CompanyA, 1));
        var metadata = Metadata(run) with { PermissionCode = InventoryPermissionManifestV1.PhysicalAllocationWrite };
        var metre = new CreatePhysicalSalesAllocationV2(Guid.NewGuid(), order, metreLine, receipt.Request.Source.ProductId,
            receipt.Request.Source.ExpectedProductVersion, receipt.Request.LabelId, receipt.Result.LabelVersion, "2", "SENTETIK metre tahsisi", null);
        await using (var scope = run.Store(CompanyA))
            await BaseAllocationWriter(scope.Store, scope.DbContext, metre, receipt.Request.Source.UnitId, "3")
                .CreateBaseAsync(metre, metadata, _ => Task.CompletedTask);
        var labelVersion = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId));
        var piece = metre with
        {
            AllocationId = Guid.NewGuid(), SalesOrderLineId = pieceLine,
            ExpectedLabelVersion = labelVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), Quantity = "1",
        };
        await using (var scope = run.Store(CompanyA))
            await BaseAllocationWriter(scope.Store, scope.DbContext, piece, receipt.Request.Source.UnitId, "3")
                .CreateBaseAsync(piece, Metadata(run) with { PermissionCode = InventoryPermissionManifestV1.PhysicalAllocationWrite },
                    _ => Task.CompletedTask);
        await run.ExecuteAsync("UPDATE inventory.Allocations SET UnitId=@metre WHERE Id=@id AND QuantityKind=2",
            ("@metre", SettingsUnitIdentitiesV1.Metre), ("@id", metre.AllocationId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE Id=@id AND UnitId=@metre AND Status=1",
            ("@id", metre.AllocationId), ("@metre", SettingsUnitIdentitiesV1.Metre)));

        // A kilogram allocation on a third line of the same order; company B's own kilogram allocation naming the same order and line.
        var source = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-READY-UNITS-A", 100m);
        var foreignSource = await SeedFreePhysicalSourceAsync(run, CompanyB, "SYN-READY-UNITS-B", 100m);
        await using (var write = run.Store(CompanyA))
            await write.Store.CreateAsync(ReadRequest(Guid.NewGuid(), order, kgLine, source, "30.5"), Metadata(run));
        await using (var write = run.Store(CompanyB))
            await write.Store.CreateAsync(ReadRequest(Guid.NewGuid(), order, kgLine, foreignSource, "10"), Metadata(run));

        var before = await AllocationEffectCountsAsync(run);
        var ofA = await ReadPerUnitAsync(run, CompanyA, order);
        Assert.Equal((CompanyA, order), (ofA.CompanyId, ofA.OrderId));
        Assert.Equal(new[]
            {
                (kgLine, SettingsUnitIdentitiesV1.Kilogram, 1, 30.5m), (metreLine, SettingsUnitIdentitiesV1.Metre, 1, 2m),
                (pieceLine, SettingsUnitIdentitiesV1.Piece, 1, 1m),
            }.OrderBy(entry => entry.Item1).ThenBy(entry => entry.Item2),
            ofA.Lines.Select(line => (line.OrderLineId, line.UnitId, line.ActiveCount, line.ActiveQuantity)));
        // Company B sees only its own kilograms; A's metre and piece rows are invisible to it (never an error).
        var ofB = await ReadPerUnitAsync(run, CompanyB, order);
        Assert.Equal((CompanyB, kgLine, SettingsUnitIdentitiesV1.Kilogram, 1, 10m), (ofB.CompanyId, Assert.Single(ofB.Lines).OrderLineId,
            ofB.Lines[0].UnitId, ofB.Lines[0].ActiveCount, ofB.Lines[0].ActiveQuantity));
        Assert.Equal(before, await AllocationEffectCountsAsync(run));

        // V1 is unchanged: its kilogram contract still refuses an order holding a base-unit allocation.
        await using (var scope = run.Store(CompanyA))
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new InventorySalesOrderAllocationReadPort(scope.DbContext, Company(CompanyA)).ReadOrderAllocationsAsync(order));

        // The piece allocation released in its owner is no longer active: only kilograms and metres remain, each in its own unit.
        await using (var scope = run.Store(CompanyA))
            await BaseAllocationWriter(scope.Store, scope.DbContext, piece, receipt.Request.Source.UnitId, "3")
                .ReleaseBaseAsync(piece.AllocationId, new("1", "SENTETIK serbest bırakma"), Metadata(run), _ => Task.CompletedTask);
        var released = await ReadPerUnitAsync(run, CompanyA, order);
        Assert.Equal(new[] { (kgLine, SettingsUnitIdentitiesV1.Kilogram), (metreLine, SettingsUnitIdentitiesV1.Metre) }.OrderBy(entry => entry.Item1),
            released.Lines.Select(line => (line.OrderLineId, line.UnitId)));

        // Fail-closed: an active base-unit allocation stated under the kilogram identity is not kilograms — the read refuses.
        await run.ExecuteAsync("UPDATE inventory.Allocations SET UnitId=@kg WHERE Id=@id AND QuantityKind=2",
            ("@kg", SettingsUnitIdentitiesV1.Kilogram), ("@id", metre.AllocationId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadPerUnitAsync(run, CompanyA, order));
        Assert.Single((await ReadPerUnitAsync(run, CompanyB, order)).Lines);
    }

    private static async Task<SalesOrderAllocationReadAnswerV3> ReadPerUnitAsync(Run run, Guid company, Guid orderId)
    {
        var companyContext = new CompanyContext();
        companyContext.Set(company);
        await using var context = run.Context(company);
        return await new InventorySalesOrderAllocationReadPortV3(context, companyContext).ReadOrderAllocationsAsync(orderId);
    }
}
