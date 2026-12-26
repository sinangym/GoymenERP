using System.Reflection;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-006 (Q-14): what the real-SQL acceptance does not reach — the stored answer of a key, a missing store, and today's state.</summary>
public sealed partial class PurchaseIncomingInvoiceWorkflowTests
{
    private const string AllRecords = ErpPermissions.OrganizationSitesRead;

    [Fact]
    public async Task A_replayed_match_does_not_tell_the_stored_answer_once_the_invoice_is_no_longer_visible()
    {
        var world = new World(recorded: true); world.Matching = new MatchSource(world.Store);
        var visible = new VisibleDocuments();
        var request = new PurchaseIncomingInvoiceMatchRequestV1("1", [new(world.Store.Current.Lines[0].Id, Guid.NewGuid(), Guid.NewGuid(), "10")]);
        await Service(world, visible).MatchAsync(world.Id, request, Metadata("visible"));
        Assert.True((await Service(world, visible).MatchAsync(world.Id, request, Metadata("visible"))).IsReplay);

        world.Authority.Denied = AllRecords;
        var reads = world.Store.Reads;
        var hidden = await Assert.ThrowsAsync<PurchasingServiceException>(() => Service(world, visible).MatchAsync(world.Id, request, Metadata("visible")));
        Assert.Equal((404, "not_found", false), (hidden.Status, hidden.Code, hidden.IsReplay));
        Assert.Equal(reads, world.Store.Reads);

        visible.Invoices.Add(world.Id);
        Assert.Equal(world.Id, (await Service(world, visible).ReadAsync(world.Id)).Id);
        Assert.Equal(RecordVisibilityV1.Own(world.User.Actor), visible.Last);
    }

    [Fact]
    public async Task An_own_only_reader_without_a_visibility_store_is_unavailable_and_an_uncatalogued_name_changes_nothing()
    {
        var world = new World(recorded: true);
        world.Authority.Denied = AllRecords;
        Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => Service(world, null).ReadAsync(world.Id))).Status);
        Assert.Equal(0, world.Store.Reads);

        Assert.False(ErpPermissions.IsKnown(PurchasingServiceBindings.ProposedRecordsAllRead));
        Assert.Equal(world.Id, (await world.Service().ReadAsync(world.Id)).Id);
    }

    private static PurchaseIncomingInvoiceWorkflow Service(World world, IPurchasingDocumentVisibilityStoreV1? visible)
    {
        var service = new PurchaseIncomingInvoiceWorkflow(world.Company, world.User, world.Authority, new Correlation(), world.Store, new Clock(),
            world.Finance, world.Diagnostics, world.Matching, documentVisibility: visible);
        typeof(PurchaseIncomingInvoiceWorkflow).GetProperty("RecordsAllReadPermission", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(service, AllRecords);
        return service;
    }

    private sealed class VisibleDocuments : IPurchasingDocumentVisibilityStoreV1
    {
        public HashSet<Guid> Invoices { get; } = [];
        public RecordVisibilityV1? Last { get; private set; }
        public Task<IReadOnlySet<Guid>> VisibleOrdersAsync(IReadOnlyCollection<Guid> orderIds, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());
        public Task<IReadOnlySet<Guid>> VisibleServiceOrdersAsync(IReadOnlyCollection<Guid> serviceOrderIds, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());
        public Task<IReadOnlySet<Guid>> VisibleIncomingInvoicesAsync(IReadOnlyCollection<Guid> invoiceIds, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default)
        {
            Last = visibility;
            return Task.FromResult<IReadOnlySet<Guid>>(invoiceIds.Where(Invoices.Contains).ToHashSet());
        }
    }
}
