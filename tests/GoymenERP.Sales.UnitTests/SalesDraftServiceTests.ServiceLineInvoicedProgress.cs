using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// B2c-3, Sinan on Issue #1189 (P2-2, "Onaylı miktar faturalanınca tamam"): a service (HZM) line's invoice progress is the real
/// invoiced quantity against its target — the approved basis quantity minus what was cancelled or closed — in place of a net
/// delivered quantity; its remaining is target − invoiced and nothing is "delivered, not invoiced".
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task A_service_line_shows_its_real_invoiced_quantity_against_the_approved_basis_quantity()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-progress");
        var world = invoicing.World;
        var lineId = service.Lines[0].LineId;
        world.Deliveries = new FakeDeliveries(order => new(Company, order, []));
        world.CustomerReturns = new FakeCustomerReturns(order => new(Company, order, []));
        decimal billed = 4m;
        world.InvoicedQuantities = new FakeInvoicedQuantities(order => new(Company, order, SalesOrderInvoicedQuantityReadOutcomeV1.Available,
            billed == 0m ? [] : [new(Guid.NewGuid(), Guid.NewGuid(), lineId, KgUnit, billed, "Normal", new string('b', 64), Guid.NewGuid(), 2)],
            InvoiceQuantityToken));

        var line = Assert.Single((await world.Service().GetDraftDeliveryProgressAsync(service.Draft.Id)).Lines);
        // Review B P3-1: nothing is "delivered, not invoiced" on a service line; its remaining is target − invoiced.
        Assert.Equal(new("4", "0", InvoiceQuantityToken), line.InvoiceProgress);
        Assert.Equal(("0", "0", "6"), (line.Shipped, line.Delivered, line.Remaining));

        billed = 10m;
        line = Assert.Single((await world.Service().GetDraftDeliveryProgressAsync(service.Draft.Id)).Lines);
        Assert.Equal((new SalesDraftLineInvoiceProgressV1("10", "0", InvoiceQuantityToken), "0"), (line.InvoiceProgress, line.Remaining));

        // An unreadable invoice source is no progress, never zero; the remaining falls back to the delivery rule.
        world.InvoicedQuantities = new FakeInvoicedQuantities(order => new(Company, order,
            SalesOrderInvoicedQuantityReadOutcomeV1.Unavailable, [], null));
        line = Assert.Single((await world.Service().GetDraftDeliveryProgressAsync(service.Draft.Id)).Lines);
        Assert.Equal(((SalesDraftLineInvoiceProgressV1?)null, "10"), (line.InvoiceProgress, line.Remaining));
    }

    [Fact]
    public async Task A_service_line_target_is_the_basis_quantity_minus_what_the_cancellation_or_closure_took()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-target");
        var lineId = service.Lines[0].LineId;
        var draft = invoicing.World.Store.Drafts.Single(candidate => candidate.Id == service.Draft.Id);
        Assert.Equal((10m, 10m), (draft.ServiceLineBasisQuantity(lineId), draft.ServiceLineInvoiceTarget(lineId)));
        Assert.Null(draft.ServiceLineInvoiceTarget(Guid.NewGuid()));

        // Cancelled while invoices held 4: the target is the kept 4 (10 − 6 cancelled), a later release takes nothing back.
        draft.Cancel(draft.Version, "synthetic-canceller", "SENTETIK", new CancellationImpactSnapshot("token", [new("source", "None")]),
            DateTimeOffset.UnixEpoch, [new ServiceLineInvoicedQuantity(lineId, 4m)]);
        Assert.Equal((10m, 4m), (draft.ServiceLineBasisQuantity(lineId), draft.ServiceLineInvoiceTarget(lineId)));
    }

    [Theory]
    [InlineData("approver-rejected")]
    [InlineData("customer-rejected")]
    public async Task A_rejected_revision_keeps_the_service_line_target_on_the_archived_basis_quantity(string scenario)
    {
        var (invoicing, service) = await ServiceInvoicingAsync($"stgo-{scenario[0]}");
        var world = invoicing.World;
        Owners(world);
        var draftId = service.Draft.Id;
        var line = service.Lines[0].LineId;
        async Task<string> VersionAsync() => (await world.Service().GetDraftDetailAsync(draftId)).Draft.Version;
        await world.Service().ReviseQuantityAsync(draftId,
            new SalesDraftQuantityRevisionRequest(await VersionAsync(), "SENTETIK revizyon", [new SalesDraftLineQuantityV1(line, "15")]),
            Metadata($"stg-{scenario[0]}-revise"));
        // While the revision waits, the basis is still the archived approved one.
        Assert.Equal(10m, world.Store.Drafts.Single(candidate => candidate.Id == draftId).ServiceLineInvoiceTarget(line));
        await world.Service().SubmitDraftAsync(draftId, Command(await VersionAsync()), Metadata($"stg-{scenario[0]}-submit"));
        if (scenario == "customer-rejected")
        {
            await WithIndependentApproverAsync(world, async () => await world.Service().ApproveDraftAsync(draftId, Command(await VersionAsync()),
                Metadata($"stg-{scenario[0]}-approve")));
            await world.Service().RecordCustomerRejectionAsync(draftId, Command(await VersionAsync(), "SENTETIK musteri istemedi"),
                Metadata($"stg-{scenario[0]}-customer-reject"));
        }
        else
        {
            await WithIndependentApproverAsync(world, async () => await world.Service().RejectDraftAsync(draftId,
                Command(await VersionAsync(), "SENTETIK ic ret"), Metadata($"stg-{scenario[0]}-reject")));
        }

        var draft = world.Store.Drafts.Single(candidate => candidate.Id == draftId);
        Assert.Equal(15m, draft.Lines[0].Quantity.Value);
        Assert.Equal(10m, draft.ServiceLineInvoiceTarget(line));
    }
}
