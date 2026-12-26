using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ManufacturingCostDifferenceSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Manufacturing_cost_voucher_has_its_own_owner_and_waits_until_that_is_the_ERP()
    {
        await using var run = await Run.StartAsync(); var id = await SafetyPrepare(run); var before = await SafetyCounts(run);
        await using var scope = new CostApprovalScope(run);
        var source = new AccountingManufacturingCostDifferenceWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, scope.Authority), scope.Service, scope.Owners);
        // The owner of the sales cost says nothing about this voucher.
        scope.Owners.Kinds[AccountingVoucherOwnerRulesV1.CostOfGoodsSold] = AccountingVoucherOwnerV1.Erp;
        foreach (var hold in new[] { AccountingVoucherOwnerV1.Unknown, AccountingVoucherOwnerV1.Mikro })
        {
            scope.Owners.Kinds[AccountingVoucherOwnerRulesV1.ManufacturingCost] = hold;
            var refused = await scope.Approve(id, "owner"); scope.AssertClean();
            Assert.Equal(AccountingApiStatus.Unprocessable, refused.Status); Assert.Equal(AccountingVoucherOwnerRulesV1.CostApprovalRefused, refused.Code);
            Assert.Equal(before, await SafetyCounts(run));
            Assert.Empty((await source.ListPendingAsync(CostWorkSqlContext(scope), 10, default)).Items!);
            Assert.False((await source.ReadDecisionAsync(CostWorkSqlContext(scope), id, default))!.Pending);
        }

        scope.Owners.Kinds.Remove(AccountingVoucherOwnerRulesV1.ManufacturingCost);
        Assert.Equal(id, Assert.Single((await source.ListPendingAsync(CostWorkSqlContext(scope), 10, default)).Items!).ItemId);
        // FNS-D265: a person chose both accounts, so an ERP-owned voucher is still held for the General Manager.
        var held = await scope.Approve(id, "owner"); scope.AssertClean();
        Assert.Equal(AccountingApiStatus.Unprocessable, held.Status); Assert.Equal(AccountingErrorCodes.CostCorrectionGeneralManagerPending, held.Code);
        Assert.Equal(before, await SafetyCounts(run));
        using var decided = AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests();
        Assert.Equal(AccountingApiStatus.Ok, (await scope.Approve(id, "owner")).Status);
        Assert.Equal(before.Journals + 1, (await SafetyCounts(run)).Journals);
    }
}
