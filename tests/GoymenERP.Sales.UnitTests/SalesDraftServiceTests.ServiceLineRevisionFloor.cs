using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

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

    /// <summary>
    /// Review B P1-1: the cap is the line's quantity in the revision the invoice's price basis uses — after an internal rejection
    /// the last approved archive, after a customer rejection the customer-accepted archive — never the rejected current quantity.
    /// The candidate read and the create agree.
    /// </summary>
    [Theory]
    [InlineData("approver-rejected", "15")]
    [InlineData("customer-rejected", "15")]
    [InlineData("approver-rejected", "8")]
    public async Task A_rejected_revision_quantity_never_moves_the_service_line_cap_away_from_the_basis_revision(string scenario, string revised)
    {
        var (invoicing, service) = await ServiceInvoicingAsync($"sbo-{scenario[0]}{revised}");
        var world = invoicing.World;
        Owners(world);
        var draftId = service.Draft.Id;
        var line = service.Lines[0].LineId;
        async Task<string> VersionAsync() => (await world.Service().GetDraftDetailAsync(draftId)).Draft.Version;

        await world.Service().ReviseQuantityAsync(draftId,
            new SalesDraftQuantityRevisionRequest(await VersionAsync(), "SENTETIK revizyon", [new SalesDraftLineQuantityV1(line, revised)]),
            Metadata($"sb-{scenario[0]}{revised}-revise"));
        await world.Service().SubmitDraftAsync(draftId, Command(await VersionAsync()), Metadata($"sb-{scenario[0]}{revised}-submit"));
        if (scenario == "customer-rejected")
        {
            await WithIndependentApproverAsync(world, async () => await world.Service().ApproveDraftAsync(draftId, Command(await VersionAsync()),
                Metadata($"sb-{scenario[0]}{revised}-approve")));
            await world.Service().RecordCustomerRejectionAsync(draftId, Command(await VersionAsync(), "SENTETIK musteri istemedi"),
                Metadata($"sb-{scenario[0]}{revised}-customer-reject"));
        }
        else
        {
            await WithIndependentApproverAsync(world, async () => await world.Service().RejectDraftAsync(draftId,
                Command(await VersionAsync(), "SENTETIK ic ret"), Metadata($"sb-{scenario[0]}{revised}-reject")));
        }

        // The rejected quantity stays on the current revision; the basis (Rev.0) is 10.
        Assert.Equal(revised, (await world.Service().GetDraftDetailAsync(draftId)).Lines[0].Quantity);
        var candidate = Assert.Single((await invoicing.Service().GetServiceLineCandidatesAsync(Account)).Items);
        Assert.Equal(("10", "0", "10"), (candidate.Ordered, candidate.Invoiced, candidate.Remaining));

        var over = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "10.001"), Metadata($"sb-{scenario[0]}{revised}-over")));
        Assert.Equal((409, SalesInvoiceProblemCodesV1.ServiceLineOverInvoiced), (over.Status, over.Code));
        var created = (await invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "10"),
            Metadata($"sb-{scenario[0]}{revised}-invoice"))).Invoice;
        Assert.Equal(("10", "Rev.0", "600.00"), (Assert.Single(created.Lines).Quantity, created.Lines[0].PriceBasisRevision,
            created.Lines[0].Amounts.NetAmount));
    }

    /// <summary>Review A P1-2: a subcontract (fason) order is invoiced only through the subcontract invoice path (LOJ-D12).</summary>
    [Fact]
    public async Task A_subcontract_order_service_line_is_neither_a_candidate_nor_invoiceable_here()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-fason", subcontract: true);
        Assert.True(invoicing.World.Store.Drafts.Single(draft => draft.Id == service.Draft.Id).IsSubcontractService);

        Assert.Empty((await invoicing.Service().GetServiceLineCandidatesAsync(Account)).Items);
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "1"), Metadata("svc-fason-invoice")));

        Assert.Equal((409, SalesInvoiceProblemCodesV1.InvoiceNotReady), (refused.Status, refused.Code));
        Assert.Equal([new SalesDraftFieldError("serviceLines[0]", SalesInvoiceReasonCodesV1.ServiceLineNotInvoiceable)], refused.Errors);
        Assert.Empty(invoicing.Invoices.Stored);
    }

    /// <summary>
    /// SINAN-CEVAP #1189 ("Siparişin geri açılması gerekir"): after an order cancel, the quantity a later rejected invoice releases
    /// is not invoiceable again (no reopen path exists): the candidate read hides it and the create refuses it.
    /// </summary>
    [Fact]
    public async Task A_quantity_released_after_the_order_was_cancelled_is_not_invoiceable_again()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-cancelled");
        var lineId = service.Lines[0].LineId;
        var held = (await invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "4"), Metadata("svc-cancelled-1"))).Invoice;
        var draft = invoicing.World.Store.Drafts.Single(candidate => candidate.Id == service.Draft.Id);
        draft.Cancel(draft.Version, "synthetic-canceller", "SENTETIK", new CancellationImpactSnapshot("token", [new("source", "None")]),
            DateTimeOffset.UnixEpoch, [new ServiceLineInvoicedQuantity(lineId, 4m)]);
        var submitted = await invoicing.Service().SubmitInvoiceAsync(held.Id, Command("1"), Metadata("svc-cancelled-submit"));
        invoicing.World.User.Id = "synthetic-invoice-approver";
        await invoicing.Service().RejectInvoiceAsync(held.Id, Command(submitted.Invoice.Version, "neden"), Metadata("svc-cancelled-reject"));
        Assert.Empty(invoicing.Invoices.ServiceHeld([lineId]));

        Assert.Empty((await invoicing.Service().GetServiceLineCandidatesAsync(Account)).Items);
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().CreateInvoiceAsync(ServiceOnly(service, "4"), Metadata("svc-cancelled-2")));
        Assert.Equal((409, SalesInvoiceProblemCodesV1.InvoiceNotReady), (refused.Status, refused.Code));
        Assert.Equal([new SalesDraftFieldError("serviceLines[0]", SalesInvoiceReasonCodesV1.ServiceLineNotInvoiceable)], refused.Errors);
    }

    /// <summary>Review B P2-1: the candidate read pages newest first with a cursor, so old orders never hide a new one.</summary>
    [Fact]
    public async Task The_candidate_read_answers_the_store_page_and_its_cursor_and_passes_the_cursor_back()
    {
        var (invoicing, service) = await ServiceInvoicingAsync("svc-page");
        var first = await invoicing.Service().GetServiceLineCandidatesAsync(Account);
        Assert.Equal((service.Draft.Id, null), (Assert.Single(first.Items).SalesOrderId, first.NextCursor));
        Assert.Equal([null], invoicing.World.Store.ServiceLineCursors);

        var empty = await Assert.ThrowsAsync<SalesDraftServiceException>(() => invoicing.Service().GetServiceLineCandidatesAsync(Account, ""));
        Assert.Equal((400, "validation_failed"), (empty.Status, empty.Code));
        var paged = await invoicing.Service().GetServiceLineCandidatesAsync(Account, "1");
        Assert.Empty(paged.Items);
        Assert.Equal([null, "1"], invoicing.World.Store.ServiceLineCursors);
    }

    [Fact]
    public void A_stock_only_create_request_keeps_the_request_hash_it_had_before_service_lines_existed()
    {
        // Golden: the canonical JSON of the pre-B2c-3 contract (companyAccountId + shares only) hashed outside the code under test;
        // the optional serviceLines member is left out when absent, so an earlier stock-only key replays instead of conflicting.
        var stockOnly = new CreateSalesInvoiceRequest(Guid.Parse("44444444-4444-4444-8444-444444444444"),
            [new SalesInvoiceShareRequest(Guid.Parse("66666666-6666-4666-8666-666666666666"))]);

        Assert.Equal("5f2aa4dcd8f55f5e7ba8914c0a5aaf4305776f878f2da066c2988641de8e4919", SalesInvoiceRequestHash.Compute(stockOnly));
        Assert.NotEqual(SalesInvoiceRequestHash.Compute(stockOnly), SalesInvoiceRequestHash.Compute(stockOnly with { ServiceLines = [] }));
    }

    [Fact]
    public async Task The_candidate_read_without_the_invoice_read_permission_is_403_before_any_order_is_read()
    {
        var (invoicing, _) = await ServiceInvoicingAsync("svc-denied");
        invoicing.World.Authority.Denied.Add(SalesPermissionManifestV1.InvoicesRead);

        var denied = await Assert.ThrowsAsync<SalesDraftServiceException>(() => invoicing.Service().GetServiceLineCandidatesAsync(Account));

        Assert.Equal(403, denied.Status);
        Assert.Empty(invoicing.World.Store.ServiceLineCursors);
    }
}
