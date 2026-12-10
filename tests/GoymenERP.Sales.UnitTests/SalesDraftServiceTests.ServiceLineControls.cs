using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// B2c-2b, SINAN-CEVAP on Issue #1189 7567469098: a service (HZM) sales line has no margin, floor or discount-exception control
/// (1) and needs no dispatch or waybill (2). No cost is read or pinned for it (#1279 A P3-2), a manual price asks no discount
/// approval, and the physical consumers' line port (loading planning, allocation, Inventory future demand) never offers it
/// (#1279 A P3-4). Every identity here is synthetic.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private static async Task<SalesOrderDraftDetailView> ApprovedServiceOrderAsync(World world, string key)
    {
        var created = (await world.Service().CreateDraftAsync(ServiceRequest(SettingsUnitIdentitiesV1.Hour, "7.25", unitPrice: "100.00"),
            Metadata($"{key}-create"))).Detail;
        await world.Service().SubmitDraftAsync(created.Draft.Id, Command("2"), Metadata($"{key}-submit"));
        return (await WithIndependentApproverAsync(world,
            () => world.Service().ApproveDraftAsync(created.Draft.Id, Command("3"), Metadata($"{key}-approve")))).Detail;
    }

    [Fact]
    public async Task A_priced_service_line_asks_no_discount_approval_and_reads_or_pins_no_margin_cost()
    {
        var source = new MarginCostSource();
        var world = ServiceWorld();
        world.MarginCosts = source;

        var approved = await ApprovedServiceOrderAsync(world, "svc-controls");

        Assert.Equal("Approved", approved.Draft.ApprovalState);
        var draft = Assert.Single(world.Store.Drafts);
        var line = Assert.Single(draft.Lines);
        Assert.True(line.IsServiceLine);
        Assert.Null(line.Commercial.DiscountCheck);
        Assert.Null(line.Commercial.FloorException);
        Assert.Empty(draft.MarginCosts);
        Assert.Equal(0, source.Reads);
        var margin = Assert.Single((await world.Service().GetDraftLinePricingAsync(approved.Draft.Id)).Margin.Lines!);
        Assert.Equal(("Unavailable", "ServiceLine"), (margin.State, margin.UnavailableReason));
        Assert.Null(margin.Amount);
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public async Task A_stocked_line_priced_by_hand_still_waits_for_its_discount_approval()
    {
        // The control is unchanged for a goods line (SAT-D2 / SAT-D43): only the service line is exempt.
        var world = new World();
        var created = (await world.Service().CreateDraftAsync(Priced("100.00", discount: null), Metadata("goods-controls-create"))).Detail;

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(
            () => world.Service().SubmitDraftAsync(created.Draft.Id, Command("2"), Metadata("goods-controls-submit")));

        Assert.Equal(422, refused.Status);
        Assert.NotNull(Assert.Single(Assert.Single(world.Store.Drafts).Lines).Commercial.DiscountCheck);
    }

    [Fact]
    public async Task A_service_line_of_a_normal_order_is_never_offered_to_a_physical_consumer()
    {
        var world = ServiceWorld();
        Owners(world);
        var approved = await ApprovedServiceOrderAsync(world, "svc-port");
        await world.Service().RecordCustomerAcceptanceAsync(approved.Draft.Id, Command("4"), Metadata("svc-port-accept"));
        var company = new CompanyContext();
        company.Set(Company);
        var port = new SalesOrderLineReferencePort(world.Store, company);
        var lineId = Assert.Single(approved.Lines).LineId;

        Assert.Equal(SalesOrderLineReferenceOutcomeV1.NotFound, (await port.GetApprovedLineAsync(approved.Draft.Id, lineId)).Outcome);
        Assert.Equal(SalesOrderLineReferenceOutcomeV1.NotFound,
            (await port.GetApprovedLineForLoadingAsync(approved.Draft.Id, lineId, Day)).Outcome);
        Assert.Empty((await port.ListApprovedLinesAsync(10, null)).Items);
    }

    [Fact]
    public void A_service_line_never_takes_the_kilogram_cost_unit()
    {
        var draft = SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-2026-000009",
            new SalesDraftHeader(Party, Account, Currency, Day, DueTerms: TestDueTerms.PointDue30),
            new MoneyProfileSnapshot(Company, Currency, SalesOrderDraft.MoneyOperation, Guid.NewGuid(), "3", Day, true,
                new DateOnly(2026, 9, 1), null, 2), DateTimeOffset.UtcNow);
        var trip = new UnitProfileSnapshot(Company, SettingsUnitIdentitiesV1.Trip, "sefer", "count", KgProfile, "4", false, 0, 0, true,
            new DateOnly(2026, 9, 1), null);
        var binding = new UnitBindingSnapshot(Company, trip.UnitId, trip.ProfileId, trip.ProfileVersion);
        var line = draft.AddLine(draft.Version, new SalesDraftLineInput(Guid.NewGuid(),
            new ProductSnapshot(Product, "7", "HZM-1", "Sentetik nakliye", Day, null, binding, binding), trip, "3", 3m),
            DateTimeOffset.UtcNow);

        Assert.True(line.IsServiceLine);
        Assert.Equal(SettingsUnitIdentitiesV1.Trip, Modules.Sales.Application.SalesDraftService.CostUnitOf(line, pieceMarginOpen: true));
    }
}
