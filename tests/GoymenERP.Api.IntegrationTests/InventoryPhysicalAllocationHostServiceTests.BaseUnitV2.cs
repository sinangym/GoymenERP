using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventoryPhysicalAllocationHostServiceTests
{
    [Fact]
    public async Task Base_create_reuses_the_actual_approved_line_and_fresh_native_write_fence()
    {
        var fixture = Fixture(Granted(), Granted(), Granted());
        var request = new CreateInventoryPhysicalAllocationRequestV2(Guid.NewGuid(), OrderId, LineId, Guid.NewGuid(), "9007199254740993", "2", "SENTETIK", null);
        await fixture.Service.CreateBaseAsync(request, Metadata(), CancellationToken.None);
        Assert.Equal((ProductId, "7", "2", request.ExpectedLabelVersion),
            (fixture.Writer.BaseCreate!.ProductId, fixture.Writer.BaseCreate.ProductVersion, fixture.Writer.BaseCreate.Quantity, fixture.Writer.BaseCreate.ExpectedLabelVersion));
        Assert.Equal(3, fixture.Authority.Calls.Count);
        Assert.All(fixture.Authority.Calls, call => Assert.Equal(InventoryPermissionManifestV1.PhysicalAllocationWrite, call.Permission));
        Assert.Equal(fixture.User.UserId, fixture.Writer.Metadata!.ActorId);
    }

    [Fact]
    public async Task Base_create_cannot_apply_when_authority_is_lost_after_the_approved_owner_read()
    {
        var fixture = Fixture(Granted(), Granted(), PermissionScope.Denied);
        var request = new CreateInventoryPhysicalAllocationRequestV2(Guid.NewGuid(), OrderId, LineId, Guid.NewGuid(), "1", "2", "SENTETIK", null);
        var error = await Assert.ThrowsAsync<InventoryPhysicalAllocationHostException>(() => fixture.Service.CreateBaseAsync(request, Metadata(), CancellationToken.None));
        Assert.Equal(403, error.Status); Assert.False(fixture.Writer.BaseApplied);
    }

    [Fact]
    public async Task Base_candidates_are_derived_from_the_actual_approved_sales_line_and_current_unit()
    {
        var fixture = Fixture(Granted(), Granted(), Granted());
        var answer = await fixture.Service.SuggestBaseAsync(OrderId, LineId, CancellationToken.None);
        Assert.Equal((ProductId, "7", fixture.OrderLines.Answer.Line!.OrderUnitId),
            (fixture.Suggestions.BaseQuery!.ProductId, fixture.Suggestions.BaseQuery.ProductVersion, fixture.Suggestions.BaseQuery.OrderUnitId));
        Assert.Equal(CompanyA, answer.CompanyId); Assert.Equal(3, fixture.Authority.Calls.Count);
    }

    private sealed partial class FakeSuggestions
    {
        public InventoryBaseAllocationSuggestionQueryV2? BaseQuery { get; private set; }
        public Task<InventoryBaseAllocationSuggestionsV2> ReadBaseAsync(InventoryBaseAllocationSuggestionQueryV2 query, CancellationToken cancellationToken = default)
        {
            BaseQuery = query;
            return Task.FromResult(new InventoryBaseAllocationSuggestionsV2(CompanyA, query.SalesOrderId, query.SalesOrderLineId, query.ProductId, query.ProductVersion, query.OrderUnitId, [], false));
        }
    }

    private sealed partial class FakeWriter
    {
        public CreatePhysicalSalesAllocationV2? BaseCreate { get; private set; }
        public bool BaseApplied { get; private set; }
        public async Task<InventoryPhysicalAllocationResultV2> CreateBaseAsync(CreatePhysicalSalesAllocationV2 request,
            InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
        {
            BaseCreate = request; Metadata = metadata; await freshAuthorityFence(cancellationToken); BaseApplied = true;
            return new(new(request.AllocationId, CompanyA, "1", "Active", request.LabelId, request.ProductId,
                InventoryAllocationDemandKindsV1.SalesOrderLine, request.SalesOrderId, request.SalesOrderLineId, request.ProductVersion,
                Guid.NewGuid(), Guid.NewGuid(), "1", 0, request.Quantity, request.Quantity, request.Reason, request.ReservedUntilUtc,
                DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch), false, "SENTETIK-correlation");
        }
    }
}
