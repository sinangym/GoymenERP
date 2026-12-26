using System.Reflection;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// A11 = a: a cancellation and a force-closure hand the bound-share release to the bağlantı store inside
/// their own transaction hook — the cancellation keeps nothing on every line; a closure keeps the shipped quantity the loading owner
/// answers and gives the store a way to read it again under the line lock. Without the composed bağlantı store nothing is asked.
/// The store's own locking, fences and staging are proven on real SQL (SalesCommitmentRequestSqlServerRelationalAcceptanceTests.A11).
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task A11_a_cancellation_releases_every_line_s_share_to_zero_in_its_transaction_hook()
    {
        var world = new World();
        var approved = await ApprovedAsync(world);
        Owners(world);
        var shares = new OrderEndShares();
        var service = world.Service().WithRevisionRequestFit(RequestsOf(approved.Draft.Id, approved.Lines[0].LineId, 0m), shares.Store);
        var preview = await service.GetCancellationImpactAsync(approved.Draft.Id);

        await service.CancelDraftAsync(approved.Draft.Id, new SalesDraftCancelRequest("4", "SENTETIK iptal", preview.ImpactToken),
            Metadata("a11-cancel"));

        var release = Assert.Single(shares.Releases);
        Assert.Equal((approved.Draft.Id, SalesOrderEndKind.Cancelled, null as object), (release.OrderId, release.Kind, (object?)release.ShippedAgainAsync));
        Assert.Equal(approved.Lines.Select(line => (line.LineId, 0m)), release.Lines.Select(line => (line.OrderLineId, line.Kept)));
    }

    [Fact]
    public async Task A11_a_force_closure_keeps_the_shipped_quantity_and_reads_it_again_for_the_store()
    {
        var world = new World();
        var approved = await ApprovedAsync(world);
        var line = approved.Lines[0].LineId;
        Owners(world);
        var shares = new OrderEndShares();
        var service = world.Service().WithRevisionRequestFit(RequestsOf(approved.Draft.Id, line, 0m), shares.Store);
        var preview = await service.GetForceCloseImpactAsync(approved.Draft.Id);

        await service.ForceCloseDraftAsync(approved.Draft.Id, new SalesDraftForceCloseRequest("4", "SENTETIK kapanış", preview.ImpactToken),
            Metadata("a11-close"));

        var release = Assert.Single(shares.Releases);
        Assert.Equal((SalesOrderEndKind.Closed, line, 0m), (release.Kind, Assert.Single(release.Lines).OrderLineId, release.Lines[0].Kept));
        Assert.Equal(0m, (await release.ShippedAgainAsync!(CancellationToken.None))[line]);
    }

    [Fact]
    public async Task A11_without_the_composed_commitment_store_a_cancellation_asks_no_share_release()
    {
        var world = new World();
        var approved = await ApprovedAsync(world);
        Owners(world);
        var preview = await world.Service().GetCancellationImpactAsync(approved.Draft.Id);

        var cancelled = await world.Service().CancelDraftAsync(approved.Draft.Id,
            new SalesDraftCancelRequest("4", "SENTETIK iptal", preview.ImpactToken), Metadata("a11-off"));

        Assert.Equal("Cancelled", cancelled.Detail.Draft.State);
    }

    /// <summary>A SYNTHETIC bağlantı store: answers no determination and records every order-end release it is handed.</summary>
    private sealed class OrderEndShares
    {
        public OrderEndShares()
        {
            Store = DispatchProxy.Create<ISalesContractCommitmentStore, Recorder>();
            ((Recorder)(object)Store).Owner = this;
        }

        public ISalesContractCommitmentStore Store { get; }

        public List<SalesOrderEndShareRelease> Releases { get; } = [];

        public class Recorder : DispatchProxy
        {
            internal OrderEndShares? Owner { get; set; }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name switch
            {
                nameof(ISalesContractCommitmentStore.ReleaseSharesOnOrderEndAsync) => Record((SalesOrderEndShareRelease)args![1]!),
                nameof(ISalesContractCommitmentStore.FindLineDeterminationAsync) => Task.FromResult<decimal?>(null),
                _ => throw new InvalidOperationException("SENTETIK: only the order-end release is expected"),
            };

            private Task Record(SalesOrderEndShareRelease release)
            {
                Owner!.Releases.Add(release);
                return Task.CompletedTask;
            }
        }
    }
}
