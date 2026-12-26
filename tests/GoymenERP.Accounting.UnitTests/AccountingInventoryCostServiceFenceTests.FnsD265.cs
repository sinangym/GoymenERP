using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class AccountingInventoryCostServiceFenceTests
{
    // FNS-D265 GM hold (temporary): the user-chosen counter account needs the General Manager; until that step exists the
    // approval is refused with its own code (not inventory_cost_posting_refused), records no terminal attempt and writes nothing.
    [Theory]
    [InlineData(AccountingInventoryCostKindV1.SalesInvoicedShipment)]
    [InlineData(AccountingInventoryCostKindV1.PurchaseInvoiceDifference)]
    public async Task FNS_D265_inventory_cost_approval_is_held_for_the_General_Manager_and_writes_nothing(AccountingInventoryCostKindV1 kind)
    {
        var store = new SafetyProtocolStore { Hold = true };
        var service = new AccountingInventoryCostServiceV1(store, store, new SafetyAuthority(), new MutableCompany(), new MutableUser(), SafetyCorrelation());
        var first = await service.ApproveAsync(SafetyId, kind, 7, "gm-hold"); var again = await service.ApproveAsync(SafetyId, kind, 7, "gm-hold");
        var other = await service.ApproveAsync(SafetyId, kind, 7, "gm-hold-2");
        foreach (var answer in new[] { first, again, other })
        {
            Assert.Equal(AccountingApiStatus.Unprocessable, answer.Status);
            Assert.Equal(AccountingErrorCodes.CostCorrectionGeneralManagerPending, answer.Code);
            Assert.Null(answer.Resource); Assert.False(answer.IsReplay);
        }
        Assert.Equal(0, store.Effects); Assert.Empty(store.Commands);
    }
}
