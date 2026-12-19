using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M1b against a REAL SQL Server: stock enters, moves and leaves through the real Inventory store (receipt with its
/// synthetic purchase cost proof, a transfer to a subcontractor's custody: plan, dispatch, acceptance, issue), and the
/// current company stock value is read back: on hand from the pools, in transit and held elsewhere from the dispatch cost
/// stamp (#1189 7874504093). Every label, party, price and quantity is SENTETIK.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private static readonly DateTimeOffset StockValueCompanyBAt = new(2026, 10, 26, 9, 0, 0, TimeSpan.Zero);

    [SqlServerFact]
    public async Task Company_stock_value_is_on_hand_pool_value_plus_held_elsewhere_and_in_transit_at_their_dispatch_cost()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var label = await CostedLabelAsync(run, location, 100m, 15m, 2m);
        var locationB = await run.LocationOfAsync(CompanyB);
        await StockValueReceiptBAsync(run, locationB, 40m, 9.5m, 1m);

        var answer = await StockValueAsync(run, CompanyA);
        Assert.Equal((InventoryCompanyStockValueOutcomeV1.Found, CompanyA, "current"),
            (answer.Outcome, answer.CompanyId, answer.ValuationBasis));
        Assert.NotNull(answer.ReadAtUtc);
        var lira = Assert.Single(answer.Valuations, valuation => valuation.IsCompanyBaseCurrency);
        Assert.Equal((SettingsCurrencyIdentitiesV1.TurkishLira, InventoryCompanyStockValuationStatusV1.Value, (decimal?)1500m),
            (lira.CurrencyId, lira.Status, lira.Amount));
        Assert.Equal([1500m, 0m, 0m], lira.Components.Select(component => component.Amount!.Value));
        var dollar = Assert.Single(answer.Valuations, valuation => !valuation.IsCompanyBaseCurrency);
        Assert.Equal((InventoryCompanyStockValuationStatusV1.Value, (decimal?)200m), (dollar.Status, dollar.Amount));

        // 10 kg more at the same cost leave for a subcontractor's custody: dispatched, they are "in transit" at the cost the
        // dispatch stamped (10 × 15), the source keeps 1500.
        var sent = await CostedLabelAsync(run, location, 10m, 15m, 2m);
        var subcontractor = Guid.Parse("7e1d2c3b-4a59-4687-9a0b-1c2d3e4f5ab1");
        var plan = new PlanInventoryTransferV1(Guid.NewGuid(), location, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Counterparty", subcontractor, At.AddMinutes(30),
            [new(Guid.NewGuid(), sent.Id, await CostOutputVersionAsync(run, sent.Id), "10")]);
        await using (var scope = run.Store(CompanyA)) await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
        var dispatch = TransferDispatch();
        await using (var scope = run.Store(CompanyA)) await scope.Store.DispatchAsync(plan.TransferId, dispatch,
            EffectiveOutgoing(plan, dispatch), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        var transit = (await StockValueAsync(run, CompanyA)).Valuations;
        Assert.Equal((1650m, 1500m, 0m, 150m), Parts(transit.Single(valuation => valuation.IsCompanyBaseCurrency)));
        Assert.Equal((220m, 200m, 0m, 20m), Parts(transit.Single(valuation => !valuation.IsCompanyBaseCurrency)));

        // Accepted into the subcontractor's custody they are "held elsewhere" at the same recorded dispatch cost.
        var accept = await RecordIncomingAcceptanceDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, At.AddHours(2));
        await using (var scope = run.Store(CompanyA))
            await scope.Store.AcceptLineAsync(plan.TransferId, plan.Lines[0].LineId, accept, Metadata(run), Authorized);
        Assert.Equal((1650m, 1500m, 150m, 0m),
            Parts((await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency)));

        // A real issue of 40 kg keeps the recorded average: 60 × 15.
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue,
                Out(Position(CompanyA, location, label, BlockState.Free), 40m)), Metadata(run));
        }

        Assert.Equal((1050m, 900m, 150m, 0m),
            Parts((await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency)));

        // Company B sees only its own receipt.
        Assert.Equal(380m, (await StockValueAsync(run, CompanyB)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency).Amount);

        // Stock received without a cost proof is on hand without a known pool: the base valuation is unavailable, never 900.
        var uncosted = NewLabel(CompanyA, $"SYN-UNCOSTED-{Guid.NewGuid():N}");
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Labels.SaveLabelAsync(uncosted, Metadata(run));
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Receipt,
                In(Position(CompanyA, location, uncosted, BlockState.Free), 5m)), Metadata(run));
        }

        var unavailable = (await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency);
        Assert.Equal((InventoryCompanyStockValuationStatusV1.Unavailable, (decimal?)null, (Guid?)location, (Guid?)Product),
            (unavailable.Status, unavailable.Amount, unavailable.UnavailableLocationId, unavailable.UnavailableProductId));
        Assert.Contains(unavailable.UnavailableCode!, InventoryCompanyStockValueUnavailableCodesV1.All);

        // Without the company-wide cost-disclosure grant nothing is read.
        var denied = await StockValueAsync(run, CompanyA, grant: false);
        Assert.Equal((InventoryCompanyStockValueOutcomeV1.Denied, 0), (denied.Outcome, denied.Valuations.Count));
    }

    private static (decimal? Total, decimal? OnHand, decimal? HeldElsewhere, decimal? InTransit) Parts(
        InventoryCompanyStockValuationV1 valuation) =>
        (valuation.Amount, valuation.Part(InventoryCompanyStockValuePartV1.OnHand).Amount,
            valuation.Part(InventoryCompanyStockValuePartV1.HeldElsewhere).Amount,
            valuation.Part(InventoryCompanyStockValuePartV1.InTransit).Amount);

    private static async Task StockValueReceiptBAsync(Run run, Guid location, decimal quantity, decimal tl, decimal usd)
    {
        var company = CompanyB;
        var label = NewLabel(company, $"SYN-VALUE-{Guid.NewGuid():N}");
        await using var owner = run.Store(company);
        await owner.Labels.SaveLabelAsync(label, Metadata(run));
        var acceptance = Guid.NewGuid();
        // Company B's approved kilogram profile starts later than company A's (the exact-lineage suite's date).
        var movement = new StockMovement(Guid.NewGuid(), company, StockMovementKind.Receipt, StockValueCompanyBAt,
            new StockSourceReference(InventoryGoodsReceiptContractV1.SourceKind, acceptance),
            [In(Position(company, location, label, BlockState.Free), quantity)]);
        owner.Store.UseReceiptCost(movement.Id, new(company, acceptance, Guid.NewGuid(), Guid.NewGuid(), null, null, tl, usd,
            new(InventoryIssueCostCurrencyStatusV1.FunctionalCurrency, null, null, null, "SENTETIK-entry-v1", null),
            "SENTETIK-cost-v1", "{}", null, null));
        await owner.Store.RecordMovementAsync(movement, Metadata(run));
    }

    private static async Task<InventoryCompanyStockValueAnswerV1> StockValueAsync(Run run, Guid company, bool grant = true)
    {
        await using var database = run.Context(company);
        var context = new CompanyContext();
        context.Set(company);
        return await new InventoryCompanyStockValueReadPort(database, context, new FixedCurrentUser(run.Actor, company),
            new StockValueAuthority(grant), TimeProvider.System).ReadCurrentAsync();
    }

    private sealed class StockValueAuthority(bool grant) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal(ErpPermissions.InventoryAverageCostRead, permission);
            return Task.FromResult(grant
                ? new PermissionScope(true, true, new HashSet<string> { "SENTETIK-ROLE" }, new HashSet<Guid>(),
                    new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
        }
    }
}
