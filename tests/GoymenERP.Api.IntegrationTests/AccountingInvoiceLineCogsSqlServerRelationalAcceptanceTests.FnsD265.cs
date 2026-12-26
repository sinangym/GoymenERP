using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D265 GM hold on real SQL Server, one fact for the three paths whose account the user chooses: the invoice line COGS
/// correction, the inventory cost of a line whose account a person chose and the manufacturing cost difference (selected
/// debit/credit accounts). Until the General Manager step (52697) exists each approval is refused with 422
/// accounting_cost_correction_general_manager_pending: no journal, no command, no audit, no proposal change; the proposal
/// stays Prepared and listed with its amount and accounts; a second approval (same or new key) and a redelivered source event
/// add nothing. SENTETIK data only.
/// </summary>
public sealed partial class AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D265_GM_hold_cost_corrections_with_a_user_chosen_account_write_no_journal_and_stay_pending()
    {
        // (a) Invoice line COGS correction: an exact posted component would be reversed and replaced on the chosen account.
        await using (var run = await Run.Start())
        {
            var id = await CogsSafetyPrepare(run); var before = await CogsCountsOf(run);
            var lines = await run.Count("accounting.JournalLines");
            foreach (var key in new[] { "gm-hold", "gm-hold", "gm-hold-again" })
            {
                await using var scope = new CogsApprovalScope(run);
                var held = await scope.Approve(id, key);
                Assert.Equal(AccountingApiStatus.Unprocessable, held.Status); Assert.Null(held.Resource); Assert.False(held.IsReplay);
                Assert.Equal(AccountingErrorCodes.CostCorrectionGeneralManagerPending, held.Code); scope.AssertClean();
            }
            Assert.Equal(before, await CogsCountsOf(run)); Assert.Equal(lines, await run.Count("accounting.JournalLines"));
            await using var read = run.Open();
            var history = await read.Store.ReadAsync(run.Source.Facts);
            Assert.Equal(0, history.LineVersion); Assert.Empty(history.Revisions);
            var waiting = Assert.Single(history.Proposals, x => x.ProposalId == id);
            Assert.Equal(("Prepared", 1L), (waiting.Status, waiting.Version)); Assert.Null(waiting.ApprovedBy);
            Assert.Null(waiting.ReversingCorrectionJournalId); Assert.Null(waiting.ReplacementCorrectionJournalId);
            // The posting shape stays on the proposal: the recorded amount, the old COGS account and the chosen one.
            Assert.Equal(("100.01", Old, Next), (waiting.PostedEvidence!.Amount, waiting.PostedEvidence.CogsAccountId, waiting.AccountPlan.Account.AccountId));
        }
        // (b) Inventory cost on the account a person chose for the invoice line; the choice itself was a General Manager's decision.
        await using (var run = await Run.Start())
        {
            var facts = run.Source.Facts; var period = await run.Period(); Guid choice;
            await using (var scope = run.Open()) choice = (await scope.Store.PrepareAsync(facts, Request(facts, period), Maker, Fence, Metadata(Maker))).ProposalId;
            using (AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests())
            {
                await using var scope = new CogsApprovalScope(run);
                Assert.Equal(AccountingApiStatus.Ok, (await scope.Approve(choice, "choice")).Status);
            }

            var setup = await InventoryApprovalPrepare(run, openPeriod: period); var before = await InventoryApprovalCounts(run);
            foreach (var key in new[] { "gm-hold", "gm-hold", "gm-hold-again" })
            {
                await using var owner = new InventoryApprovalSqlScope(run, setup.Reader, setup.Profiles);
                var held = await owner.Approve(setup.Id, setup.Kind, key);
                Assert.Equal(AccountingApiStatus.Unprocessable, held.Status); Assert.Null(held.Resource); Assert.False(held.IsReplay);
                Assert.Equal(AccountingErrorCodes.CostCorrectionGeneralManagerPending, held.Code); owner.AssertClean();
            }
            await using (var scope = run.Open()) await Costs(scope, setup.Reader, setup.Profiles).AcceptAsync(setup.Reader.Envelope);
            Assert.Equal(before, await InventoryApprovalCounts(run)); Assert.Equal(0, await run.Count("accounting.PostingExceptions"));
            await using (var read = run.Open())
            {
                var waiting = Assert.Single(await Costs(read, setup.Reader, setup.Profiles).ListAsync(setup.Kind), x => x.ProposalId == setup.Id);
                Assert.Equal(("Prepared", 2L), (waiting.Status, waiting.Version)); Assert.Null(waiting.JournalId); Assert.Null(waiting.ApprovedBy);
                Assert.Equal(("InvoiceLine", Next, Counter), (waiting.Preparation!.Classification.Origin, waiting.Preparation.Classification.AccountId,
                    waiting.Preparation.CounterAccount.AccountId));
                Assert.False(string.IsNullOrEmpty(waiting.Preparation.SignedAmount));
            }

            using var generalManager = AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests();
            await using var decided = new InventoryApprovalSqlScope(run, setup.Reader, setup.Profiles);
            Assert.Equal("Posted", (await decided.Approve(setup.Id, setup.Kind, "gm-hold")).Resource?.Status);
            Assert.Equal(before.Journals + 1, (await InventoryApprovalCounts(run)).Journals);
        }
        // (c) Manufacturing cost difference: the selected debit and credit accounts.
        await ManufacturingCostDifferenceSqlServerRelationalAcceptanceTests.FnsD265HoldProofAsync();
    }

    // FNS-D265: "no limit is asked of ordinary automatic vouchers". Both accounts came from approved rules, so a second person is enough.
    [SqlServerFact]
    public async Task FNS_D265_inventory_cost_with_both_accounts_from_approved_rules_posts_on_an_ordinary_approval_but_never_its_preparers()
    {
        foreach (var purchase in new[] { false, true })
        {
            await using var run = await Run.Start(); var setup = await InventoryApprovalPrepare(run, purchase); var before = await InventoryApprovalCounts(run);
            await using (var own = new InventoryApprovalSqlScope(run, setup.Reader, setup.Profiles))
            {
                own.User.Actor = Maker;
                var refused = await own.Approve(setup.Id, setup.Kind, "own");
                Assert.Null(refused.Resource); Assert.NotEqual(AccountingErrorCodes.CostCorrectionGeneralManagerPending, refused.Code);
                Assert.Equal(before.Journals, (await InventoryApprovalCounts(run)).Journals);
            }

            await using var owner = new InventoryApprovalSqlScope(run, setup.Reader, setup.Profiles);
            var posted = (await owner.Approve(setup.Id, setup.Kind, "ordinary")).Resource!;
            Assert.Equal(("Posted", "Product"), (posted.Status, posted.Preparation!.Classification.Origin));
            Assert.True(posted.Preparation.AccountsComeFromApprovedRules());
            Assert.True((await owner.Approve(setup.Id, setup.Kind, "ordinary")).IsReplay);
            Assert.Equal(before.Journals + 1, (await InventoryApprovalCounts(run)).Journals);
        }
    }
}
