using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

public sealed partial class SalesDraftServiceTests
{
    private static SalesDraftDiscountExceptionApprovalRequest DiscountSafetyRequest(string version = "1") =>
        new(version, [new(Guid.NewGuid(), "SENTETIK gerekçe")]);

    [Fact]
    public async Task Discount_runtime_composition_is_monotonic_and_refuses_an_unprotected_store_before_native_IO()
    {
        var world = new World(); world.Bindings = world.Bindings with { DiscountExceptionApprovePermission = SchedulePermission };
        var service = world.Service(); Assert.Same(service, service.WithDiscountApprovalSafety()); Assert.Same(service, service.WithDiscountApprovalSafety());
        var failure = await Assert.ThrowsAsync<SalesDraftServiceException>(() => service.ApproveDiscountExceptionsAsync(
            Guid.NewGuid(), DiscountSafetyRequest(), Metadata("SENTETIK-discount-guard")));
        Assert.Equal((503, "service_unavailable"), (failure.Status, failure.Code));
        Assert.Empty(world.Store.Transitions); Assert.Empty(world.Store.Envelopes); Assert.Equal(0, world.Store.Attempts); Assert.Empty(world.Store.Refusals);
    }

    [Theory]
    [InlineData("unauthenticated", 401)]
    [InlineData("denied", 403)]
    [InlineData("scoped", 403)]
    [InlineData("foreign-company", 403)]
    public async Task Discount_runtime_composition_preserves_native_authority_precedence(string fault, int status)
    {
        var world = new World(); world.Bindings = world.Bindings with { DiscountExceptionApprovePermission = SchedulePermission };
        if (fault == "unauthenticated") world.User.Authenticated = false;
        if (fault == "denied") world.Authority.Granted = false;
        if (fault == "scoped") world.Authority.CompanyWide = false;
        if (fault == "foreign-company") world.User.Company = Guid.NewGuid();
        var failure = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().WithDiscountApprovalSafety()
            .ApproveDiscountExceptionsAsync(Guid.NewGuid(), DiscountSafetyRequest(), Metadata("SENTETIK-discount-authority")));
        Assert.Equal(status, failure.Status); Assert.Empty(world.Store.Transitions); Assert.Empty(world.Store.Refusals);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("9223372036854775808")]
    [InlineData("1.0")]
    public async Task Discount_runtime_composition_preserves_native_authorized_version_validation(string version)
    {
        var world = new World(); world.Bindings = world.Bindings with { DiscountExceptionApprovePermission = SchedulePermission };
        var failure = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().WithDiscountApprovalSafety()
            .ApproveDiscountExceptionsAsync(Guid.NewGuid(), DiscountSafetyRequest(version), Metadata("SENTETIK-discount-version")));
        Assert.Equal((400, "validation_failed"), (failure.Status, failure.Code));
        Assert.Equal("expectedVersion", Assert.Single(failure.Errors).Field); Assert.Empty(world.Store.Transitions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Discount_runtime_composition_preserves_native_missing_and_null_line_shape_errors(bool nullEntry)
    {
        var world = new World(); world.Bindings = world.Bindings with { DiscountExceptionApprovePermission = SchedulePermission };
        var request = new SalesDraftDiscountExceptionApprovalRequest("1", nullEntry ? [null!] : null!);
        var failure = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().WithDiscountApprovalSafety()
            .ApproveDiscountExceptionsAsync(Guid.NewGuid(), request, Metadata("SENTETIK-discount-lines")));
        Assert.Equal((400, "validation_failed"), (failure.Status, failure.Code));
        Assert.Equal("lines", Assert.Single(failure.Errors).Field); Assert.Empty(world.Store.Transitions);
    }

    [Fact]
    public async Task Discount_runtime_composition_honors_initial_cancellation_without_authority_or_native_mutation()
    {
        var world = new World(); using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.Service().WithDiscountApprovalSafety()
            .ApproveDiscountExceptionsAsync(Guid.NewGuid(), DiscountSafetyRequest(), Metadata("SENTETIK-discount-cancel"), cancelled.Token));
        Assert.Equal(0, world.Authority.Calls); Assert.Empty(world.Store.Transitions); Assert.Empty(world.Store.Refusals);
    }
    [Theory]
    [InlineData(false, "approval")] [InlineData(true, "approval")]
    [InlineData(false, "price-during-approval")] [InlineData(true, "price-during-approval")]
    [InlineData(false, "unsupported")] [InlineData(true, "unsupported")]
    [InlineData(false, "actor")] [InlineData(true, "actor")]
    [InlineData(false, "company")] [InlineData(true, "company")]
    [InlineData(false, "authenticated")] [InlineData(true, "authenticated")]
    [InlineData(false, "final-approval-actor")] [InlineData(true, "final-approval-actor")]
    public async Task Final_discount_or_floor_price_callback_cannot_release_after_operation_authority_or_context_loss(bool floor, string fault)
    {
        var world = new World();
        world.Bindings = world.Bindings with { DiscountExceptionApprovePermission = SchedulePermission, PriceFloorExceptionApprovePermission = SchedulePermission };
        SalesOrderDraftDetailView draft;
        if (floor)
        {
            world.PriceReferences = new FakePriceReferences { Price = 12.50m, Floor = 12m };
            draft = (await world.Service().CreateDraftAsync(Request(), Metadata("SENTETIK-release-create"))).Detail;
            draft = (await world.Service().ReviseCommercialAsync(draft.Draft.Id,
                Revision(draft.Draft.Version, new SalesDraftLineCommercialV1(draft.Lines[0].LineId, "12.50", KgUnit, "10",
                    new SalesDraftPriceReferenceRequestV1(PriceList, 1))), Metadata("SENTETIK-release-revise"))).Detail;
        }
        else draft = (await world.Service().CreateDraftAsync(Priced(discount: "5"), Metadata("SENTETIK-release-create"))).Detail;
        world.User.Id = "SENTETIK independent-release-approver";
        world.Store.DiscountReleaseProtocol = !floor; world.Store.PriceFloorReleaseProtocol = floor;
        var prices = 0; var fired = false;
        world.Authority.OnRead = (permission, _) =>
        {
            if (permission == PriceReadPermission) prices++;
            if (fault == "price-during-approval" && permission == SchedulePermission && prices == 3)
            { fired = true; world.Authority.Denied.Add(PriceReadPermission); return; }
            if (prices != 3 || (fault == "final-approval-actor" ? permission != SchedulePermission : permission != PriceReadPermission)) return;
            fired = true;
            if (fault == "approval") world.Authority.Denied.Add(SchedulePermission);
            if (fault is "actor" or "final-approval-actor") world.User.Id = "SENTETIK changed-release-actor";
            if (fault == "company") world.User.Company = Guid.NewGuid();
            if (fault == "authenticated") world.User.Authenticated = false;
        };
        world.Authority.BatchUnavailable = fault == "unsupported";
        var service = world.Service();
        Task<SalesOrderDraftResponse> Decide() => floor
            ? service.WithPriceFloorApprovalSafety().ApprovePriceFloorExceptionsAsync(draft.Draft.Id,
                new(draft.Draft.Version, [new(draft.Lines[0].LineId, "SENTETIK source agreement")]), Metadata("SENTETIK-release-approve"))
            : service.WithDiscountApprovalSafety().ApproveDiscountExceptionsAsync(draft.Draft.Id,
                DiscountApproval(draft.Draft.Version, draft.Lines[0].LineId), Metadata("SENTETIK-release-approve"));
        if (fault == "price-during-approval")
        {
            var withheld = await Decide();
            Assert.All(withheld.Detail.Lines, line => { Assert.Equal(SalesPriceDisclosure.Withheld, line.PriceDisclosure); Assert.Null(line.UnitPrice); Assert.Null(line.PriceUnitId); Assert.Null(line.DiscountPercent); });
        }
        else
        {
            var denied = await Assert.ThrowsAsync<SalesDraftServiceException>(Decide);
            Assert.Equal(fault == "unsupported" ? 503 : 403, denied.Status);
        }
        if (fault != "unsupported") { Assert.True(fired); Assert.Equal(3, prices); }
        Assert.Single(world.Store.Transitions, item => item.Command == (floor ? SalesDraftCommands.ApprovePriceFloorExceptionsV1 : SalesDraftCommands.ApproveDiscountExceptionsV1));
        Assert.Empty(world.Store.Refusals);
        world.Authority.OnRead = null; world.Authority.Denied.Remove(SchedulePermission); world.Authority.Denied.Remove(PriceReadPermission); world.Authority.BatchUnavailable = false;
        world.User.Id = "SENTETIK independent-release-approver"; world.User.Company = Company; world.User.Authenticated = true;
        var replay = await Decide();
        Assert.True(replay.IsReplay);
        Assert.Single(world.Store.Transitions, item => item.Command == (floor ? SalesDraftCommands.ApprovePriceFloorExceptionsV1 : SalesDraftCommands.ApproveDiscountExceptionsV1));
        Assert.Empty(world.Store.Refusals);
    }

    // Explicit application boundary only: the existing native core and replay store run unchanged.
    private sealed partial class FakeStore : ISalesDiscountApprovalStoreV1
    {
        internal bool DiscountReleaseProtocol;
        public bool DiscountApprovalEntryIsClean => DiscountReleaseProtocol;
        public async Task<SalesOrderDraftResponse> RunDiscountApprovalAsync(SalesDraftWriteEnvelope envelope, string hash,
            bool cleanBeforeAuthority, Func<CancellationToken, Task<SalesOrderDraftResponse>> execute,
            Func<CancellationToken, Task<SalesOrderDraftResponse?>> readOriginalKey, Func<CancellationToken, Task> freshFence,
            CancellationToken token)
        {
            Assert.True(cleanBeforeAuthority); Assert.True(DiscountReleaseProtocol);
            await freshFence(token);
            var answer = await execute(token);
            await freshFence(token);
            return answer;
        }
    }

}
