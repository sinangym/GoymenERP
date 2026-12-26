using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// AG-006 / ROL-D60: what the real-SQL acceptance does not reach — a scope that changes while a list is read, and a stored answer of a
/// key whose record the actor no longer sees. The proposed name is bound to a catalogued one (<see cref="AllRecords"/>).
/// </summary>
public sealed partial class PurchasingServiceTests
{
    private const string AllRecords = ErpPermissions.OrganizationSitesRead;

    [Fact]
    public async Task A_key_replayed_after_the_all_records_grant_was_lost_does_not_tell_the_stored_answer()
    {
        var world = new World();
        world.Bindings = world.Bindings with { RecordsAllReadPermission = AllRecords };
        var id = await SubmittedAsync(world);
        // The approver prepared nothing: only the "all" name opens the request to them.
        await world.ApproveRequestAsApprover(id, "3");
        Assert.True((await world.ApproveRequestAsApprover(id, "3")).IsReplay);

        world.Authority.Denied.Add(AllRecords);
        var hidden = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.ApproveRequestAsApprover(id, "3"));
        Assert.Equal((404, "not_found", false), (hidden.Status, hidden.Code, hidden.IsReplay));
        // Its preparer still sees it.
        Assert.Equal(id, (await world.Service().GetRequestDetailAsync(id)).Request.Id);
    }

    [Fact]
    public async Task An_order_from_a_request_the_actor_does_not_see_is_refused_like_one_from_an_unknown_request()
    {
        var world = new World();
        world.Bindings = world.Bindings with { RecordsAllReadPermission = AllRecords };
        var created = await world.Service().CreateRequestAsync(RequestOf("100"), Metadata("vis-req"));
        var (id, line) = (created.Detail.Request.Id, created.Detail.Lines[0].LineId);
        await world.Service().SubmitRequestAsync(id, new SubmitPurchaseRequestRequest(created.Detail.Request.Version), Metadata("vis-req-submit"));
        await world.ApproveRequestAsApprover(id, "3");
        world.Authority.Denied.Add(AllRecords);

        foreach (var request in new[] { id, Guid.NewGuid() })
        {
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
                world.AsApprover(() => world.Service().CreateOrderAsync(OrderOf(request, line, "10"), Metadata("vis-order-" + request))));
            Assert.Equal((409, PurchasingProblemCodesV1.RequestState, "sourceRequestId", "invalid_reference"),
                (refused.Status, refused.Code, refused.Errors[0].Field, refused.Errors[0].Code));
        }

        // Its preparer orders from it.
        Assert.Equal(id, (await world.Service().CreateOrderAsync(OrderOf(id, line, "10"), Metadata("vis-order"))).Detail.Order.SourceRequestId);
    }

    [Fact]
    public async Task A_list_read_under_a_scope_that_changed_meanwhile_is_not_released()
    {
        var world = new World();
        world.Bindings = world.Bindings with { RecordsAllReadPermission = AllRecords };
        world.Store.DuringRequestList = () => world.Authority.Denied.Add(AllRecords);
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().GetRequestListAsync(new PurchaseRequestListQuery()));
        Assert.Equal((403, "forbidden"), (refused.Status, refused.Code));

        // Settled, the same reader gets their own records.
        world.Store.DuringRequestList = null;
        Assert.Empty((await world.Service().GetRequestListAsync(new PurchaseRequestListQuery())).Items);
        Assert.Equal(RecordVisibilityV1.Own(Actor), world.Store.LastRequestVisibility);
    }

    [Fact]
    public async Task Until_the_name_is_catalogued_nothing_is_measured_for_the_separation()
    {
        Assert.False(ErpPermissions.IsKnown(PurchasingServiceBindings.ProposedRecordsAllRead));
        var world = new World();
        await world.Service().GetRequestListAsync(new PurchaseRequestListQuery());
        Assert.Equal(RecordVisibilityKindV1.All, world.Store.LastRequestVisibility!.Kind);
        Assert.DoesNotContain(PurchasingServiceBindings.ProposedRecordsAllRead, world.Authority.Measured);
    }

    private static async Task<Guid> SubmittedAsync(World world)
    {
        var created = await world.Service().CreateRequestAsync(RequestOf("100"), Metadata("vis-create"));
        var id = created.Detail.Request.Id;
        await world.Service().SubmitRequestAsync(id, new SubmitPurchaseRequestRequest(created.Detail.Request.Version), Metadata("vis-submit"));
        return id;
    }
}
