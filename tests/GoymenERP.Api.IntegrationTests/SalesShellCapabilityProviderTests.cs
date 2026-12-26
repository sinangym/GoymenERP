using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Counterparty.Infrastructure.Shell;
using GoymenERP.Modules.Organization.Infrastructure.Shell;
using GoymenERP.Modules.Product.Infrastructure.Shell;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Sales's real shell capability provider, published (S03-c): the three draft screens (S-02 list,
/// S-03 create, S-04 detail) are published to the shell and open only for an actor holding the Sales
/// permission. These checks need no database; the granted/denied answer through the real host on a real
/// SQL Server is <see cref="SalesShellCapabilitySqlServerRelationalAcceptanceTests"/>.
/// </summary>
public sealed class SalesShellCapabilityProviderTests
{
    private static readonly Guid CompanyA = Guid.Parse("10000000-0000-0000-0000-000000000001");

    [Fact]
    public void The_registry_accepts_the_published_provider_with_its_pinned_ids_routes_and_permissions()
    {
        var provider = new SalesShellCapabilityProvider();
        var registry = new ShellCapabilityRegistry([provider],
            new ShellCapabilityAuthorityCatalog([ShellCapabilityRegistry.ComputeCandidateRevision([provider])]));

        Assert.Equal("SALES", provider.Owner);
        // The three screens (one permission each, no parent), the SALES-A1 approve CONTROL, and the
        // S05 commercial-price write CONTROL, the AT-021 floor-exception approval CONTROL, the DEC-SAL-003
        // delivery-schedule CONTROL and the DEC-SAL-005 cancel CONTROL of the detail. Controls reuse the detail route,
        // combine read with their command permission, and remain parented by the detail capability.
        Assert.Equal(
            [
                ("sales.contract-discount.work-decision", "/onaylarim/sales.contract-discount.v1/:approvalId",
                    SalesPermissionManifestV1.ContractsDiscountApprove, (string?)null),
                // AG-079 / AG-108 (Sales 1.39): the S-11 contract screen on the contract read alone (amounts withheld without the price
                // read) and its create, discount decision and increase decision CONTROLS (read + each one's own name).
                ("sales.contracts.commitment.increase-approve", "/satis/baglantilar",
                    $"{SalesPermissionManifestV1.ContractsRead}+{SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove}", "sales.contracts.list"),
                ("sales.contracts.create", "/satis/baglantilar",
                    $"{SalesPermissionManifestV1.ContractsRead}+{SalesPermissionManifestV1.ContractsWrite}", "sales.contracts.list"),
                ("sales.contracts.discount-approve", "/satis/baglantilar",
                    $"{SalesPermissionManifestV1.ContractsRead}+{SalesPermissionManifestV1.ContractsDiscountApprove}", "sales.contracts.list"),
                ("sales.contracts.list", "/satis/baglantilar", SalesPermissionManifestV1.ContractsRead, null),
                ("sales.customer-return.work-decision", "/onaylarim/sales.customer-return.v1/:approvalId",
                    $"{SalesPermissionManifestV1.ReturnsApprove}+{SalesPermissionManifestV1.OrdersPriceRead}", (string?)null),
                // UI-70b (Sales 1.25; SAT-D290): the S-10 customer return screens on the returns names plus the price read (the
                // answers carry amounts), and the submit / approve / finalize CONTROLS of the return detail.
                ("sales.customer-returns.approve", "/satis/iadeler/:returnId",
                    $"{SalesPermissionManifestV1.ReturnsRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.ReturnsApprove}", "sales.customer-returns.detail"),
                ("sales.customer-returns.create", "/satis/iadeler/yeni",
                    $"{SalesPermissionManifestV1.ReturnsWrite}+{SalesPermissionManifestV1.OrdersPriceRead}", (string?)null),
                ("sales.customer-returns.detail", "/satis/iadeler/:returnId",
                    $"{SalesPermissionManifestV1.ReturnsRead}+{SalesPermissionManifestV1.OrdersPriceRead}", null),
                ("sales.customer-returns.finalize", "/satis/iadeler/:returnId",
                    $"{SalesPermissionManifestV1.ReturnsRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.ReturnsFinalize}", "sales.customer-returns.detail"),
                ("sales.customer-returns.list", "/satis/iadeler",
                    $"{SalesPermissionManifestV1.ReturnsRead}+{SalesPermissionManifestV1.OrdersPriceRead}", null),
                ("sales.customer-returns.submit", "/satis/iadeler/:returnId",
                    $"{SalesPermissionManifestV1.ReturnsRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.ReturnsWrite}", "sales.customer-returns.detail"),
                ("sales.discount-exception.work-decision", "/onaylarim/sales.discount-exception.v1/:approvalId",
                    SalesPermissionManifestV1.OrdersDiscountExceptionApprove, null),
                // UI-60 (Sales 1.9): the S-07 dispatch list on the order read.
                ("sales.dispatches.list", "/satis/sevkiyatlar", SalesPermissionManifestV1.DraftsRead, null),
                ("sales.drafts.create", "/satis/siparisler/yeni", SalesPermissionManifestV1.DraftsCreate, null),
                ("sales.drafts.detail", "/satis/siparisler/:draftId", SalesPermissionManifestV1.DraftsRead, null),
                ("sales.drafts.list", "/satis/siparisler", SalesPermissionManifestV1.DraftsRead, null),
                // UI-61 (Sales 1.9): the S-08 invoice candidates on their own name.
                ("sales.invoice-candidates.list", "/satis/faturaya-hazir", SalesPermissionManifestV1.InvoicesRead, null),
                ("sales.invoice.work-decision", "/onaylarim/sales.invoice.v1/:approvalId",
                    $"{SalesPermissionManifestV1.InvoicesApprove}+{SalesPermissionManifestV1.OrdersPriceRead}", null),
                // UI-63 (Sales 1.19; SAT-D238, 1.20): the S-09 invoice list on the invoice read alone; its list read withholds the amounts.
                // API-33 / API-36 (Sales 1.27): the invoice CONTROLS of the S-09 list (invoice read + price read + each one's own name).
                ("sales.invoices.approve", "/satis/faturalar",
                    $"{SalesPermissionManifestV1.InvoicesRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.InvoicesApprove}", "sales.invoices.list"),
                ("sales.invoices.finalize", "/satis/faturalar",
                    $"{SalesPermissionManifestV1.InvoicesRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.InvoicesFinalize}", "sales.invoices.list"),
                ("sales.invoices.list", "/satis/faturalar", SalesPermissionManifestV1.InvoicesRead, null),
                ("sales.invoices.match", "/satis/faturalar",
                    $"{SalesPermissionManifestV1.InvoicesRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.InvoicesMatch}", "sales.invoices.list"),
                ("sales.invoices.official-cancellation", "/satis/fatura-resmi-iptal", SalesPermissionManifestV1.InvoicesFinalize, null),
                ("sales.invoices.write", "/satis/faturalar",
                    $"{SalesPermissionManifestV1.InvoicesRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.InvoicesWrite}", "sales.invoices.list"),
                ("sales.order-draft.work-decision", "/onaylarim/sales.order-draft.v1/:approvalId",
                    SalesPermissionManifestV1.OrdersApprove, null),
                ("sales.orders.approve", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersApprove}", "sales.drafts.detail"),
                ("sales.orders.cancel", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersCancel}", "sales.drafts.detail"),
                // SAT-D32: the user-closure CONTROL of the detail (read + its own name, never the force-close name).
                ("sales.orders.close", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersClose}", "sales.drafts.detail"),
                ("sales.orders.customer-acceptance.record", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord}", "sales.drafts.detail"),
                ("sales.orders.delivery-schedule.write", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersDeliveryScheduleWrite}", "sales.drafts.detail"),
                // No 30 / SAT-D12: the force-close CONTROL of the detail (read + its own name, never the cancel name).
                ("sales.orders.force-close", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersForceClose}", "sales.drafts.detail"),
                // API-04: the header-revision CONTROL of the detail (read + its own name).
                ("sales.orders.header.write", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersHeaderWrite}", "sales.drafts.detail"),
                // SAT-D17 / SAT-D168: the line-closure CONTROL of the detail (read + its own name).
                ("sales.orders.lines.close", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersLineClose}", "sales.drafts.detail"),
                // SAT-D30: the over-delivery approval CONTROL of the detail (read + its own name).
                ("sales.orders.over-delivery.approve", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersOverDeliveryApprove}", "sales.drafts.detail"),
                ("sales.orders.price-floor-exception.approve", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove}", "sales.drafts.detail"),
                ("sales.orders.price.write", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersPriceWrite}", "sales.drafts.detail"),
                // DEC-SAL-002: the quantity-revision CONTROL of the detail.
                ("sales.orders.quantity.write", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersQuantityWrite}", "sales.drafts.detail"),
                // API-07 (Sales 1.24): the risk exception decision and request CONTROLS of the detail (read + each one's own name).
                ("sales.orders.risk-exception.approve", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersRiskExceptionApprove}", "sales.drafts.detail"),
                ("sales.orders.risk-exception.request", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersRiskExceptionRequest}", "sales.drafts.detail"),
                // AG-109 (Sales 1.39): the shipment request CONTROL of the detail on the order read alone.
                ("sales.orders.shipment-requests", "/satis/siparisler/:draftId", SalesPermissionManifestV1.DraftsRead, "sales.drafts.detail"),
                // S-2 API-11 (Sales 1.22): the source-plan CONTROL of the detail (read + its own name).
                ("sales.orders.source-plan.write", "/satis/siparisler/:draftId",
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersSourcePlanWrite}", "sales.drafts.detail"),
                // UI-20 (shell contract 1.8): the S-01 quote screens and their two controls — revision/loss on the quote write
                // name, conversion on the quote write name AND the order create name (the two names the command measures).
                ("sales.over-delivery-request.work-decision", "/onaylarim/sales.over-delivery-request.v1/:approvalId",
                    SalesPermissionManifestV1.OrdersOverDeliveryApprove, null),
                ("sales.price-floor-exception.work-decision", "/onaylarim/sales.price-floor-exception.v1/:approvalId",
                    SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove, null),
                ("sales.quote-conversion-request.work-decision", "/onaylarim/sales.quote-conversion-request.v1/:approvalId",
                    SalesPermissionManifestV1.QuotesExpiredConversionApprove, null),
                ("sales.quotes.convert", "/satis/teklifler/:quoteId",
                    $"{SalesPermissionManifestV1.QuotesRead}+{SalesPermissionManifestV1.QuotesWrite}+{SalesPermissionManifestV1.DraftsCreate}",
                    "sales.quotes.detail"),
                ("sales.quotes.create", "/satis/teklifler/yeni", SalesPermissionManifestV1.QuotesWrite, null),
                ("sales.quotes.detail", "/satis/teklifler/:quoteId", SalesPermissionManifestV1.QuotesRead, null),
                // SAT-D24 / SAT-D44 (1.10): the expired-quote approval CONTROL (read + its own name).
                ("sales.quotes.expired-conversion.approve", "/satis/teklifler/:quoteId",
                    $"{SalesPermissionManifestV1.QuotesRead}+{SalesPermissionManifestV1.QuotesExpiredConversionApprove}", "sales.quotes.detail"),
                ("sales.quotes.list", "/satis/teklifler", SalesPermissionManifestV1.QuotesRead, null),
                ("sales.quotes.write", "/satis/teklifler/:quoteId",
                    $"{SalesPermissionManifestV1.QuotesRead}+{SalesPermissionManifestV1.QuotesWrite}", "sales.quotes.detail"),
                ("sales.remainder-change.work-decision", "/onaylarim/sales.remainder-change.v1/:approvalId",
                    SalesPermissionManifestV1.OrdersApprove, null),
                // UI-80 (1.11): the Sales reports screen on its own read name.
                ("sales.reports.view", "/satis/raporlar", SalesPermissionManifestV1.ReportsRead, null),
                // UI-20: the S-01 request screens and the SAT-D22 single-approver decision control of the detail.
                ("sales.request.work-decision", "/onaylarim/sales.request.v1/:approvalId",
                    SalesPermissionManifestV1.RequestsApprove, null),
                ("sales.requests.approve", "/satis/talepler/:requestId",
                    $"{SalesPermissionManifestV1.RequestsRead}+{SalesPermissionManifestV1.RequestsApprove}", "sales.requests.detail"),
                ("sales.requests.create", "/satis/talepler/yeni", SalesPermissionManifestV1.RequestsWrite, null),
                ("sales.requests.detail", "/satis/talepler/:requestId", SalesPermissionManifestV1.RequestsRead, null),
                ("sales.requests.list", "/satis/talepler", SalesPermissionManifestV1.RequestsRead, null),
                ("sales.risk-exception.work-decision", "/onaylarim/sales.risk-exception.v1/:approvalId",
                    SalesPermissionManifestV1.OrdersRiskExceptionApprove, null),
                ("sales.subcontract-invoice.work-decision", "/onaylarim/sales.subcontract-invoice.v1/:approvalId",
                    $"{SalesPermissionManifestV1.InvoicesApprove}+{SalesPermissionManifestV1.OrdersPriceRead}", null),
            ],
            registry.Registrations.Select(registration => (registration.Declaration.CapabilityId,
                registration.Declaration.RoutePath, string.Join('+', registration.Declaration.RequiredPermissions),
                registration.Declaration.ParentCapabilityId)));
        Assert.All(registry.Registrations, registration =>
        {
            // Company permissions, published; never a global Product operation.
            Assert.True(registration.Declaration.ImplementationAvailable);
            Assert.Null(registration.Declaration.GlobalProductOperation);
        });
    }

    [Fact]
    public void A_registry_with_the_published_Sales_provider_stays_fail_closed_under_the_staged_authority()
    {
        // The catalog only accepts the revisions it names: publishing the Sales screens without approving
        // the new revision refuses the whole registry instead of serving an unreviewed set.
        IShellCapabilityProvider[] providers =
        [
            new CounterpartyShellCapabilityProvider(), new OrganizationShellCapabilityProvider(),
            new ProductShellCapabilityProvider(), new SalesShellCapabilityProvider(),
        ];

        Assert.Throws<InvalidOperationException>(() => new ShellCapabilityRegistry(providers,
            new ShellCapabilityAuthorityCatalog([ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetailOrganizationV13AndProductV12])));
        Assert.NotEqual(ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetailOrganizationV13AndProductV12,
            ShellCapabilityRegistry.ComputeCandidateRevision(providers));
    }

    [Fact]
    public async Task The_normal_host_registers_the_published_Sales_provider_under_an_accepted_revision_and_grants_nothing_ungranted()
    {
        await using var factory = new GoymenErpApiFactory();
        var providers = factory.Services.GetServices<IShellCapabilityProvider>().ToArray();
        Assert.Contains(providers, provider => provider is SalesShellCapabilityProvider);
        var revision = ShellCapabilityRegistry.ComputeCandidateRevision(providers);
        // The value printed here is the one the central authority constant must pin.
        Assert.True(factory.Services.GetRequiredService<ShellCapabilityAuthorityCatalog>().Accepts(revision),
            $"The host's shell authority catalog does not accept the registry revision {revision}.");

        // A published declaration grants nothing: this actor holds no Sales permission, so no Sales screen.
        using var client = factory.CreateClientFor(TestUsers.CompanyA, CompanyA);
        using var response = await client.GetAsync("/api/v1/shell/capabilities");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var snapshot = (await response.Content.ReadFromJsonAsync<ShellCapabilitySnapshot>())!;
        Assert.DoesNotContain(snapshot.Capabilities, capability => capability.StartsWith("sales.", StringComparison.Ordinal));
    }
}
