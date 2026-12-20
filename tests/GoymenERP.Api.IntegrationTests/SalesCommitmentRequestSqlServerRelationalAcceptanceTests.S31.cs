using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S31 = a (Sinan, 20 Dec 2026) against a REAL SQL Server and the REAL host composition (registered sales order line lock): an
/// approved remainder reduction lowers the line's bound bağlantı share to the new quantity in the decision's OWN transaction and
/// single save. Example: a 20 t line with a 20 t share, nothing requested, reduced to 12 t → 8 t back to the bağlantı; the same key
/// replays the decision and releases nothing twice. A share release whose fence moved (a shipment request recorded after the
/// approval's read) refuses as a concurrent change and leaves the decision, the line and the share untouched. The remainder floor
/// (2 t loaded and shipped) is synthetic; SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    private static readonly SalesDraftStateAudit RemainderAudit =
        new("sales.order-draft.remainder-change-approved.v1", "ApproveRemainderChange", "SENTETIK S31 kalan onayı");

    [SqlServerFact]
    public async Task S31_an_approved_remainder_reduction_releases_the_share_above_the_new_quantity_in_the_same_save_once_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (draft, line, contractId) = await RemainderWithShareAsync(run, "s31");
        var versionBefore = await run.ScalarAsync<long>("SELECT [Version] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c",
            ("@c", contractId));
        var envelope = run.Envelope("s31-approve", Approver, SalesPermissionManifestV1.OrdersApprove);
        var release = new SalesRemainderShareRelease(draft.Id, line, 12m, 20m, 0m, null);

        await using (var scope = run.Scope())
        {
            var approved = await ApproveRemainderAsync(scope.Store, envelope, draft, release);
            Assert.Equal(SalesDraftWriteOutcome.Recorded, approved!.Outcome);
            var replay = await ApproveRemainderAsync(scope.Store, envelope, draft, release);
            Assert.Equal(SalesDraftWriteOutcome.Replayed, replay!.Outcome);
        }

        Assert.Equal(12m, await run.ScalarAsync<decimal>("SELECT [Quantity] FROM [sales].[DraftLines] WHERE [LineId] = @l", ("@l", line)));
        Assert.Equal((12m, -8m, 4), (
            await run.ScalarAsync<decimal>(LastRevision("[Quantity]"), ("@l", line)),
            await run.ScalarAsync<decimal>(LastRevision("[Delta]"), ("@l", line)),
            await run.ScalarAsync<int>(LastRevision("[Change]"), ("@l", line))));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[ContractAllocationRevisions] WHERE [OrderLineId] = @l",
            ("@l", line)));
        Assert.Equal((12m, versionBefore + 1), (
            await run.ScalarAsync<decimal>("SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId)),
            await run.ScalarAsync<long>("SELECT [Version] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] = N'sales.contract.allocation-released-by-remainder.v1' "
            + "AND [EntityId] = @c", ("@c", contractId.ToString("D"))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftRemainderDecisions] WHERE [DraftId] = @d",
            ("@d", draft.Id)));
    }

    [SqlServerFact]
    public async Task S31_a_share_release_whose_request_fence_moved_refuses_and_leaves_the_decision_the_line_and_the_share_untouched_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        // A 5 t request is recorded before the remainder request; the approval's fence still says "no requests" (a stale read).
        var (draft, line, contractId) = await RemainderWithShareAsync(run, "s31-race", requested: 5m);
        var orderVersion = await run.RowVersionAsync(draft.Id);
        var key = "s31-race-approve";
        await using (var scope = run.Scope())
        {
            var raced = await Assert.ThrowsAsync<SalesDraftStoreException>(() => ApproveRemainderAsync(scope.Store,
                run.Envelope(key, Approver, SalesPermissionManifestV1.OrdersApprove), draft,
                new SalesRemainderShareRelease(draft.Id, line, 12m, 20m, 0m, null)));
            Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, raced.Code);
        }

        Assert.Equal(20m, await run.ScalarAsync<decimal>("SELECT [Quantity] FROM [sales].[DraftLines] WHERE [LineId] = @l", ("@l", line)));
        Assert.Equal(20m, await run.ScalarAsync<decimal>(LastRevision("[Quantity]"), ("@l", line)));
        Assert.Equal(20m, await run.ScalarAsync<decimal>(
            "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftRemainderDecisions] WHERE [DraftId] = @d",
            ("@d", draft.Id)));
        Assert.Equal(orderVersion, await run.RowVersionAsync(draft.Id));
    }

    private static string LastRevision(string column) =>
        $"SELECT TOP (1) {column} FROM [sales].[ContractAllocationRevisions] WHERE [OrderLineId] = @l ORDER BY [Revision] DESC";

    /// <summary>A 20 t approved order line bound 20 t to an active bağlantı, with a pending remainder reduction to 12 t.</summary>
    private static async Task<(SalesOrderDraft Draft, Guid Line, Guid ContractId)> RemainderWithShareAsync(Run run, string key,
        decimal? requested = null)
    {
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var draft = await run.ApprovedDraftAsync(key, party, account, "20");
        var line = Assert.Single(draft.Lines).Id;
        var contractId = await run.ActiveCommitmentAsync(party, account, key);
        await using var scope = run.Scope();
        var bound = await scope.Store.ChangeCommitmentAsync(run.Envelope($"{key}-bind", Seller, SalesPermissionManifestV1.ContractsWrite),
            Hash($"{key}-bind"), SalesContractCommitmentCommands.BindV1, contractId,
            (commitment, now) => commitment.Bind(1, Guid.NewGuid(), SalesContractBindableLine.Of(draft, line)!, 20m, Seller, now), Audit,
            requestFences: [new SalesShipmentRequestLedgerFence(line, null)]);
        Assert.Equal(20m, bound!.Commitment.AllocatedQuantity);
        if (requested is { } quantity)
        {
            var open = SalesShipmentRequestLine.Of(draft, line)! with { DeterminedQuantity = 20m };
            await scope.Store.ChangeShipmentRequestsAsync(run.Envelope($"{key}-request", Seller, RequestPermission), Hash($"{key}-request"),
                SalesShipmentRequestCommands.RequestV1, draft.Id, line, KgUnit,
                (ledger, now) => ledger.Request(0, Guid.NewGuid(), open, quantity, Day, null, Seller, now), Audit,
                new SalesOrderVersionFence(draft.Id, draft.Version), default, new SalesDeterminationFence(line, 20m));
        }

        var current = (await scope.Store.FindDraftAsync(draft.Id))!;
        var pending = await scope.Store.ChangeRemainderAsync(run.Envelope($"{key}-remainder", Seller, SalesPermissionManifestV1.OrdersQuantityWrite),
            Hash($"{key}-remainder"), SalesDraftCommands.RequestRemainderChangeV1, draft.Id,
            (order, now) => order.RequestRemainderChange(current.Version, line, RemainderChangeKind.Revise, "12", 12m, "SENTETIK kalan",
                SyntheticFloor, Seller, now),
            new("sales.order-draft.remainder-change-requested.v1", "RequestRemainderChange", "SENTETIK kalan"), (_, _) => Task.CompletedTask);
        return (pending!.Draft, line, contractId);
    }

    private static readonly RemainderFloor SyntheticFloor = new(2m, 2m, 2m);

    private static Task<SalesDraftStateResult?> ApproveRemainderAsync(SalesStore store,
        SalesDraftWriteEnvelope envelope, SalesOrderDraft pending, SalesRemainderShareRelease release) =>
        store.ChangeRemainderAsync(envelope, Hash(envelope.IdempotencyKey), SalesDraftCommands.ApproveRemainderChangeV1, pending.Id,
            (order, now) => order.ApproveRemainderChange(pending.Version, 1, SyntheticFloor, envelope.ActorId, now), RemainderAudit,
            (_, _) => Task.CompletedTask, default,
            (_, _, token) => store.ReleaseShareWithinRemainderAsync(envelope, release, token));
}
