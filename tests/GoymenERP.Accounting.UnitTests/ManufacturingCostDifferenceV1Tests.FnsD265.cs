using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class ManufacturingCostDifferenceV1Tests
{
    // FNS-D265 GM hold (temporary): the user-chosen debit/credit accounts need the General Manager; until that step exists the
    // approval is refused with its own code (not cost_difference_posting_refused) and writes nothing.
    [Fact]
    public async Task FNS_D265_manufacturing_cost_difference_approval_is_held_for_the_General_Manager_and_writes_nothing()
    {
        var store = new SyntheticCostApprovalProtocolStore { Hold = true };
        var service = new ManufacturingCostDifferenceServiceV1(store, store, new CostAuthority(), new CostCompany(), new CostUser(), new Correlation());
        var first = await service.ApproveAsync(EventId, 2, "gm-hold"); var again = await service.ApproveAsync(EventId, 2, "gm-hold");
        var other = await service.ApproveAsync(EventId, 2, "gm-hold-2");
        foreach (var answer in new[] { first, again, other })
        {
            Assert.Equal(AccountingApiStatus.Unprocessable, answer.Status);
            Assert.Equal(AccountingErrorCodes.CostCorrectionGeneralManagerPending, answer.Code);
            Assert.Null(answer.Resource); Assert.False(answer.IsReplay);
        }
        Assert.Equal(0, store.Effects); Assert.Empty(store.Commands);
    }
}
