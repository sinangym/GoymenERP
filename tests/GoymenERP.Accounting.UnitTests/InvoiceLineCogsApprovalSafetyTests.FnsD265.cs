using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class InvoiceLineCogsApprovalSafetyTests
{
    // FNS-D265 GM hold (temporary): the user-chosen COGS account needs the General Manager; until that step exists the
    // approval is refused with its own code (not the generic posting-evidence code), writes nothing and is not terminal.
    [Fact]
    public async Task FNS_D265_cogs_correction_approval_is_held_for_the_General_Manager_and_writes_nothing()
    {
        var store = new Protocol { Fault = "gm-hold" }; var source = new Source();
        var service = Service(store, store, source, new Authority(), new CompanyContextDouble(), new User());
        var first = await Approve(service, "gm-hold"); var again = await Approve(service, "gm-hold"); var other = await Approve(service, "gm-hold-2");
        foreach (var answer in new[] { first, again, other })
        {
            Assert.Equal(AccountingApiStatus.Unprocessable, answer.Status);
            Assert.Equal(AccountingErrorCodes.CostCorrectionGeneralManagerPending, answer.Code);
            Assert.Null(answer.Resource); Assert.False(answer.IsReplay);
        }
        Assert.Equal(0, store.Effects); Assert.Empty(store.Commands); Assert.Equal(0, store.Refusals);
    }
}
