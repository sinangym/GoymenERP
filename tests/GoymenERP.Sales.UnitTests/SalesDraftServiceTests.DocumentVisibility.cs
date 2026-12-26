using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// AG-006 (Q-14) on the documents made from an order: a representative sees an invoice, a dispatch note, a subcontract invoice and an
/// official cancellation of an order they see, whoever issued it; a hidden document is answered exactly like a missing one, before the
/// key's replay, the version and the state. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    /// <summary>The visible documents as the store would answer them; it is asked only for an own-only scope.</summary>
    private sealed class SeenDocuments(params Guid[] seen) : ISalesDocumentVisibilityStoreV1
    {
        public HashSet<Guid> Seen { get; } = [.. seen];
        public int Asked { get; private set; }

        public Task<IReadOnlySet<Guid>> VisibleOrdersAsync(IReadOnlyCollection<Guid> ids, RecordVisibilityV1 visibility, CancellationToken token = default) => Answer(ids, visibility);
        public Task<IReadOnlySet<Guid>> VisibleInvoicesAsync(IReadOnlyCollection<Guid> ids, RecordVisibilityV1 visibility, CancellationToken token = default) => Answer(ids, visibility);
        public Task<IReadOnlySet<Guid>> VisibleSubcontractInvoicesAsync(IReadOnlyCollection<Guid> ids, RecordVisibilityV1 visibility, CancellationToken token = default) => Answer(ids, visibility);
        public Task<IReadOnlySet<Guid>> VisibleCustomerReturnsAsync(IReadOnlyCollection<Guid> ids, RecordVisibilityV1 visibility, CancellationToken token = default) => Answer(ids, visibility);

        public Task<IReadOnlyList<Guid>> ListVisibleOrderIdsAsync(RecordVisibilityV1 visibility, int take, CancellationToken token = default)
        {
            Assert.Equal(RecordVisibilityKindV1.Own, visibility.Kind);
            return Task.FromResult<IReadOnlyList<Guid>>([.. Seen.Take(take)]);
        }

        private Task<IReadOnlySet<Guid>> Answer(IReadOnlyCollection<Guid> ids, RecordVisibilityV1 visibility)
        {
            Assert.Equal(RecordVisibilityKindV1.Own, visibility.Kind);
            Asked++;
            return Task.FromResult<IReadOnlySet<Guid>>(ids.Where(Seen.Contains).ToHashSet());
        }
    }

    private static SalesInvoiceService VisibleInvoices(InvoiceWorld invoicing, ISalesDocumentVisibilityStoreV1? documents)
    {
        var company = new CompanyContext();
        company.Set(Company);
        return new SalesInvoiceService(company, invoicing.World.User, invoicing.World.Authority, new FixedCorrelation(), invoicing.Invoices,
            invoicing.World.Store, invoicing.World.Settings, invoicing.World.Clock, invoicing.Shipments, invoicing.Rates, invoicing.Official,
            weighingDifferences: invoicing.Weighings, documentVisibility: documents) { RecordsAllReadPermission = AllRecords };
    }

    [Fact]
    public async Task Document_visibility_an_invoice_opens_for_who_sees_its_order_and_a_hidden_one_is_missing_for_every_command()
    {
        var invoicing = await InvoiceWorld.CreateAsync();
        var owner = invoicing.World.User.Id;
        var created = (await invoicing.Service().CreateInvoiceAsync(invoicing.Request(), Metadata("dv-1"))).Invoice;
        await invoicing.Service().SubmitInvoiceAsync(created.Id, Command("1"), Metadata("dv-submitted"));
        var seen = new SeenDocuments(created.Id);
        As(invoicing.World, FirstRep);
        Assert.Equal(created.Id, (await VisibleInvoices(invoicing, seen).GetInvoiceAsync(created.Id)).Id);

        As(invoicing.World, SecondRep);
        var hidden = VisibleInvoices(invoicing, new SeenDocuments());
        var match = new MatchSalesInvoiceRequest("9", "ABC2026000000001", Guid.NewGuid().ToString("D"));
        // The stale version ("9") would answer 409 on a visible invoice: the hidden one tells neither its version nor its state.
        var acts = new (string Name, Func<Guid, Task> Act)[]
        {
            ("read", id => hidden.GetInvoiceAsync(id)),
            ("submit", id => hidden.SubmitInvoiceAsync(id, Command("9"), Metadata("dv-submit-" + id))),
            ("approve", id => hidden.ApproveInvoiceAsync(id, Command("9"), Metadata("dv-approve-" + id))),
            ("reject", id => hidden.RejectInvoiceAsync(id, Command("9"), Metadata("dv-reject-" + id))),
            ("cancel", id => hidden.CancelInvoiceAsync(id, new CancelSalesInvoiceRequest("9", "SENTETIK"), Metadata("dv-cancel-" + id))),
            ("match", id => hidden.MatchInvoiceAsync(id, match, Metadata("dv-match-" + id))),
            ("finalize", id => hidden.FinalizeInvoiceAsync(id, Command("9"), Metadata("dv-finalize-" + id))),
            ("resend", id => hidden.ResendFinanceAdmissionAsync(id, Command("9"), Metadata("dv-resend-" + id))),
        };
        foreach (var (name, act) in acts)
        {
            Assert.Equal((name, (404, "not_found", false)), (name, await RefusalAsync(() => act(created.Id))));
            Assert.Equal((name, (404, "not_found", false)), (name, await RefusalAsync(() => act(Guid.NewGuid()))));
        }

        // A stored answer of the actor's own key is not told either once the invoice is hidden from them.
        As(invoicing.World, owner);
        Assert.Equal((404, "not_found", false), await RefusalAsync(() =>
            VisibleInvoices(invoicing, new SeenDocuments()).SubmitInvoiceAsync(created.Id, Command("1"), Metadata("dv-submitted"))));
        As(invoicing.World, Manager);
        var untouched = new SeenDocuments();
        Assert.Equal("PendingApproval", (await VisibleInvoices(invoicing, untouched).GetInvoiceAsync(created.Id)).State);
        Assert.Equal(0, untouched.Asked);
    }

    [Fact]
    public async Task Document_visibility_an_own_only_actor_without_the_visibility_store_is_unavailable_never_shown()
    {
        var invoicing = await InvoiceWorld.CreateAsync();
        var created = (await invoicing.Service().CreateInvoiceAsync(invoicing.Request(), Metadata("dv-1"))).Invoice;
        As(invoicing.World, SecondRep);
        Assert.Equal((503, "service_unavailable", false), await RefusalAsync(() => VisibleInvoices(invoicing, null).GetInvoiceAsync(created.Id)));
    }

    [Fact]
    public async Task Document_visibility_a_shipment_of_a_hidden_order_is_not_invoiceable_and_the_orders_invoices_are_missing_with_it()
    {
        var invoicing = await InvoiceWorld.CreateAsync();
        var order = invoicing.Order.Draft.Id;
        As(invoicing.World, SecondRep);
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            VisibleInvoices(invoicing, new SeenDocuments()).CreateInvoiceAsync(invoicing.Request(), Metadata("dv-create")));
        Assert.Equal([new SalesDraftFieldError("shares[0]", SalesInvoiceReasonCodesV1.ShareNotInvoiceable)], refused.Errors);
        Assert.Equal((404, "not_found", false), await RefusalAsync(() => VisibleInvoices(invoicing, new SeenDocuments()).GetDraftInvoicesAsync(order)));
        Assert.Empty(invoicing.Invoices.Stored);
        Assert.NotNull(await VisibleInvoices(invoicing, new SeenDocuments(order)).CreateInvoiceAsync(invoicing.Request(), Metadata("dv-create")));
    }

    [Fact]
    public async Task Document_visibility_an_invoice_list_and_export_read_under_a_scope_lost_meanwhile_are_not_released()
    {
        var invoicing = await InvoiceWorld.CreateAsync();
        var acts = new Func<Task>[]
        {
            () => VisibleInvoices(invoicing, new SeenDocuments()).GetInvoicesAsync(new SalesInvoiceListQuery()),
            () => VisibleInvoices(invoicing, new SeenDocuments()).ExportInvoicesAsync(new SalesInvoiceExportQuery(SalesInvoiceApiV1.ExportFormatXlsx, Day, Day)),
            () => VisibleInvoices(invoicing, new SeenDocuments()).GetServiceLineCandidatesAsync(Account),
        };
        foreach (var act in acts)
        {
            As(invoicing.World, Manager);
            var measured = 0;
            invoicing.World.Authority.OnRead = (permission, _) =>
            {
                if (permission == AllRecords && ++measured == 1) invoicing.World.Authority.Denied.Add(AllRecords);
            };
            Assert.Equal((403, "forbidden", false), await RefusalAsync(act));
            Assert.Equal(2, measured);
        }
    }

    [Fact]
    public async Task Document_visibility_a_subcontract_invoice_and_its_order_are_missing_for_who_sees_neither()
    {
        var fixture = await SubcontractInvoicing.CreateAsync();
        var created = new SubcontractLifecycleWorld(pending: true).Invoice;
        fixture.Invoices.Stored[created.Id] = created;
        SalesInvoiceService Service(ISalesDocumentVisibilityStoreV1 documents)
        {
            var company = new CompanyContext();
            company.Set(Company);
            return new SalesInvoiceService(company, fixture.World.User, fixture.World.Authority, new FixedCorrelation(), new FakeInvoiceStore(),
                fixture.World.Store, fixture.World.Settings, fixture.World.Clock, subcontractInvoices: fixture.Invoices,
                subcontractInvoiceList: new SubcontractListStore(fixture.Order.Draft.Id), documentVisibility: documents)
                { RecordsAllReadPermission = AllRecords };
        }

        As(fixture.World, SecondRep);
        Assert.Equal((404, "not_found", false), await RefusalAsync(() => Service(new SeenDocuments()).GetSubcontractServiceInvoiceAsync(created.Id)));
        Assert.Equal((404, "not_found", false), await RefusalAsync(() => Service(new SeenDocuments()).ListSubcontractInvoicesAsync(fixture.Order.Draft.Id, new())));
        Assert.Equal((404, "not_found", false), await RefusalAsync(() => Service(new SeenDocuments()).CreateSubcontractServiceInvoiceAsync(fixture.Request(), Metadata("dv-fason-2"))));
        Assert.Equal(created.Id, (await Service(new SeenDocuments(created.Id)).GetSubcontractServiceInvoiceAsync(created.Id)).Id);
    }

    private static SalesDispatchReadService VisibleDispatches(DispatchWorld dispatch, ISalesDocumentVisibilityStoreV1 documents)
    {
        var company = new CompanyContext();
        company.Set(Company);
        return new SalesDispatchReadService(company, dispatch.User, dispatch.Authority, new SalesDispatchReadBindings(DispatchRead, InvoiceRead),
            dispatch.Orders, dispatch.Displays, dispatch.Notes, dispatch.Shipments, null, dispatch.Weighings, documentVisibility: documents)
            { RecordsAllReadPermission = AllRecords };
    }

    [Fact]
    public async Task Document_visibility_the_dispatch_list_shows_the_notes_of_visible_orders_and_skips_pages_without_one()
    {
        var dispatch = new DispatchWorld();
        dispatch.Authority.Denied.Add(AllRecords);
        var mine = dispatch.AddOrder("SO-1", Party, Account, Currency, (KgUnit, true));
        var other = dispatch.AddOrder("SO-2", Party, Account, Currency, (KgUnit, true));
        var hidden = dispatch.Note(SalesDispatchNoteStateV1.Approved, "IRS-2", other, (0, 1m));
        var shown = dispatch.Note(SalesDispatchNoteStateV1.Approved, "IRS-1", mine, (0, 1m));
        dispatch.Notes.Answer = query => query.Cursor is null
            ? new(SalesDispatchReadOutcomeV1.Found, Company, [hidden], "p2")
            : new(SalesDispatchReadOutcomeV1.Found, Company, [hidden, shown], "p3");

        var page = await VisibleDispatches(dispatch, new SeenDocuments(mine.OrderId)).GetDispatchesAsync(new SalesDispatchListQuery(20, null, null));

        Assert.Equal(shown.DispatchNoteId, Assert.Single(page.Items).Id);
        Assert.Equal("p3", page.NextCursor);
        Assert.Equal([null, "p2"], dispatch.Notes.Asked.Select(query => query.Cursor));

        // Nothing visible anywhere: the search is bounded and the owner's cursor still reaches the rest.
        dispatch.Notes.Asked.Clear();
        dispatch.Notes.Answer = query => new(SalesDispatchReadOutcomeV1.Found, Company, [hidden], "next");
        var none = await VisibleDispatches(dispatch, new SeenDocuments()).GetDispatchesAsync(new SalesDispatchListQuery(20, null, null));
        Assert.Empty(none.Items);
        Assert.Equal("next", none.NextCursor);
        Assert.Equal(20, dispatch.Notes.Asked.Count);
    }

    [Fact]
    public async Task Document_visibility_a_hidden_notes_weighing_difference_is_missing_and_its_share_is_no_invoice_candidate()
    {
        var dispatch = new DispatchWorld();
        dispatch.Authority.Denied.Add(AllRecords);
        var mine = dispatch.AddOrder("SO-1", Party, Account, Currency, (KgUnit, true));
        var other = dispatch.AddOrder("SO-2", Party, Account, Currency, (KgUnit, true));
        var note = Guid.NewGuid();
        var service = VisibleDispatches(dispatch, new SeenDocuments(mine.OrderId));

        // The owner that cannot say whose note it is: refused, never opened.
        Assert.Equal((503, SalesDispatchProblemCodesV1.DispatchProviderUnavailable, false), await RefusalAsync(() => service.GetWeighingDifferenceAsync(note)));
        dispatch.Notes.OrdersOf[note] = [other.OrderId];
        Assert.Equal((404, "not_found", false), await RefusalAsync(() => service.GetWeighingDifferenceAsync(note)));
        dispatch.Notes.OrdersOf[note] = [other.OrderId, mine.OrderId];
        dispatch.Weighings.Answer = id => WeighingRecorded(id, theoretical: 1m, scale: 1m);
        Assert.Equal(note, (await service.GetWeighingDifferenceAsync(note)).DispatchNoteId);

        dispatch.Shipments.Answer = _ => new(SalesDispatchReadOutcomeV1.Found, Company,
            [dispatch.Share(note, 1, mine, 0, 1m), dispatch.Share(note, 2, other, 0, 2m)], false, SalesInvoicedStateSourceV1.NoSource);
        var candidates = await service.GetInvoiceCandidatesAsync(new SalesInvoiceCandidateQuery(null));
        Assert.Equal(mine.OrderId, Assert.Single(Assert.Single(candidates.Groups).Shares).SalesOrderId);
    }

    [Fact]
    public async Task Document_visibility_the_control_center_lists_only_the_shipments_of_visible_orders()
    {
        var invoicing = await InvoiceWorld.CreateAsync();
        As(invoicing.World, SecondRep);
        SalesControlCenterService Center(ISalesDocumentVisibilityStoreV1 documents)
        {
            var company = new CompanyContext();
            company.Set(Company);
            return new SalesControlCenterService(company, invoicing.World.User, invoicing.World.Authority, invoicing.Invoices,
                new SalesControlCenterPolicy(), new IstanbulDayClock(new DateOnly(2026, 11, 20)), invoicing.Shipments, documents)
                { RecordsAllReadPermission = AllRecords };
        }

        Assert.Empty((await Center(new SeenDocuments()).GetControlCenterAsync()).Items);
        Assert.Single((await Center(new SeenDocuments(invoicing.Order.Draft.Id)).GetControlCenterAsync()).Items);
    }

    [Fact]
    public async Task Document_visibility_the_there_is_more_mark_is_of_the_visible_shares_and_the_later_own_ones_are_reached()
    {
        var dispatch = new DispatchWorld();
        dispatch.Authority.Denied.Add(AllRecords);
        var mine = dispatch.AddOrder("SO-1", Party, Account, Currency, (KgUnit, true));
        var other = dispatch.AddOrder("SO-2", Party, Account, Currency, (KgUnit, true));
        var (mineNote, otherNote) = (Guid.NewGuid(), Guid.NewGuid());
        var moreOfMine = false;
        // The owner's cut answer holds only the other representative's share; the actor's own one lies after the cut.
        dispatch.Shipments.Answer = query => query.OrderIds is null
            ? new(SalesDispatchReadOutcomeV1.Found, Company, [dispatch.Share(otherNote, 1, other, 0, 2m)], true, SalesInvoicedStateSourceV1.NoSource)
            : new(SalesDispatchReadOutcomeV1.Found, Company,
                query.OrderIds.Contains(mine.OrderId) ? [dispatch.Share(mineNote, 1, mine, 0, 1m)] : [], moreOfMine, SalesInvoicedStateSourceV1.NoSource);

        var answer = await VisibleDispatches(dispatch, new SeenDocuments(mine.OrderId)).GetInvoiceCandidatesAsync(new SalesInvoiceCandidateQuery(null));
        Assert.Equal(mine.OrderId, Assert.Single(Assert.Single(answer.Groups).Shares).SalesOrderId);
        Assert.False(answer.Truncated);
        Assert.Equal([mine.OrderId], dispatch.Shipments.Asked[^1].OrderIds!);

        // Nothing of their own: no share, and no sign that others have some.
        var none = await VisibleDispatches(dispatch, new SeenDocuments()).GetInvoiceCandidatesAsync(new SalesInvoiceCandidateQuery(null));
        Assert.Empty(none.Groups);
        Assert.False(none.Truncated);
        moreOfMine = true;
        Assert.True((await VisibleDispatches(dispatch, new SeenDocuments(mine.OrderId)).GetInvoiceCandidatesAsync(new SalesInvoiceCandidateQuery(null))).Truncated);

        // Without the separation the owner's own mark is shown, from one read.
        dispatch.Authority.Denied.Remove(AllRecords);
        var before = dispatch.Shipments.Asked.Count;
        Assert.True((await VisibleDispatches(dispatch, new SeenDocuments()).GetInvoiceCandidatesAsync(new SalesInvoiceCandidateQuery(null))).Truncated);
        Assert.Equal(before + 1, dispatch.Shipments.Asked.Count);
    }

    [Fact]
    public async Task Document_visibility_an_official_cancellation_of_a_hidden_invoice_is_missing_and_asks_no_evidence()
    {
        var world = new CancellationWorld();
        world.World.Authority.Denied.Add(AllRecords);
        SalesOfficialInvoiceCancellationServiceV1 Service(ISalesDocumentVisibilityStoreV1 documents) => new(world.Company, world.World.User,
            world.World.Authority, new FixedCorrelation(), world.Store, world.Evidence, null, documents) { RecordsAllReadPermission = AllRecords };
        RecordSalesOfficialInvoiceCancellationV1 request = new("9", "SENTETIK", new DateOnly(2026, 11, 1));

        Assert.Equal((404, "not_found", false), await RefusalAsync(() => Service(new SeenDocuments()).RecordAsync(
            SalesOfficialInvoiceKindV1.Normal, world.Id, request, Metadata("dv-official"))));
        Assert.Equal((404, "not_found", false), await RefusalAsync(() => Service(new SeenDocuments()).GetForInvoiceAsync(
            SalesOfficialInvoiceKindV1.Subcontract, world.Id)));
        Assert.Equal((0, 0, 0), (world.Evidence.Calls, world.Store.Writes, world.Store.Refusals));
        Assert.Empty(world.Store.Hashes);
        Assert.NotNull(await Service(new SeenDocuments(world.Id)).RecordAsync(SalesOfficialInvoiceKindV1.Normal, world.Id,
            request with { ExpectedVersion = "4" }, Metadata("dv-official-2")));
    }
}
