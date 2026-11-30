using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseIncomingInvoiceWorkflowTests
{
    [Fact]
    public async Task Variance_approval_rechecks_deciding_permission_after_the_price_owner_await_before_staging()
    {
        var world = new World(withVariance: true);
        var armed = false;
        world.Store.BeforeMutation = () => armed = true;
        world.Authority.AfterMeasure = permission =>
        {
            if (armed && permission == PurchasingPermissionManifestV1.OrdersPriceRead)
                world.Authority.Denied = PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance;
        };
        var error = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveVarianceAsync(world.Id,
            new("2", "SENTETIK insan gerekçesi"), Metadata("late-price-read")));
        Assert.Equal(403, error.Status);
        Assert.Null(world.Store.Current.VarianceDecision);
        Assert.Equal(2L, world.Store.Current.Version);
        Assert.Empty(world.Store.Committed);
    }

    [Fact]
    public async Task Variance_approval_replay_rechecks_deciding_permission_after_its_last_price_owner_await()
    {
        var world = new World(withVariance: true);
        var request = new PurchaseIncomingInvoiceVarianceApprovalRequestV1("2", "SENTETIK insan gerekçesi");
        await world.Service().ApproveVarianceAsync(world.Id, request, Metadata("replay-price-read"));
        var armed = false;
        world.Store.BeforeReplayAnswer = () => armed = true;
        world.Authority.AfterMeasure = permission =>
        {
            if (armed && permission == PurchasingPermissionManifestV1.OrdersPriceRead)
                world.Authority.Denied = PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance;
        };
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveVarianceAsync(world.Id,
            request, Metadata("replay-price-read")))).Status);
        Assert.Single(world.Store.Committed);
        Assert.Equal(3L, world.Store.Current.Version);
    }
    [Theory]
    [InlineData(PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance)]
    [InlineData(PurchasingPermissionManifestV1.OrdersPriceRead)]
    public async Task Final_variance_release_uses_both_permissions_from_the_same_current_image(string revoked)
    {
        var world = new World(withVariance: true);
        var request = new PurchaseIncomingInvoiceVarianceApprovalRequestV1("2", "SENTETIK insan gerekçesi");
        await world.Service().ApproveVarianceAsync(world.Id, request, Metadata("coherent-replay"));
        var armed = false;
        world.Store.BeforeReplayAnswer = () => armed = true;
        world.Authority.AfterMeasure = permission =>
        {
            var opposite = revoked == PurchasingPermissionManifestV1.OrdersPriceRead
                ? PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance : PurchasingPermissionManifestV1.OrdersPriceRead;
            if (armed && permission == opposite) world.Authority.Denied = revoked;
        };
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveVarianceAsync(
            world.Id, request, Metadata("coherent-replay")))).Status);
        Assert.Single(world.Store.Committed);
        world.Authority.AfterMeasure = null; world.Authority.Denied = null;
        Assert.True((await world.Service().ApproveVarianceAsync(world.Id, request, Metadata("coherent-replay"))).IsReplay);
        Assert.Single(world.Store.Committed);
    }

    [Theory]
    [InlineData("unsupported", 503)]
    [InlineData("missing", 503)]
    [InlineData("extra", 503)]
    [InlineData("actor", 503)]
    [InlineData("company", 503)]
    [InlineData("membership", 403)]
    [InlineData("scoped", 403)]
    public async Task Native_invoice_fence_rejects_unavailable_or_malformed_images_without_staging(string fault, int status)
    {
        var world = new World(withVariance: true);
        world.Authority.BatchFault = fault;
        Assert.Equal(status, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveVarianceAsync(world.Id,
            new("2", "SENTETIK insan gerekçesi"), Metadata("image-" + fault)))).Status);
        Assert.Null(world.Store.Current.VarianceDecision);
        Assert.Empty(world.Store.Committed);
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("company")]
    [InlineData("cancel")]
    public async Task Native_invoice_fence_rechecks_current_context_and_cancellation_after_the_batch(string change)
    {
        var world = new World(withVariance: true);
        using var cancellation = new CancellationTokenSource();
        world.Authority.BeforeBatch = () =>
        {
            if (change == "actor") world.User.Actor = "SENTETIK-replaced";
            else if (change == "company") world.Company.Set(Guid.NewGuid());
            else cancellation.Cancel();
        };
        if (change == "cancel")
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.Service().ApproveVarianceAsync(world.Id,
                new("2", "SENTETIK insan gerekçesi"), Metadata("cancel-image"), cancellation.Token));
        else Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveVarianceAsync(world.Id,
            new("2", "SENTETIK insan gerekçesi"), Metadata("context-image")))).Status);
        Assert.Empty(world.Store.Committed);
    }
}
