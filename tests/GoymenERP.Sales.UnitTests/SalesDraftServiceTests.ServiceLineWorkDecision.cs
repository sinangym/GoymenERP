using System.Globalization;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.WorkInbox;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// #1293 B P1-1 (B2c-2b, SINAN-CEVAP #1189 7567469098 (1)): on a mixed order (a goods line below its floor or over its discount
/// limit beside a service (HZM) line), the Work host's first decision runs on the live, non-historical source and then proves
/// the committed native answer against its receipt. Both sources mark the service line by one rule (<c>WithServiceFact</c>), so
/// the proof matches and no 503 follows a committed decision, whether or not the service line's own price would have waited.
/// The test double builds its live source with the same rule the SQL store uses; the SQL fact covers the real store.
/// Every identity here is synthetic.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private static readonly Guid MixedServiceProduct = Guid.Parse("5e7d0000-0000-4000-8000-000000001293");

    /// <summary>Goods line 1.25 kg at 11 (list 12.50); service line 2 kg at <paramref name="servicePrice"/> on the same list.</summary>
    private static async Task<(World World, Guid Id)> MixedPricedWorld(World world, string servicePrice, string key)
    {
        world.Products.ServiceProducts.Add(MixedServiceProduct);
        var request = Request();
        request = request with { Lines = [request.Lines[0], new SalesOrderDraftLineRequest(Guid.NewGuid(), MixedServiceProduct, "7", KgUnit, "2")] };
        var created = (await world.Service().CreateDraftAsync(request, Metadata($"{key}-create"))).Detail;
        await world.Service().ReviseCommercialAsync(created.Draft.Id, Revision(created.Draft.Version,
            new SalesDraftLineCommercialV1(created.Lines[0].LineId, "11", KgUnit, null, new SalesDraftPriceReferenceRequestV1(PriceList, 1)),
            new SalesDraftLineCommercialV1(created.Lines[1].LineId, servicePrice, KgUnit, null, new SalesDraftPriceReferenceRequestV1(PriceList, 1))),
            Metadata($"{key}-price"));
        var draft = Assert.Single(world.Store.Drafts);
        Assert.Equal([false, true], draft.Lines.OrderBy(x => x.LineNo).Select(x => x.IsServiceLine).ToArray());
        return (world, created.Draft.Id);
    }

    [Theory]
    [InlineData("12.50", false)]
    [InlineData("11", true)]
    public async Task A_floor_Work_decision_on_a_mixed_draft_matches_its_receipt_on_the_live_path(string servicePrice, bool serviceWouldWait)
    {
        var world = new World { PriceReferences = new FakePriceReferences { Price = 12.50m, Floor = 12m } }.AllowDiscountsUpTo(10m);
        world.Bindings = world.Bindings with { PriceFloorExceptionApprovePermission = SchedulePermission };
        var (_, id) = await MixedPricedWorld(world, servicePrice, "mixed-floor");
        world.User.Id = "SENTETIK-independent-floor-approver";
        var draft = Assert.Single(world.Store.Drafts);
        var service = draft.Lines.Single(x => x.IsServiceLine);
        Assert.Equal(serviceWouldWait, SalesOrderDraft.IsBelowPriceFloor(service.Commercial));
        Assert.Null(service.Commercial.FloorException);
        var live = (await world.Store.ReadPriceFloorDecisionSourceAsync(id, _ => Task.CompletedTask))!;
        Assert.Equal(serviceWouldWait, live.Lines.Single(x => x.LineId == service.Id).IsServiceLine);

        var snapshot = await FloorPurposeSource(world).ReadDecisionVersionAsync(FloorPurposeContext(world), id,
            draft.Version.ToString(CultureInfo.InvariantCulture), default);
        Assert.NotNull(snapshot);
        Assert.True(snapshot.Pending);
        Assert.False(snapshot.SalesPriceFloorProof!.Historical);
        Assert.NotEqual(service.Id, Assert.Single(snapshot.SalesPriceFloorProof.Lines).LineId);

        var f = await FloorReceiptFor(world, id, canonicalVersion: true);
        var receipt = Assert.IsType<SalesPriceFloorOriginalReceiptV1>(FloorRestore(f));
        Assert.NotNull(Assert.Single(draft.Lines, x => !x.IsServiceLine).Commercial.FloorException!.ApprovedAtUtc);
        Assert.True(SalesPriceFloorDecisionBindingV1.MatchesOriginalDecisionReceipt(snapshot,
            f.Response with { OriginalFloorApprovalReceipt = receipt }, f.Request, "SENTETIK-floor-receipt", f.Envelope.ActorId));
    }

    [Theory]
    [InlineData("12.50", false)]
    [InlineData("11", true)]
    public async Task A_discount_Work_decision_on_a_mixed_draft_matches_its_receipt_on_the_live_path(string servicePrice, bool serviceWouldWait)
    {
        var world = new World { PriceReferences = new FakePriceReferences { Price = 12.50m } }.AllowDiscountsUpTo(10m);
        world.Bindings = world.Bindings with { DiscountExceptionApprovePermission = SalesPermissionManifestV1.OrdersDiscountExceptionApprove,
            PriceReadPermission = SalesPermissionManifestV1.OrdersPriceRead };
        var (_, id) = await MixedPricedWorld(world, servicePrice, "mixed-discount");
        world.User.Id = "SENTETIK-independent-discount-approver";
        var draft = Assert.Single(world.Store.Drafts);
        var service = draft.Lines.Single(x => x.IsServiceLine);
        Assert.Equal(serviceWouldWait, SalesOrderDraft.NeedsDiscountExceptionApproval(service.Commercial));
        Assert.Null(service.Commercial.DiscountCheck);
        var live = (await world.Store.ReadDiscountDecisionSourceAsync(id, _ => Task.CompletedTask))!;
        Assert.Equal(serviceWouldWait, live.Lines.Single(x => x.LineId == service.Id).IsServiceLine);

        var snapshot = await DiscountPurposeSource(world).ReadDecisionVersionAsync(DiscountPurposeContext(world), id,
            draft.Version.ToString(CultureInfo.InvariantCulture), default);
        Assert.NotNull(snapshot);
        Assert.True(snapshot.Pending);
        Assert.False(snapshot.SalesDiscountProof!.Historical);
        Assert.NotEqual(service.Id, Assert.Single(snapshot.SalesDiscountProof.Lines).LineId);

        var f = await DiscountReceiptFor(world, id, canonicalVersion: true);
        var receipt = Assert.IsType<SalesDiscountOriginalReceiptV1>(DiscountRestore(f));
        Assert.True(SalesDiscountDecisionBindingV1.MatchesOriginalDecisionReceipt(snapshot,
            f.Response with { OriginalDiscountApprovalReceipt = receipt }, f.Request, "SENTETIK-discount-receipt", f.Envelope.ActorId));
    }
}
