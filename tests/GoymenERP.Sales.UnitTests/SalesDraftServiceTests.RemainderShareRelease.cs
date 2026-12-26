using System.Reflection;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// S29 = a and S31 = a on the remainder change. The business examples are scaled onto the synthetic 2.25 kg
/// line (0.9 loaded and shipped): "20 t line, 20 t share, nothing requested, reduced to 12 t → 8 t back" becomes a 2.25 share
/// reduced to 1.8 (0.45 back); "8 t shipped + 10 t open, reduced to 12 t → refused, the share kept" becomes 0.9 shipped + 1.1 open
/// (requested total 2.0) reduced to 1.8 → 409, no release. The store's same-transaction staging and line lock are real-SQL
/// evidence (SalesRemainderChangeSqlServerRelationalAcceptanceTests.ShareRelease); here the service's measurement, the fence it
/// hands the store and the replay are shown. The share store double is SYNTHETIC.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Theory]
    [InlineData("Revise", "1.8", "1.8")]
    [InlineData("Cancel", null, "0.9")]
    public async Task An_approved_remainder_reduction_lowers_the_bound_share_to_the_new_quantity_in_the_approvals_transaction(
        string kind, string? quantity, string kept)
    {
        var (world, order, line) = await RemainderReductionWorldAsync();
        var share = new ShareStore(2.25m);
        var service = world.Service().WithRevisionRequestFit(RequestsOf(order, line, 0m), share.Store);
        await service.RequestRemainderChangeAsync(order, new SalesDraftRemainderChangeRequest("5", line, kind, quantity, "SENTETIK kalan"),
            Metadata("s31-request-" + kind));
        Assert.Empty(share.Releases);

        var approved = await service.ApproveRemainderChangeAsync(order, 1, new SalesDraftRemainderDecisionRequest("6", null),
            Metadata("s31-approve-" + kind));

        var (envelope, release) = Assert.Single(share.Releases);
        var expected = decimal.Parse(kept, System.Globalization.CultureInfo.InvariantCulture);
        // Requested carries the S29 floor: 0.9 shipped + no open request.
        Assert.Equal((order, line, expected, 2.25m, 0.9m, (long?)null),
            (release.OrderId, release.OrderLineId, release.NewQuantity, release.Determination, release.Requested, release.LedgerVersion));
        Assert.Equal((SalesPermissionManifestV1.OrdersApprove, "s31-approve-" + kind), (envelope.PermissionCode, envelope.IdempotencyKey));
        Assert.Equal(1, world.Store.RemainderReleaseTransactions);
        Assert.Equal("7", approved.Detail.Draft.Version);

        // The same key replays the decision: the share is never released twice.
        var replay = await service.ApproveRemainderChangeAsync(order, 1, new SalesDraftRemainderDecisionRequest("6", null),
            Metadata("s31-approve-" + kind));
        Assert.True(replay.IsReplay);
        Assert.Single(share.Releases);
    }

    [Fact]
    public async Task A_reduction_below_shipped_plus_open_requests_is_refused_and_the_share_is_kept()
    {
        var (world, order, line) = await RemainderReductionWorldAsync();
        var share = new ShareStore(2.25m);
        var service = world.Service().WithRevisionRequestFit(RequestsOf(order, line, 2.0m), share.Store);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => service.RequestRemainderChangeAsync(order,
            new SalesDraftRemainderChangeRequest("5", line, "Revise", "1.8", "SENTETIK kalan"), Metadata("s31-floor")));

        Assert.Equal((409, SalesDraftService.RevisionConflictsRequestsCode), (refused.Status, refused.Code));
        Assert.Empty(world.Store.RemainderChanges);
        Assert.Empty(share.Releases);
    }

    [Fact]
    public async Task A_share_at_or_below_the_new_quantity_is_not_released()
    {
        var (world, order, line) = await RemainderReductionWorldAsync();
        var share = new ShareStore(1.8m);
        var service = world.Service().WithRevisionRequestFit(RequestsOf(order, line, 1.5m), share.Store);
        await service.RequestRemainderChangeAsync(order, new SalesDraftRemainderChangeRequest("5", line, "Revise", "1.8", "SENTETIK kalan"),
            Metadata("s31-within-request"));

        var approved = await service.ApproveRemainderChangeAsync(order, 1, new SalesDraftRemainderDecisionRequest("6", null),
            Metadata("s31-within"));

        Assert.Equal("7", approved.Detail.Draft.Version);
        Assert.Empty(share.Releases);
    }

    [Fact]
    public async Task A_share_release_the_store_cannot_make_leaves_the_approval_undone_and_unrecorded()
    {
        var (world, order, line) = await RemainderReductionWorldAsync();
        var share = new ShareStore(2.25m);
        var service = world.Service().WithRevisionRequestFit(RequestsOf(order, line, 0m), share.Store);
        await service.RequestRemainderChangeAsync(order, new SalesDraftRemainderChangeRequest("5", line, "Revise", "1.8", "SENTETIK kalan"),
            Metadata("s31-race-request"));
        share.Failure = new SalesDraftStoreException(SalesDraftStoreCodes.ConcurrentChange, "SENTETIK: the request ledger moved");

        var raced = await Assert.ThrowsAsync<SalesDraftServiceException>(() => service.ApproveRemainderChangeAsync(order, 1,
            new SalesDraftRemainderDecisionRequest("6", null), Metadata("s31-race")));

        Assert.Equal((409, "concurrent_change"), (raced.Status, raced.Code));
        var changes = await service.GetRemainderChangesAsync(order);
        Assert.Equal("6", changes.DraftVersion);
        // (The fake store's rollback of the in-memory change is SYNTHETIC; the real rollback is the SQL fact's evidence.)

        // Not a recorded terminal answer: the store's concurrent change is answered from the winner or as 409 concurrent_change,
        // and the same key may retry. The in-memory rollback is SYNTHETIC; the real-SQL fact shows nothing of the attempt stays.
        Assert.Single(share.Releases);
    }

    /// <summary>A SYNTHETIC commitment store: answers the line's determination and records each share release it is asked for.</summary>
    private sealed class ShareStore
    {
        public ShareStore(decimal determination)
        {
            Store = DispatchProxy.Create<ISalesContractCommitmentStore, ShareProxy>();
            ((ShareProxy)(object)Store).Owner = this;
            Determination = determination;
        }

        public decimal Determination { get; }

        public Exception? Failure { get; set; }

        public List<(SalesDraftWriteEnvelope Envelope, SalesRemainderShareRelease Release)> Releases { get; } = [];

        public ISalesContractCommitmentStore Store { get; }
    }

    public class ShareProxy : DispatchProxy
    {
        internal object? Owner { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var owner = (ShareStore)Owner!;
            switch (targetMethod!.Name)
            {
                case nameof(ISalesContractCommitmentStore.FindLineDeterminationAsync):
                    return Task.FromResult<decimal?>(owner.Determination);
                case nameof(ISalesContractCommitmentStore.ReleaseShareWithinRemainderAsync):
                    owner.Releases.Add(((SalesDraftWriteEnvelope)args![0]!, (SalesRemainderShareRelease)args[1]!));
                    return owner.Failure is { } failure ? Task.FromException(failure) : Task.CompletedTask;
                default:
                    throw new InvalidOperationException("SENTETIK: only the determination and the share release are used");
            }
        }
    }
}
