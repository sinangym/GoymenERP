using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private const string AllPurchasingRecords = ErpPermissions.OrganizationSitesRead;

    /// <summary>What was decided on a receipt without an order: a service control or a price review.</summary>
    private sealed record DecidedReceipt(Guid DecisionId, Guid AcceptanceId);

    private static async Task AssertHiddenReceiptsAsync(Run run, IServiceProvider services, PurchaseUnorderedInvoiceMatchSourceV1 source, Guid person,
        PurchaseIncomingInvoice invoice, DecidedReceipt service, DecidedReceipt goods)
    {
        var (own, all) = (Workflow(person, false), Workflow(Guid.NewGuid(), true));
        var selection = new PurchaseUnorderedServiceInvoiceSelectionV1(invoice.Lines[0].Id, service.DecisionId, "4");
        var refusals = new (string Name, Func<PurchaseIncomingInvoiceWorkflow, string, Task> Match)[]
        {
            ("services", (workflow, version) => workflow.MatchUnorderedServicesAsync(invoice.Id, new(version, [selection]), Metadata())),
            ("goods", (workflow, version) => workflow.MatchUnorderedAsync(invoice.Id, new(version, [goods.DecisionId]), Metadata())),
            ("mixed", (workflow, version) => workflow.MatchUnorderedMixedAsync(invoice.Id, new(version, [goods.DecisionId], [selection]), Metadata())),
        };

        Assert.Equal((0, 0), await OfferedAsync(own));
        Assert.Equal((1, 1), await OfferedAsync(all));
        foreach (var (name, match) in refusals) await AssertRefusedAsync(name, match);

        // One of the two becomes the person's own: that one is offered, and a request that also names the other is still refused whole.
        await HandOverAsync(service);
        Assert.Equal((1, 0), await OfferedAsync(own));
        await AssertRefusedAsync(refusals[1].Name, refusals[1].Match);
        await AssertRefusedAsync(refusals[2].Name, refusals[2].Match);
        await HandOverAsync(service, Guid.NewGuid());
        await HandOverAsync(goods);
        Assert.Equal((0, 1), await OfferedAsync(own));
        await AssertRefusedAsync(refusals[0].Name, refusals[0].Match);
        await AssertRefusedAsync(refusals[2].Name, refusals[2].Match);
        await HandOverAsync(service);
        Assert.Equal((1, 1), await OfferedAsync(own));
        await refusals[2].Match(own, "1");
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceAttempts"));

        async Task<(int Services, int Goods)> OfferedAsync(PurchaseIncomingInvoiceWorkflow workflow)
        {
            var (offered, reviewed) = (await workflow.ReadUnorderedServiceMatchOptionsAsync(invoice.Id, "1"), await workflow.ReadUnorderedMatchOptionsAsync(invoice.Id, "1"));
            Assert.False(offered.HasMore || reviewed.HasMore);
            return (offered.Items.Count, reviewed.Items.Count);
        }

        // The hidden receipt is answered before the version, and nothing is written.
        async Task AssertRefusedAsync(string name, Func<PurchaseIncomingInvoiceWorkflow, string, Task> match)
        {
            foreach (var version in new[] { "1", "9" })
            {
                var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => match(own, version));
                Assert.Equal((name, 404, "not_found"), (name, refused.Status, refused.Code));
            }

            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceAttempts"));
        }

        Task HandOverAsync(DecidedReceipt receipt, Guid? to = null) => run.ExecuteAsync("UPDATE purchasing.UnorderedAcceptanceAttempts SET ActorId = @actor WHERE AcceptanceId = @id",
            ("@actor", (to ?? person).ToString("D")), ("@id", receipt.AcceptanceId));

        static PurchasingCommandMetadata Metadata() => new("hidden-receipt-" + Guid.NewGuid().ToString("N"), "hidden-receipt", null, GoodsReceiptTime);

        PurchaseIncomingInvoiceWorkflow Workflow(Guid user, bool seesAll)
        {
            var company = services.GetRequiredService<ICompanyContext>(); var db = services.GetRequiredService<PurchasingDbContext>();
            var actor = new FixedCurrentUser(user, CompanyA); var authority = new RecordScopeAuthority(new UnorderedInvoiceAuthority(actor), seesAll);
            var correlation = new CorrelationContext(); correlation.Set("hidden-receipt", null, "Integration", null, null);
            var store = new PurchasingStore(db, company, services.GetRequiredService<IAuditEventCollector>(), TimeProvider.System,
                decisionAuditWriter: services.GetRequiredService<IAuditTransactionWriterV1>());
            return new(company, actor, authority, correlation, store, TimeProvider.System, unorderedMatching: source,
                records: new PurchasingRecordGateV1(db, authority, new PurchasingServiceBindings(RecordsAllReadPermission: AllPurchasingRecords)));
        }
    }

    private sealed class RecordScopeAuthority(IErpAuthorityRevalidationService inner, bool seesAll) : IErpAuthorityRevalidationService
    {
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId, CancellationToken token = default) =>
            inner.RevalidatePermissionScopesAsync(permissions, companyId, token);

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default) =>
            permission != AllPurchasingRecords ? inner.RevalidatePermissionScopeAsync(permission, companyId, token)
                : Task.FromResult(seesAll ? new PermissionScope(true, true, new HashSet<string> { "SENTETIK" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                    : PermissionScope.Denied);
    }
}
