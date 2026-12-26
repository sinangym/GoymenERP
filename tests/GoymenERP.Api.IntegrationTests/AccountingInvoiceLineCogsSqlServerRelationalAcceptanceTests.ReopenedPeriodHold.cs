using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D264 A2, part 1 (safe hold) on real SQL Server for the inventory cost event: the event delivered twice into a
/// closed-then-reopened period keeps one proposal; its approval reaches the posting store's one write point, which refuses
/// (422 inventory_cost_posting_refused): no journal, no delivery receipt, no posting exception, the proposal stays Prepared and
/// listed; a later redelivery changes nothing. FNS-D265: before any General Manager decision the approval is held first
/// (accounting_cost_correction_general_manager_pending, nothing written). SENTETIK data only.
/// </summary>
public sealed partial class AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D264_safe_hold_an_inventory_cost_event_into_a_reopened_period_waits_prepared_and_redelivery_adds_nothing()
    {
        foreach (var purchase in new[] { false, true })
        {
            await using var run = await Run.Start();
            var period = await run.Period();
            await AccountingPeriodCarrySqlFixture.ReopenAfterCloseAsync(run.Factory, Company, period, Maker, Checker);
            var reader = new RoundedCostReader(run.Source.Facts, new("1", "3"), purchase); var profiles = new MutableCostProfiles();
            var kind = purchase ? AccountingInventoryCostKindV1.PurchaseInvoiceDifference : AccountingInventoryCostKindV1.SalesInvoicedShipment;
            Guid id;
            await using (var scope = run.Open())
            {
                var store = Costs(scope, reader, profiles);
                await store.AcceptAsync(reader.Envelope); await store.AcceptAsync(reader.Envelope);
                id = Assert.Single(await store.ListAsync(kind)).ProposalId;
                await store.PrepareAsync(id, kind, CostPreparation(period), Maker, Fence, Metadata(Maker));
            }
            var before = await InventoryApprovalCounts(run);
            // FNS-D265: both accounts come from approved rules, so no General Manager step is asked. The reopened-period hold alone
            // refuses at the posting store, for the ordinary second person.
            foreach (var key in new[] { "reopened-1", "reopened-2" })
            {
                await using var owner = new InventoryApprovalSqlScope(run, reader, profiles);
                var refused = await owner.Approve(id, kind, key);
                Assert.Equal(AccountingApiStatus.Unprocessable, refused.Status); Assert.Null(refused.Resource);
                Assert.Equal("inventory_cost_posting_refused", refused.Code); owner.AssertClean();
            }
            await using (var scope = run.Open()) await Costs(scope, reader, profiles).AcceptAsync(reader.Envelope);
            var after = await InventoryApprovalCounts(run);
            // Only the two terminal refusal receipts are new: no journal, delivery, proposal version or audit.
            Assert.Equal(before with { Commands = before.Commands + 2 }, after);
            Assert.Equal(0, await run.Count("accounting.PostingExceptions"));
            await using (var scope = run.Open())
            {
                var waiting = Assert.Single(await Costs(scope, reader, profiles).ListAsync(kind), x => x.ProposalId == id);
                Assert.Equal(("Prepared", 2L), (waiting.Status, waiting.Version)); Assert.Null(waiting.JournalId);
            }
        }
    }
}
