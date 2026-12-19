using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M1b against a REAL SQL Server: stock enters and leaves through the real Inventory store (receipt with its
/// synthetic purchase cost proof, issue), and the current company stock value is read back from the stored pools. Every
/// label, price and quantity is SENTETIK.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private static readonly DateTimeOffset StockValueCompanyBAt = new(2026, 10, 26, 9, 0, 0, TimeSpan.Zero);

    [SqlServerFact]
    public async Task Company_stock_value_is_the_exact_pool_value_of_own_on_hand_stock_per_currency_and_company()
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
        Assert.Equal((SettingsCurrencyIdentitiesV1.TurkishLira, InventoryCompanyStockValuationStatusV1.Value, (decimal?)1500m, 1),
            (lira.CurrencyId, lira.Status, lira.Amount, lira.PositionCount));
        var dollar = Assert.Single(answer.Valuations, valuation => !valuation.IsCompanyBaseCurrency);
        Assert.Equal((InventoryCompanyStockValuationStatusV1.Value, (decimal?)200m), (dollar.Status, dollar.Amount));

        // A real issue of 40 kg keeps the recorded average: 60 × 15.
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue,
                Out(Position(CompanyA, location, label, BlockState.Free), 40m)), Metadata(run));
        }

        Assert.Equal(900m, (await StockValueAsync(run, CompanyA)).Valuations.Single(valuation => valuation.IsCompanyBaseCurrency).Amount);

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
