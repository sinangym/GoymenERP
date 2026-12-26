using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_stock_cost_waits_in_its_period_until_its_voucher_is_posted_and_an_unreadable_one_is_not_a_number()
    {
        foreach (var purchase in new[] { false, true })
        {
            await using var run = await Run.Start(); var period = await run.Period();
            Assert.Equal(0, await Costs());
            var setup = await InventoryApprovalPrepare(run, purchase, openPeriod: period);
            Assert.Equal(1, await Costs());
            await using var owner = new InventoryApprovalSqlScope(run, setup.Reader, setup.Profiles);
            Assert.Equal(0, await Costs(AccountingVoucherOwnerV1.Mikro));
            Assert.Equal(1, await Costs(AccountingVoucherOwnerV1.Unknown));

            using var generalManager = AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests();
            Assert.Equal("Posted", (await owner.Approve(setup.Id, setup.Kind, "SENTETIK-period-waits")).Resource?.Status);
            Assert.Equal(0, await Costs());

            // One more cost whose content says no day: it may belong to this period, so there is no number.
            await run.Execute("INSERT accounting.InventoryCostProposals (CompanyId, Id, Version, EventId, ComponentKey, Status, ViewJson, RecordedAtUtc) " +
                "SELECT CompanyId, NEWID(), 1, EventId, N'SENTETIK-unreadable', 1, N'{}', RecordedAtUtc FROM accounting.InventoryCostProposals WHERE Version = 1");
            Assert.Null(await Costs());

            async Task<int?> Costs(AccountingVoucherOwnerV1? of = null)
            {
                await using var scope = run.Open(); var owners = new SyntheticVoucherOwner();
                if (of is { } kind) owners.Kinds[AccountingVoucherOwnerRulesV1.CostOfGoodsSold] = kind;
                return (await new AccountingPeriodWaitsStoreV1(scope.Db, scope.CompanyContext, owners).ReadAsync(period))!.CostsAwaitingVoucher;
            }
        }
    }
}
