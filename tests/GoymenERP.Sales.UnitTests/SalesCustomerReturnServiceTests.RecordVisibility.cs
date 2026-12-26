using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using static GoymenERP.Sales.UnitTests.SalesCustomerReturnFixtures;

namespace GoymenERP.Sales.UnitTests;

/// <summary>AG-006 (Q-14) on the customer return: hidden means missing, before the replay, the version and the state. SENTETIK.</summary>
public sealed partial class SalesCustomerReturnServiceTests
{
    private const string AllRecords = ErpPermissions.OrganizationSitesRead;

    private sealed class SeenReturns(params Guid[] seen) : ISalesDocumentVisibilityStoreV1
    {
        private Task<IReadOnlySet<Guid>> Answer(IReadOnlyCollection<Guid> ids) => Task.FromResult<IReadOnlySet<Guid>>(ids.Where(seen.Contains).ToHashSet());
        public Task<IReadOnlySet<Guid>> VisibleOrdersAsync(IReadOnlyCollection<Guid> ids, RecordVisibilityV1 visibility, CancellationToken token = default) => Answer(ids);
        public Task<IReadOnlyList<Guid>> ListVisibleOrderIdsAsync(RecordVisibilityV1 visibility, int take, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlySet<Guid>> VisibleInvoicesAsync(IReadOnlyCollection<Guid> ids, RecordVisibilityV1 visibility, CancellationToken token = default) => Answer(ids);
        public Task<IReadOnlySet<Guid>> VisibleSubcontractInvoicesAsync(IReadOnlyCollection<Guid> ids, RecordVisibilityV1 visibility, CancellationToken token = default) => Answer(ids);
        public Task<IReadOnlySet<Guid>> VisibleCustomerReturnsAsync(IReadOnlyCollection<Guid> ids, RecordVisibilityV1 visibility, CancellationToken token = default) => Answer(ids);
    }

    private static (SalesCustomerReturnService Service, Store Store, InvoiceProxy Invoices, Authority Authority) Own(params Guid[] seen)
    {
        var store = new Store();
        var invoices = InvoiceProxy.Create();
        invoices.Invoice = OneLineInvoice();
        var authority = new Authority();
        authority.Denied.Add(AllRecords);
        return (new SalesCustomerReturnService(new CompanyContext(), new User(Approver), authority, new Correlation(), store, invoices.Service,
            TimeProvider.System, new FinancePort(SalesCustomerReturnFinanceOutcomeV1.Admitted), new SeenReturns(seen)) { RecordsAllReadPermission = AllRecords }, store, invoices, authority);
    }

    [Fact]
    public async Task Record_visibility_a_hidden_return_is_missing_for_every_read_and_command()
    {
        var (service, store, _, _) = Own();
        store.Stored = Draft();
        var stale = new SalesDraftStateCommandRequest("9");
        var acts = new (string Name, Func<Task> Act)[]
        {
            ("read", () => service.GetCustomerReturnAsync(ReturnId)),
            ("installments", () => service.GetCustomerReturnInstallmentsAsync(ReturnId)),
            ("submit", () => service.SubmitCustomerReturnAsync(ReturnId, stale, Metadata)),
            ("approve", () => service.ApproveCustomerReturnAsync(ReturnId, stale, Metadata)),
            ("reject", () => service.RejectCustomerReturnAsync(ReturnId, stale, Metadata)),
            ("cancel", () => service.CancelCustomerReturnAsync(ReturnId, stale, Metadata)),
            ("finalize", () => service.FinalizeCustomerReturnAsync(ReturnId, new FinalizeSalesCustomerReturnRequest("9"), Metadata)),
        };
        foreach (var (name, act) in acts)
        {
            var refused = await Refused(act);
            Assert.Equal((name, 404, "not_found"), (name, refused.Status, refused.Code));
        }

        Assert.Empty(store.Calls);
        Assert.Empty(store.Refusals);

        var visible = Own(ReturnId);
        visible.Store.Stored = Draft();
        Assert.Equal(ReturnId, (await visible.Service.GetCustomerReturnAsync(ReturnId)).Id);
    }

    [Fact]
    public async Task Record_visibility_a_return_of_a_hidden_invoice_is_refused_like_one_of_a_missing_invoice()
    {
        var (service, store, invoices, _) = Own();
        var hidden = await Refused(() => service.CreateCustomerReturnAsync(CreateRequest(), Metadata));
        Assert.Equal((422, SalesCustomerReturnProblemCodesV1.InvoiceNotFound), (hidden.Status, hidden.Code));
        Assert.Equal(0, invoices.Calls);
        Assert.DoesNotContain("store", store.Calls);
        Assert.NotNull(await Own(OneLineInvoice().Id).Service.CreateCustomerReturnAsync(CreateRequest(), Metadata));
    }
}
