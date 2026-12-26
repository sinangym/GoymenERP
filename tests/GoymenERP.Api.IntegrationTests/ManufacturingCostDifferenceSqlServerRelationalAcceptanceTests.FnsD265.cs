using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D265 GM hold, manufacturing cost difference part of the one SQL fact
/// (<see cref="AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests.FNS_D265_GM_hold_cost_corrections_with_a_user_chosen_account_write_no_journal_and_stay_pending"/>):
/// the approval of the user-chosen debit/credit accounts is refused with the hold code, writes nothing, the proposal stays
/// Prepared and listed with its amount and accounts, and a second approval or a redelivered event adds nothing. SENTETIK data only.
/// </summary>
public sealed partial class ManufacturingCostDifferenceSqlServerRelationalAcceptanceTests
{
    internal static async Task FnsD265HoldProofAsync()
    {
        await using var run = await Run.StartAsync();
        var period = await run.OpenPeriod();
        var source = Source(); var id = source.CostDifferenceEventId!.Value; var envelope = Envelope(source);
        await using (var scope = run.Scope()) await new ManufacturingCostDifferenceInboxConsumerV1(scope.Store, scope.Company).HandleAsync(envelope, CancellationToken.None);
        ManufacturingCostDifferenceViewV1 prepared;
        await using (var scope = run.Scope())
        {
            var answer = await scope.Service(Maker).PrepareAsync(Preparation(id, period), "gm-hold-prepare");
            Assert.Equal(AccountingApiStatus.Ok, answer.Status); prepared = answer.Resource!;
        }
        var counts = await SafetyCounts(run);
        foreach (var key in new[] { "gm-hold-approve", "gm-hold-approve", "gm-hold-approve-again" })
        {
            await using var scope = run.Scope();
            var held = await scope.Service(Checker).ApproveAsync(id, 2, key);
            Assert.Equal(AccountingApiStatus.Unprocessable, held.Status); Assert.Null(held.Resource); Assert.False(held.IsReplay);
            Assert.Equal(AccountingErrorCodes.CostCorrectionGeneralManagerPending, held.Code);
        }
        await using (var scope = run.Scope()) await new ManufacturingCostDifferenceInboxConsumerV1(scope.Store, scope.Company).HandleAsync(envelope, CancellationToken.None);
        Assert.Equal(counts, await SafetyCounts(run));
        Assert.Equal(0, await run.Count("accounting.JournalLines"));
        Assert.Equal(1, await run.Count("accounting.ManufacturingCostDifferences"));
        await using var read = run.Scope();
        var waiting = Assert.Single(await read.Store.ListAsync(), x => x.ProposalId == id);
        Assert.Equal(("Prepared", 2L), (waiting.Status, waiting.Version)); Assert.Null(waiting.JournalId); Assert.Null(waiting.ApprovedBy);
        // The posting shape stays on the proposal: the same amount and the user-chosen debit/credit accounts.
        Assert.Equal((prepared.SignedTlDifference, Debit, Credit), (waiting.SignedTlDifference, waiting.DebitAccountId!.Value, waiting.CreditAccountId!.Value));
    }
}
