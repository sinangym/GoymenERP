using System.Data.Common;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A11 = a against a REAL SQL Server and the host's registered sales order line lock: an order
/// cancellation or closure gives the bound bağlantı share back in the command's OWN transaction and single save. Cancel: a 20 t share
/// with an 18 t open shipment request and nothing shipped → 20 t back in the same commit; the next bind of another line can use it
/// at once. Close: a 20 t share with 8 t shipped → 8 t kept, 12 t back. A command that rolls back leaves the share as it was. A
/// shipment recorded after the closure read the shipped quantity refuses (concurrent change, nothing written); while an increase
/// approval holds the line lock the cancellation refuses with nothing written, and after it commits the cancellation releases the
/// increased share. The shipped answer is the delivery owner's, given synthetically at the store boundary. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    private static readonly SalesDraftStateAudit A11CancelledAudit = new("sales.order-draft.cancelled.v1", "Cancel", "SENTETIK A11 iptal");

    private static readonly SalesDraftStateAudit A11ForceClosedAudit = new("sales.order-draft.force-closed.v1", "ForceClose", "SENTETIK A11 kapanış");

    [SqlServerFact]
    public async Task A11_a_cancelled_order_gives_its_whole_share_back_in_the_same_commit_and_the_share_is_bindable_at_once_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (draft, line, contractId) = await A11OrderWithShareAsync(run, "a11-cancel", shareOf: 20m, requested: 18m);
        var versionBefore = await CommitmentVersionAsync(run, contractId);

        await using (var scope = run.Scope())
        {
            var cancelled = await A11CancelAsync(run, scope.Store, draft, [line]);
            Assert.Equal(SalesDraftWriteOutcome.Recorded, cancelled!.Outcome);
        }

        Assert.Equal((0m, -20m, (int)SalesContractAllocationChange.Released), (
            await run.ScalarAsync<decimal>(LastRevision("[Quantity]"), ("@l", line)),
            await run.ScalarAsync<decimal>(LastRevision("[Delta]"), ("@l", line)),
            await run.ScalarAsync<int>(LastRevision("[Change]"), ("@l", line))));
        Assert.Equal((0m, versionBefore + 1), (await AllocatedAsync(run, contractId), await CommitmentVersionAsync(run, contractId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] "
            + "WHERE [EventType] = N'sales.contract.allocation-released-by-order-end.v1' AND [EntityId] = @c", ("@c", contractId.ToString("D"))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftCancellations] WHERE [DraftId] = @d", ("@d", draft.Id)));

        // The read and the next increase see the released share at once: another order takes the whole 100 t bağlantı.
        var other = await run.ApprovedDraftAsync("a11-cancel-other", draft.Header.PartyId, draft.Header.CompanyAccountId, "100");
        var otherLine = Assert.Single(other.Lines).Id;
        await using (var scope = run.Scope())
        {
            var bound = await scope.Store.ChangeCommitmentAsync(run.Envelope("a11-cancel-rebind", Seller, SalesPermissionManifestV1.ContractsWrite),
                Hash("a11-cancel-rebind"), SalesContractCommitmentCommands.BindV1, contractId,
                (commitment, now) => commitment.Bind(versionBefore + 1, Guid.NewGuid(), SalesContractBindableLine.Of(other, otherLine)!, 100m,
                    Seller, now), Audit, requestFences: [new SalesShipmentRequestLedgerFence(otherLine, null)]);
            Assert.Equal(100m, bound!.Commitment.AllocatedQuantity);
        }
    }

    [SqlServerFact]
    public async Task A11_a_closed_order_keeps_the_shipped_8_t_and_gives_12_t_back_in_the_same_commit_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (draft, line, contractId) = await A11OrderWithShareAsync(run, "a11-close", shareOf: 20m, requested: null);

        await using (var scope = run.Scope())
        {
            var closed = await A11ForceCloseAsync(run, scope.Store, draft, line, shipped: 8m, shippedAgain: 8m);
            Assert.Equal(SalesDraftWriteOutcome.Recorded, closed!.Outcome);
        }

        Assert.Equal((8m, -12m), (
            await run.ScalarAsync<decimal>(LastRevision("[Quantity]"), ("@l", line)),
            await run.ScalarAsync<decimal>(LastRevision("[Delta]"), ("@l", line))));
        Assert.Equal(8m, await AllocatedAsync(run, contractId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftForceClosures] WHERE [DraftId] = @d", ("@d", draft.Id)));
    }

    [SqlServerFact]
    public async Task A11_a_rolled_back_cancellation_and_a_closure_raced_by_a_shipment_leave_the_share_and_the_order_untouched_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (draft, line, contractId) = await A11OrderWithShareAsync(run, "a11-rollback", shareOf: 20m, requested: null);
        var orderVersion = await run.RowVersionAsync(draft.Id);

        await using (var scope = run.Scope())
        {
            // The release is staged, then the decision refuses (a stale expected version): the transaction rolls back.
            await Assert.ThrowsAnyAsync<Exception>(() => A11CancelAsync(run, scope.Store, draft, [line], expectedVersion: draft.Version + 7));
        }

        await using (var scope = run.Scope())
        {
            // The closure read 8 t shipped; the delivery owner answers 9 t under the lock (a shipment in between): refused.
            var raced = await Assert.ThrowsAsync<SalesDraftStoreException>(() =>
                A11ForceCloseAsync(run, scope.Store, draft, line, shipped: 8m, shippedAgain: 9m));
            Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, raced.Code);
        }

        Assert.Equal(20m, await run.ScalarAsync<decimal>(LastRevision("[Quantity]"), ("@l", line)));
        Assert.Equal(20m, await AllocatedAsync(run, contractId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[ContractAllocationRevisions] WHERE [OrderLineId] = @l", ("@l", line)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftCancellations] WHERE [DraftId] = @d", ("@d", draft.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftForceClosures] WHERE [DraftId] = @d", ("@d", draft.Id)));
        Assert.Equal(orderVersion, await run.RowVersionAsync(draft.Id));
    }

    [SqlServerFact]
    public async Task A11_a_cancellation_refuses_while_an_increase_holds_the_line_lock_and_afterwards_releases_the_increased_share_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (draft, line, contractId) = await A11OrderWithShareAsync(run, "a11-lock", shareOf: 15m, requested: null);

        // An increase approval of the same line holds the line lock in its own transaction (15 → 20 t).
        await using (var holder = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await holder.OpenAsync();
            await using var holding = await holder.BeginTransactionAsync();
            using var lockScope = run.Factory.Services.CreateScope();
            lockScope.ServiceProvider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>().Set(Company);
            await lockScope.ServiceProvider.GetRequiredService<ISalesOrderLineSerializationLockBinderV1>()
                .Bind(holder, (DbTransaction)holding).AcquireAsync(line);

            await using (var scope = run.Scope())
            {
                var busy = await Assert.ThrowsAsync<SalesDraftStoreException>(() => A11CancelAsync(run, scope.Store, draft, [line]));
                Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, busy.Code);
            }

            Assert.Equal(15m, await AllocatedAsync(run, contractId));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftCancellations] WHERE [DraftId] = @d", ("@d", draft.Id)));
            await holding.RollbackAsync();
        }

        await using (var scope = run.Scope())
        {
            var allocation = await run.ScalarAsync<Guid>(LastRevision("[AllocationId]"), ("@l", line));
            await scope.Store.ChangeCommitmentAsync(run.Envelope("a11-lock-increase", Seller, SalesPermissionManifestV1.ContractsWrite),
                Hash("a11-lock-increase"), SalesContractCommitmentCommands.ReviseV1, contractId,
                (commitment, now) => commitment.Revise(commitment.Version, allocation, SalesContractBindableLine.Of(draft, line)!, 20m, Seller,
                    "SENTETIK artış", now), Audit, requestFences: [new SalesShipmentRequestLedgerFence(line, null)]);
        }

        Assert.Equal(20m, await AllocatedAsync(run, contractId));
        await using (var scope = run.Scope())
        {
            var current = (await scope.Store.FindDraftAsync(draft.Id))!;
            await A11CancelAsync(run, scope.Store, current, [line], key: "a11-lock-cancel-again");
        }

        Assert.Equal((0m, 0m), (await run.ScalarAsync<decimal>(LastRevision("[Quantity]"), ("@l", line)), await AllocatedAsync(run, contractId)));
    }

    private static Task<decimal> AllocatedAsync(Run run, Guid contractId) => run.ScalarAsync<decimal>(
        "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId));

    private static Task<long> CommitmentVersionAsync(Run run, Guid contractId) => run.ScalarAsync<long>(
        "SELECT [Version] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId));

    /// <summary>A 20 t approved line bound <paramref name="shareOf"/> to a 100 t bağlantı, optionally with an open shipment request.</summary>
    private static async Task<(SalesOrderDraft Draft, Guid Line, Guid ContractId)> A11OrderWithShareAsync(Run run, string key, decimal shareOf,
        decimal? requested)
    {
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var draft = await run.ApprovedDraftAsync(key, party, account, "20");
        var line = Assert.Single(draft.Lines).Id;
        var contractId = await run.ActiveCommitmentAsync(party, account, key);
        await using var scope = run.Scope();
        await scope.Store.ChangeCommitmentAsync(run.Envelope($"{key}-bind", Seller, SalesPermissionManifestV1.ContractsWrite),
            Hash($"{key}-bind"), SalesContractCommitmentCommands.BindV1, contractId,
            (commitment, now) => commitment.Bind(1, Guid.NewGuid(), SalesContractBindableLine.Of(draft, line)!, shareOf, Seller, now), Audit,
            requestFences: [new SalesShipmentRequestLedgerFence(line, null)]);
        if (requested is { } quantity)
        {
            var open = SalesShipmentRequestLine.Of(draft, line)! with { DeterminedQuantity = shareOf };
            await scope.Store.ChangeShipmentRequestsAsync(run.Envelope($"{key}-request", Seller, RequestPermission), Hash($"{key}-request"),
                SalesShipmentRequestCommands.RequestV1, draft.Id, line, KgUnit,
                (ledger, now) => ledger.Request(0, Guid.NewGuid(), open, quantity, Day, null, 0m, Seller, now), Audit,
                new SalesOrderVersionFence(draft.Id, draft.Version), default, new SalesDeterminationFence(line, shareOf));
        }

        return ((await scope.Store.FindDraftAsync(draft.Id))!, line, contractId);
    }

    private static Task<SalesDraftStateResult?> A11CancelAsync(Run run, SalesStore store, SalesOrderDraft draft, IReadOnlyList<Guid> lines,
        long? expectedVersion = null, string? key = null)
    {
        var envelope = run.Envelope(key ?? $"a11-cancel-{draft.Id:N}", Approver, SalesPermissionManifestV1.OrdersApprove);
        return store.CancelDraftAsync(envelope, Hash(envelope.IdempotencyKey), SalesDraftCommands.CancelV1, draft.Id,
            (d, impact, now) => d.Cancel(expectedVersion ?? draft.Version, Approver, "SENTETIK iptal", impact, now), A11CancelledAudit,
            (_, _) => Task.FromResult(new CancellationImpactSnapshot(new string('e', 64),
                [new(SalesCancellationImpactSourcesV1.ActiveAllocations, SalesCancellationImpactStatusesV1.None)])),
            (_, _, token) => store.ReleaseSharesOnOrderEndAsync(envelope,
                new SalesOrderEndShareRelease(draft.Id, SalesOrderEndKind.Cancelled, [.. lines.Select(id => new SalesOrderEndLineShare(id, 0m))]),
                token));
    }

    private static Task<SalesDraftStateResult?> A11ForceCloseAsync(Run run, SalesStore store, SalesOrderDraft draft, Guid line, decimal shipped,
        decimal shippedAgain)
    {
        var envelope = run.Envelope($"a11-close-{draft.Id:N}-{shippedAgain}", Approver, SalesPermissionManifestV1.OrdersApprove);
        return store.ForceCloseDraftAsync(envelope, Hash(envelope.IdempotencyKey), SalesDraftCommands.ForceCloseV1, draft.Id,
            (d, plan, now) => d.ForceClose(draft.Version, Approver, "SENTETIK kapanış", plan.Impact, plan.Lines, now), A11ForceClosedAudit,
            (_, _) => Task.FromResult(new SalesForceClosurePlan(new ForceClosureImpactSnapshot(new string('e', 64),
                [new(SalesCancellationImpactSourcesV1.ActiveAllocations, SalesCancellationImpactStatusesV1.None, false)]),
                [new ForceClosureLineInput(line, shipped)])),
            default,
            (_, token) => store.ReleaseSharesOnOrderEndAsync(envelope, new SalesOrderEndShareRelease(draft.Id, SalesOrderEndKind.Closed,
                [new SalesOrderEndLineShare(line, shipped)],
                _ => Task.FromResult<IReadOnlyDictionary<Guid, decimal?>>(new Dictionary<Guid, decimal?> { [line] = shippedAgain })), token));
    }
}
