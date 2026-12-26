using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-010: the service half of the remaining-share read; the sums over stored orders are the real SQL test's.</summary>
public sealed partial class PurchasingServiceTests
{
    [Fact]
    public async Task Request_sourcing_answers_the_remaining_share_and_drafts_do_not_reduce_it()
    {
        var world = new World();
        var (id, lineId) = await SourcingRequestAsync(world);
        Guid approved = Guid.NewGuid(), draft = Guid.NewGuid();
        world.Store.Sourcing = [new(lineId, 600.000000m, 401.000000m,
            [new(approved, "SENTETIK-1", PurchaseOrderStatus.Approved, Guid.NewGuid(), 600.000000m), new(draft, null, PurchaseOrderStatus.Draft, Guid.NewGuid(), 401.000000m)])];

        var view = await world.Service().GetRequestSourcingAsync(id);

        Assert.Equal((id, "Draft"), (view.RequestId, view.RequestStatus));
        var line = Assert.Single(view.Lines);
        Assert.Equal((lineId, 1, "1000", "600", "401", "400"),
            (line.LineId, line.LineNo, line.RequestedQuantity, line.OrderedQuantity, line.DraftQuantity, line.RemainingQuantity));
        Assert.Equal([(approved, "Approved", "600"), (draft, "Draft", "401")], line.Orders.Select(order => (order.OrderId, order.OrderStatus, order.Quantity)));
    }

    [Fact]
    public async Task Request_sourcing_of_a_line_without_orders_is_the_whole_quantity()
    {
        var world = new World();
        var (id, _) = await SourcingRequestAsync(world);
        world.Store.Sourcing = [];
        var line = Assert.Single((await world.Service().GetRequestSourcingAsync(id)).Lines);
        Assert.Equal(("0", "0", "1000"), (line.OrderedQuantity, line.DraftQuantity, line.RemainingQuantity));
        Assert.Empty(line.Orders);
    }

    [Fact]
    public async Task Request_sourcing_refuses_without_permission_for_an_unknown_request_and_when_it_cannot_be_measured()
    {
        var world = new World();
        var (id, _) = await SourcingRequestAsync(world);
        Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().GetRequestSourcingAsync(id))).Status);
        world.Store.Sourcing = [];
        Assert.Equal(404, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().GetRequestSourcingAsync(Guid.NewGuid()))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().GetRequestSourcingAsync(Guid.Empty))).Status);
        world.Authority.Granted = false;
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().GetRequestSourcingAsync(id))).Status);
    }

    [Fact]
    public async Task Request_sourcing_names_the_product_and_todays_purchasable_version_and_an_owner_fault_only_drops_that_field()
    {
        var world = new World();
        var (id, _) = await SourcingRequestAsync(world);
        world.Store.Sourcing = [];
        var display = new FakeProductDisplay();

        var named = Assert.Single((await world.Service().WithProductDisplays(display).GetRequestSourcingAsync(id)).Lines);
        Assert.Equal(("SENTETIK-URUN", "Sentetik bant", "4", null), (named.ProductCode, named.ProductName,
            named.PurchasableProductVersion, named.ProductUnavailableReason));
        Assert.Equal("1000", named.RemainingQuantity);
        Assert.Equal([named.ProductId], display.Asked);

        world.Products.Fault = "not-purchasable";
        var refused = Assert.Single((await world.Service().WithProductDisplays(display).GetRequestSourcingAsync(id)).Lines);
        Assert.Equal(("SENTETIK-URUN", null, "not_purchasable"), (refused.ProductCode, refused.PurchasableProductVersion,
            refused.ProductUnavailableReason));
        world.Products.Fault = "denied";
        Assert.Equal(PurchaseRequestSourcingProductReasonsV1.SelectionDenied,
            Assert.Single((await world.Service().WithProductDisplays(display).GetRequestSourcingAsync(id)).Lines).ProductUnavailableReason);
        world.Products.Fault = "throws";
        Assert.Equal(PurchaseRequestSourcingProductReasonsV1.EligibilityUnavailable,
            Assert.Single((await world.Service().WithProductDisplays(display).GetRequestSourcingAsync(id)).Lines).ProductUnavailableReason);
        world.Products.Fault = "";

        foreach (var (outcome, reason) in new[]
                 {
                     (PurchasingProductDisplayOutcomeV1.Forbidden, PurchaseRequestSourcingProductReasonsV1.DisplayForbidden),
                     (PurchasingProductDisplayOutcomeV1.NotFound, PurchaseRequestSourcingProductReasonsV1.NotFound),
                     (PurchasingProductDisplayOutcomeV1.Unavailable, PurchaseRequestSourcingProductReasonsV1.DisplayUnavailable),
                 })
        {
            var line = Assert.Single((await world.Service().WithProductDisplays(new FakeProductDisplay { Outcome = outcome })
                .GetRequestSourcingAsync(id)).Lines);
            Assert.Equal((null, null, null, reason), (line.ProductCode, line.ProductName, line.PurchasableProductVersion,
                line.ProductUnavailableReason));
            Assert.Equal("1000", line.RemainingQuantity);
        }

        var plain = Assert.Single((await world.Service().GetRequestSourcingAsync(id)).Lines);
        Assert.Equal((null, PurchaseRequestSourcingProductReasonsV1.DisplayUnavailable), (plain.ProductCode, plain.ProductUnavailableReason));
    }

    /// <summary>A SYNTHETIC Product identity owner.</summary>
    private sealed class FakeProductDisplay : IPurchasingProductDisplayPortV1
    {
        public PurchasingProductDisplayOutcomeV1 Outcome { get; init; } = PurchasingProductDisplayOutcomeV1.Available;
        public List<Guid> Asked { get; } = [];

        public Task<PurchasingProductDisplayV1> ReadAsync(Guid companyId, Guid productId, CancellationToken cancellationToken = default)
        {
            Asked.Add(productId);
            return Task.FromResult(Outcome == PurchasingProductDisplayOutcomeV1.Available
                ? new PurchasingProductDisplayV1(Outcome, productId, "4", "SENTETIK-URUN", "Sentetik bant")
                : new PurchasingProductDisplayV1(Outcome, productId, null, null, null));
        }
    }

    private static async Task<(Guid RequestId, Guid LineId)> SourcingRequestAsync(World world)
    {
        var created = await world.Service().CreateRequestAsync(RequestOf("1000"), Metadata("k-sourcing-request"));
        return (created.Detail.Request.Id, created.Detail.Lines[0].LineId);
    }

    private sealed partial class FakeStore
    {
        /// <summary>Null: this store cannot measure the shares.</summary>
        public IReadOnlyList<StoredRequestLineSourcing>? Sourcing { get; set; }

        public Task<IReadOnlyList<StoredRequestLineSourcing>> ListRequestSourcingAsync(Guid requestId, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default) =>
            Sourcing is { } answer
                ? Task.FromResult(answer)
                : Task.FromException<IReadOnlyList<StoredRequestLineSourcing>>(new PurchasingServiceException(503, "service_unavailable"));
    }
}
