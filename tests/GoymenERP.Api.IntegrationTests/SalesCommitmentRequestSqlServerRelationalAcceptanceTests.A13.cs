using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A13 against a REAL SQL Server: the S31 share release reads the line's shipped quantity again only
/// AFTER it holds the sales order line lock (the application lock is visible in sys.dm_tran_locks while the read runs), and a shipped
/// quantity that moved since the approval measured its floor refuses as a concurrent change: the decision, the line and the share stay
/// as they were. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A13_the_share_release_reads_shipped_again_under_the_line_lock_and_a_moved_shipment_refuses_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (draft, line, contractId) = await RemainderWithShareAsync(run, "a13-shipped");
        var orderVersion = await run.RowVersionAsync(draft.Id);
        var heldLocks = -1;
        var fence = new SalesShippedFence(2m, async _ =>
        {
            heldLocks = await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_tran_locks "
                + "WHERE resource_type = N'APPLICATION' AND request_mode = N'X' AND request_status = N'GRANT'");
            return 3m;
        });

        await using (var scope = run.Scope())
        {
            var raced = await Assert.ThrowsAsync<SalesDraftStoreException>(() => ApproveRemainderAsync(scope.Store,
                run.Envelope("a13-shipped-approve", Approver, SalesPermissionManifestV1.OrdersApprove), draft,
                new SalesRemainderShareRelease(draft.Id, line, 12m, 20m, 0m, null, fence)));
            Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, raced.Code);
        }

        Assert.True(heldLocks >= 1, $"the shipped read ran without the line lock ({heldLocks})");
        Assert.Equal(20m, await run.ScalarAsync<decimal>("SELECT [Quantity] FROM [sales].[DraftLines] WHERE [LineId] = @l", ("@l", line)));
        Assert.Equal(20m, await run.ScalarAsync<decimal>(
            "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftRemainderDecisions] WHERE [DraftId] = @d", ("@d", draft.Id)));
        Assert.Equal(orderVersion, await run.RowVersionAsync(draft.Id));

        // The same shipped quantity read again under the lock releases as before (S31).
        await using (var scope = run.Scope())
        {
            var approved = await ApproveRemainderAsync(scope.Store, run.Envelope("a13-shipped-approve-2", Approver,
                SalesPermissionManifestV1.OrdersApprove), draft,
                new SalesRemainderShareRelease(draft.Id, line, 12m, 20m, 0m, null, new SalesShippedFence(2m, _ => Task.FromResult<decimal?>(2m))));
            Assert.Equal(SalesDraftWriteOutcome.Recorded, approved!.Outcome);
        }

        Assert.Equal(12m, await run.ScalarAsync<decimal>(
            "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId)));
    }
}
