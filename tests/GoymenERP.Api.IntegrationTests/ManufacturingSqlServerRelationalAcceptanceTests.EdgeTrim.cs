using GoymenERP.Api.ManufacturingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// URT-D124: edge trim, one parent roll into one narrower roll. The figures are a measuring example, not a standard yield.
/// </summary>
public sealed partial class ManufacturingSqlServerRelationalAcceptanceTests
{
    private static SlittingSpec TrimTo(decimal widthMm) => new([new SlitLine(widthMm, 1)], netUsableWidthMm: widthMm);

    private static ManufacturingInventoryOutputCommand TrimmedOutput(ReturnOutputSeed seed, long version, long labelVersion, decimal kg,
        decimal? widthMm = null) => OutputCommand(seed, version, labelVersion, kg) with
        { OutputLine = PlanOutputLineReference.ForSlitLine(1), WidthMm = widthMm };

    private static ManufacturingInventoryOutputCommand TrimScrap(ReturnOutputSeed seed, long version, long labelVersion, decimal kg) =>
        OutputCommand(seed, version, labelVersion, kg) with { OutputClass = OutputClass.Scrap, OutputLine = PlanOutputLineReference.ClassLine };

    [SqlServerFact]
    public async Task A_coil_trimmed_at_the_edge_is_one_narrower_roll_with_scrap_and_loss_and_nothing_left_over()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var guard = Assert.IsType<SqlOperation>(new AddOutputMeasuredWidth().DownOperations[0]).Sql;
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-EDGE-TRIM", 10_000m, StockPartyKind.Company, CompanyA,
            StockPartyKind.Company, CompanyA, slitting: TrimTo(1_240m));
        await using var inventory = InventoryHostContext(run, CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        var dispositions = new InventoryLabelDispositionReadPort(inventory, company);
        await using var scope = ReturnOutputHostScope.Create(run, new CorrectionHostAuthority(),
            new ManufacturingInventoryOutputAdmission(new ManufacturingOutputProducts(), new ManufacturingOutputLocations(seed.LocationId)),
            labelDispositions: dispositions);

        // A width belongs to a roll: the scrap of the edge has none, and nothing is kept of the refused output.
        var scrap = TrimScrap(seed, seed.OrderVersion, seed.ParentLabelVersion, 250m);
        var refused = await Assert.ThrowsAsync<ManufacturingRuleException>(() =>
            scope.Host.DeclareOutputAsync(scrap with { WidthMm = 5m }, ManufacturingHostMetadata(run, "trim-scrap-width")));
        Assert.Equal(ManufacturingRuleCodes.OutputWidthNotApplicable, refused.Code);
        var scrapped = await scope.Host.DeclareOutputAsync(scrap, ManufacturingHostMetadata(run, "trim-scrap"));
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1"));

        // The product card of the trimmed roll is the coil's own: the name may stay the same.
        var roll = TrimmedOutput(seed, scrapped.OrderVersion, scrapped.ParentLabelVersion, 9_700m, 1_238.5m);
        var made = await scope.Host.DeclareOutputAsync(roll, ManufacturingHostMetadata(run, "trim-roll"));
        Assert.True((await scope.Host.DeclareOutputAsync(roll, ManufacturingHostMetadata(run, "trim-roll-again"))).IsReplay);
        var other = await Assert.ThrowsAsync<ManufacturingStoreException>(() =>
            scope.Host.DeclareOutputAsync(roll with { WidthMm = 1_239m }, ManufacturingHostMetadata(run, "trim-roll-other")));
        Assert.Equal(ManufacturingStoreCodes.FactIdConflict, other.Code);
        await scope.Store.DeclareOutputAsync(seed.OrderId, made.OrderVersion, Guid.NewGuid(), seed.ParentLabelId, OutputClass.ProcessLoss,
            new Kilograms(50m), seed.OccurredAtUtc.AddMinutes(3), ManufacturingHostMetadata(run, "trim-loss"));

        var order = (await scope.Store.FindOrderAsync(seed.OrderId))!;
        var balance = order.BalanceOf(seed.ParentLabelId);
        Assert.Equal((10_000m, 9_700m, 250m, 50m, 0m), (balance.NetIssued.Value, balance.OutputOf(OutputClass.GoodProduct).Value,
            balance.OutputOf(OutputClass.Scrap).Value, balance.OutputOf(OutputClass.ProcessLoss).Value, balance.Unexplained));
        var view = ManufacturingCommandService.OrderView(order);
        Assert.Equal(("Slitting", ManufacturingOperationNamesV1.EdgeTrim), (view.Process, view.Operation));
        Assert.Equal(new OutputWidthViewV1(roll.OutputId, seed.ParentLabelId, "GoodProduct", "9700", "1250", "1240", "1238.5", "-1.5"),
            Assert.Single(view.OutputWidths!));

        // Two rolls in stock, each with its own identity, traced to the coil: no third one and nothing on the coil.
        Assert.Equal((9_700m, 250m, 0m), (await HeldAsync(roll.LabelId), await HeldAsync(scrap.LabelId), await HeldAsync(seed.ParentLabelId)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.OutputLineageEdges WHERE InputLabelId = @parent",
            ("@parent", seed.ParentLabelId)));
        var listed = (await scope.Store.ListOrdersAsync(50, null, null)).Orders.Single(row => row.OrderId == seed.OrderId);
        var planned = (await scope.Store.ListPlansAsync(50, null, null)).Plans.Single(row => row.PlanId == order.PlanId);
        Assert.True(listed.IsEdgeTrim);
        Assert.True(planned.IsEdgeTrim);

        // Taken back, the narrower roll leaves the stock and its kilograms wait for an explanation again.
        await scope.Host.CorrectOutputAsync(new ManufacturingInventoryOutputCorrectionPortCommandV1(seed.OrderId, order.Version, roll.OutputId,
                Guid.NewGuid(), roll.LabelId, made.LabelVersion, Guid.NewGuid(), new Kilograms(9_700m), "SENTETIK yanlis rulo", seed.OccurredAtUtc.AddMinutes(5)),
            ManufacturingHostMetadata(run, "trim-undo") with { PermissionCode = ErpPermissions.ManufacturingFactsCorrect });
        Assert.Equal(0m, await HeldAsync(roll.LabelId));
        Assert.Equal(9_700m, (await scope.Store.FindOrderAsync(seed.OrderId))!.BalanceOf(seed.ParentLabelId).Unexplained);
        Assert.Equal(52804, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1"))).Number);

        async Task<decimal> HeldAsync(Guid label) => await run.ScalarAsync<decimal>(
            "SELECT COALESCE(SUM(QuantityKg), 0) FROM inventory.Balances WHERE LabelId = @label", ("@label", label));
    }

    [SqlServerFact]
    public async Task A_customers_coil_is_trimmed_in_part_and_both_parts_stay_the_customers()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var customer = Guid.NewGuid();
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-EDGE-CUSTOMER", 10_000m, StockPartyKind.Counterparty, customer,
            StockPartyKind.Company, CompanyA, new PlanCommercialContextSnapshotV1(customer, Guid.NewGuid(), "party-v1", "account-v1"), TrimTo(1_240m));
        await using var scope = ReturnOutputHostScope.Create(run, new ManufacturingHostAuthority(GrantedManufacturingScope()),
            new ManufacturingInventoryOutputAdmission(new ManufacturingOutputProducts(), new ManufacturingOutputLocations(seed.LocationId)));

        // 4,000 kg come back as they went in; the other 6,000 become 5,800 + 150 + 50.
        var back = await scope.Host.ReturnAsync(ReturnCommand(seed, 4_000m), ManufacturingHostMetadata(run, "trim-part-back"));
        var ours = TrimmedOutput(seed, back.OrderVersion, back.ParentLabelVersion, 5_800m) with { OwnerKind = StockPartyKind.Company, OwnerId = CompanyA };
        await Assert.ThrowsAsync<GoymenERP.Modules.Inventory.Application.InventoryManufacturingRealizationException>(() =>
            scope.Host.DeclareOutputAsync(ours, ManufacturingHostMetadata(run, "trim-part-ours")));
        var roll = await scope.Host.DeclareOutputAsync(TrimmedOutput(seed, back.OrderVersion, back.ParentLabelVersion, 5_800m),
            ManufacturingHostMetadata(run, "trim-part-roll"));
        var scrap = await scope.Host.DeclareOutputAsync(TrimScrap(seed, roll.OrderVersion, roll.ParentLabelVersion, 150m),
            ManufacturingHostMetadata(run, "trim-part-scrap"));
        await scope.Store.DeclareOutputAsync(seed.OrderId, scrap.OrderVersion, Guid.NewGuid(), seed.ParentLabelId, OutputClass.ProcessLoss,
            new Kilograms(50m), seed.OccurredAtUtc.AddMinutes(3), ManufacturingHostMetadata(run, "trim-part-loss"));

        var order = (await scope.Store.FindOrderAsync(seed.OrderId))!;
        Assert.Equal((6_000m, 0m), (order.BalanceOf(seed.ParentLabelId).NetIssued.Value, order.BalanceOf(seed.ParentLabelId).Unexplained));
        // Nobody measured the roll: it is listed without a figure, never with the planned one.
        var width = Assert.Single(ManufacturingCommandService.OrderView(order).OutputWidths!);
        Assert.Equal(("1240", (string?)null, (string?)null), (width.PlannedWidthMm, width.MeasuredWidthMm, width.DifferenceMm));
        Assert.Equal(9_950m, await run.ScalarAsync<decimal>(
            "SELECT SUM(QuantityKg) FROM inventory.Balances WHERE OwnerKind = @kind AND OwnerId = @customer",
            ("@kind", (int)StockPartyKind.Counterparty), ("@customer", customer)));
        Assert.Equal(0m, await run.ScalarAsync<decimal>(
            "SELECT COALESCE(SUM(QuantityKg), 0) FROM inventory.Balances WHERE OwnerKind = @kind AND CompanyId = @company",
            ("@kind", (int)StockPartyKind.Company), ("@company", CompanyA)));
    }
}
