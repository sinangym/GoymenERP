using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Services;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchasingServiceTests
{
    [Theory]
    [InlineData("prestage")]
    [InlineData("postsave")]
    [InlineData("replay")]
    public async Task Service_order_approval_rechecks_authority_after_the_final_price_disclosure_await(string phase)
    {
        var (service, store, authority, user, id) = await ServiceDecisionFixtureAsync();
        var saved = store.Saved;
        var writes = store.Writes;
        var armed = phase == "replay";
        if (phase == "prestage") store.BeforeDecisionFence = () => armed = true;
        if (phase == "postsave") store.AfterSyntheticSave = () => armed = true;
        if (phase == "replay") store.ReplayResult = new(PurchaseServiceOrder.Approve(saved!, 1, Approver, DateTimeOffset.UtcNow),
            null, true, "SENTETIK-original");
        authority.AfterPriceRead = () => { if (armed) authority.ApproveAllowed = false; };
        user.CurrentActor = Approver;
        var denied = await Assert.ThrowsAsync<PurchasingServiceException>(() => service.ApproveAsync(id,
            new("1", "SENTETIK onay"), Metadata("service-decision-approve")));
        Assert.Equal(403, denied.Status);
        Assert.Same(saved, store.Saved);
        Assert.Equal(PurchaseServiceOrderStatus.Draft, store.Saved!.Status);
        Assert.Equal(writes, store.Writes);
        Assert.True(authority.PriceAllowed); // Price visibility never substitutes for approval authority.
    }

    [Fact]
    public async Task Service_order_approval_keeps_price_disclosure_optional_and_returns_the_native_response()
    {
        var (service, store, authority, user, id) = await ServiceDecisionFixtureAsync();
        authority.PriceAllowed = false;
        user.CurrentActor = Approver;
        var accepted = await service.ApproveAsync(id, new("1", "SENTETIK onay"), Metadata("service-withheld-approve"));
        Assert.Equal((id, "2", "Approved", "Withheld"),
            (accepted.Order.OrderId, accepted.Order.Version, accepted.Order.Status, accepted.Order.PriceDisclosure));
        Assert.False(accepted.IsReplay);
        Assert.Equal(2, store.Writes); // Native create + native approval, no extra command.
    }

    /// <summary>ASSUMPTION-ALSD165-1: the one approval of a service order is not given by who prepared or priced an earlier version of it.</summary>
    [Theory]
    [InlineData("prepared")] [InlineData("priced")]
    public async Task Service_order_is_not_approved_by_who_prepared_or_priced_an_earlier_version(string part)
    {
        var (service, store, _, user, id) = await ServiceDecisionFixtureAsync();
        var saved = store.Saved!;
        store.Earlier.Add(part == "prepared" ? saved with { PreparedBy = Approver }
            : saved with { Lines = [.. saved.Lines.Select(line => line with { PricedBy = Approver })] });
        user.CurrentActor = Approver;

        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => service.ApproveAsync(id, new("1", "SENTETIK onay"), Metadata("service-author")));

        Assert.Equal((409, PurchaseServiceOrder.SameActor), (refused.Status, refused.Code));
        Assert.Same(saved, store.Saved);
    }

    /// <summary>ALS-D165: whoever enters a service line's price after a supplier change is its author, although the preparer stays the same.</summary>
    [Fact]
    public async Task Service_order_is_not_approved_by_who_priced_its_line_after_a_supplier_change()
    {
        var (service, store, _, user, id) = await ServiceDecisionFixtureAsync();
        var revised = store.Saved! with { SupplierRevisionOrigin = new(Guid.NewGuid(), 5, new string('A', 64)),
            Lines = [.. store.Saved!.Lines.Select(line => line with { UnitPrice = null })] };
        store.Seed(PurchaseServiceOrder.SetSupplierRevisionPrices(revised, 1,
            revised.Lines.ToDictionary(line => line.LineId, _ => 7m), Approver, "SENTETIK yeni fiyat", DateTimeOffset.UtcNow));
        var priced = store.Saved!;
        Assert.NotEqual(Approver, priced.PreparedBy);
        user.CurrentActor = Approver;

        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => service.ApproveAsync(id, new("2", "SENTETIK onay"), Metadata("service-supplier-price")));

        Assert.Equal((409, PurchaseServiceOrder.SameActor), (refused.Status, refused.Code));
        Assert.Same(priced, store.Saved);
        user.CurrentActor = "SENTETIK-independent";
        Assert.Equal("Approved", (await service.ApproveAsync(id, new("2", "SENTETIK onay"), Metadata("service-supplier-price-other"))).Order.Status);
    }

    [Fact]
    public async Task Service_order_approval_can_retry_after_disclosure_boundary_refusal_and_replay_checks_authority_again()
    {
        var (service, store, authority, user, id) = await ServiceDecisionFixtureAsync();
        var armed = false;
        store.AfterSyntheticSave = () => armed = true;
        authority.AfterPriceRead = () => { if (armed) authority.ApproveAllowed = false; };
        user.CurrentActor = Approver;
        var request = new ApprovePurchaseServiceOrderV1("1", "SENTETIK onay");
        await Assert.ThrowsAsync<PurchasingServiceException>(() => service.ApproveAsync(id, request, Metadata("service-retry-approve")));
        authority.ApproveAllowed = true; authority.AfterPriceRead = null; store.AfterSyntheticSave = null;
        var accepted = await service.ApproveAsync(id, request, Metadata("service-retry-approve"));
        store.ReplayResult = new(store.Saved, null, true, accepted.OriginalCorrelationId);
        var replay = await service.ApproveAsync(id, request, Metadata("service-retry-approve", "SENTETIK-later"));
        Assert.True(replay.IsReplay);
        Assert.Equal(accepted.OriginalCorrelationId, replay.OriginalCorrelationId);
        Assert.Equal(2, store.Writes);
        authority.AfterPriceRead = () => authority.ApproveAllowed = false;
        await Assert.ThrowsAsync<PurchasingServiceException>(() => service.ApproveAsync(id, request, Metadata("service-retry-approve")));
        Assert.Equal(2, store.Writes);
    }

    private static async Task<(PurchaseServiceOrderServiceV1 Service, ServiceCommandStore Store,
        ServiceDecisionAuthority Authority, FixedUser User, Guid Id)> ServiceDecisionFixtureAsync()
    {
        var source = new ServiceCommandSource();
        var store = new ServiceCommandStore();
        var authority = new ServiceDecisionAuthority();
        var user = new FixedUser();
        var service = new PurchaseServiceOrderServiceV1(new MutableCompanyContext(), user, authority, store,
            source, source, source, source, TimeProvider.System);
        var created = await service.CreateAsync(ServiceCreate(source), Metadata("service-decision-create"));
        Assert.Equal("1", created.Order.Version);
        return (service, store, authority, user, created.Order.OrderId);
    }

    private sealed class ServiceDecisionAuthority : IErpAuthorityRevalidationService
    {
        public bool ApproveAllowed = true, PriceAllowed = true;
        public Action? AfterPriceRead;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid company, CancellationToken token = default)
        {
            var granted = permission == PurchasingPermissionManifestV1.OrdersApprove ? ApproveAllowed
                : permission != PurchasingPermissionManifestV1.OrdersPriceRead || PriceAllowed;
            if (permission == PurchasingPermissionManifestV1.OrdersPriceRead) AfterPriceRead?.Invoke();
            return Task.FromResult(new PermissionScope(granted, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}
