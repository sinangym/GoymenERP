using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// B2c-3: the invariant of the service (HZM) line invoicing — a quantity revision or a line revision never takes a service line
/// below what active invoices hold of it, nor removes one they hold (<c>sales_revision_below_invoiced</c>, the
/// <c>sales_revision_below_shipped</c> pattern: 422 on that line, not recorded, nothing changes). Every identity is synthetic.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task A_quantity_revision_never_takes_a_service_line_below_its_invoiced_quantity_but_may_go_down_to_it()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-rev-floor");
        Owners(invoicing.World);
        await invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "4"), Metadata("svc-rev-floor-invoice"));
        var line = service.Lines[0].LineId;

        var below = await Assert.ThrowsAsync<SalesDraftServiceException>(() => invoicing.World.Service().ReviseQuantityAsync(service.Draft.Id,
            new SalesDraftQuantityRevisionRequest(service.Draft.Version, "neden", [new SalesDraftLineQuantityV1(line, "3.999")]),
            Metadata("svc-rev-floor-1")));

        Assert.Equal((422, "validation_failed"), (below.Status, below.Code));
        Assert.Equal([new SalesDraftFieldError("lines[0].quantity", SalesRuleCodes.RevisionBelowInvoiced)], below.Errors);
        Assert.Empty(invoicing.World.Store.Refusals);
        var unchanged = await invoicing.World.Service().GetDraftDetailAsync(service.Draft.Id);
        Assert.Equal((service.Draft.Version, "10"), (unchanged.Draft.Version, unchanged.Lines[0].Quantity));

        var down = await invoicing.World.Service().ReviseQuantityAsync(service.Draft.Id,
            new SalesDraftQuantityRevisionRequest(service.Draft.Version, "neden", [new SalesDraftLineQuantityV1(line, "4")]),
            Metadata("svc-rev-floor-2"));
        Assert.Equal("4", down.Detail.Lines[0].Quantity);
    }

    [Fact]
    public async Task A_line_revision_does_not_remove_a_service_line_that_an_active_invoice_holds()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-rev-remove");
        Owners(invoicing.World);
        await invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "1"), Metadata("svc-rev-remove-invoice"));

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => invoicing.World.Service().ReviseLinesAsync(service.Draft.Id,
            new SalesDraftLineRevisionRequest(service.Draft.Version, "neden",
                [new SalesOrderDraftLineRequest(Guid.NewGuid(), ServiceProduct, "7", KgUnit, "2")],
                [new SalesDraftLineRemovalV1(service.Lines[0].LineId)]),
            Metadata("svc-rev-remove")));

        Assert.Equal((422, "validation_failed"), (refused.Status, refused.Code));
        Assert.Equal([new SalesDraftFieldError("removed[0].lineId", SalesRuleCodes.RevisionBelowInvoiced)], refused.Errors);
        Assert.Empty(invoicing.World.Store.Refusals);
        Assert.Equal(service.Draft.Version, (await invoicing.World.Service().GetDraftDetailAsync(service.Draft.Id)).Draft.Version);
    }

    [Fact]
    public async Task A_service_line_revision_on_an_unreadable_invoiced_quantity_is_503_and_changes_nothing()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-rev-unread");
        Owners(invoicing.World);
        invoicing.World.Store.ServiceInvoiced = null;

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => invoicing.World.Service().ReviseQuantityAsync(service.Draft.Id,
            new SalesDraftQuantityRevisionRequest(service.Draft.Version, "neden", [new SalesDraftLineQuantityV1(service.Lines[0].LineId, "5")]),
            Metadata("svc-rev-unread")));

        Assert.Equal((503, SalesDraftProblemCodesV1.RevisionImpactUnavailable), (refused.Status, refused.Code));
        Assert.Empty(invoicing.World.Store.Refusals);
        Assert.Equal(service.Draft.Version, (await invoicing.World.Service().GetDraftDetailAsync(service.Draft.Id)).Draft.Version);
    }
}
