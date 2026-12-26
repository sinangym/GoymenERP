using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Counterparty.Infrastructure.Shell;
using GoymenERP.Modules.Organization.Infrastructure.Shell;
using GoymenERP.Modules.Product.Infrastructure.Shell;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Shell;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SALES-API (#321): the Sales owner's permission names are registered centrally with the same
/// strings (company-wide only, not Critical, no grant), and the staged Sales shell provider joins the
/// module table with its own reviewed normal-host authority.
/// </summary>
public sealed class SalesDraftPermissionAndShellRegistrationTests
{
    [Theory]
    [InlineData(SalesPermissionManifestV1.DraftsCreate, ErpPermissions.SalesDraftsCreate)]
    [InlineData(SalesPermissionManifestV1.DraftsRead, ErpPermissions.SalesDraftsRead)]
    // SALES-A1: the approval name. Company-wide, not Critical (the reason is on ErpPermissions.SalesOrdersApprove).
    [InlineData(SalesPermissionManifestV1.OrdersApprove, ErpPermissions.SalesOrdersApprove)]
    // SALES-P: the price/discount write. Its own name, so drafts.create does not confer it; company-wide
    // and not Critical (the reason is on ErpPermissions.SalesOrdersPriceWrite). The row matters because the
    // set pin below would accept the name registered with the WRONG scope or flagged Critical.
    [InlineData(SalesPermissionManifestV1.OrdersPriceWrite, ErpPermissions.SalesOrdersPriceWrite)]
    // SALES-P2: the price/discount READ. Its own name because drafts.read already shows the row — without a
    // second name there is no way to show the line and withhold its price. Company-wide is not decoration
    // here: the module's disclosure check requires a grant that IsCompanyWide, so a site-scoped grant would
    // be accepted at grant time and then never disclose; RequiresCompanyWideScope below is what stops the
    // catalogue accepting what the code will not honour. Not Critical (the reason is on
    // ErpPermissions.SalesOrdersPriceRead).
    [InlineData(SalesPermissionManifestV1.OrdersPriceRead, ErpPermissions.SalesOrdersPriceRead)]
    // DEC-SAL-003: the delivery-date update. Its own name, given to the planning/shipping role; create, approve and the
    // price names do not confer it. Company-wide and not Critical (the reason is on
    // ErpPermissions.SalesOrdersDeliveryScheduleWrite).
    [InlineData(SalesPermissionManifestV1.OrdersDeliveryScheduleWrite, ErpPermissions.SalesOrdersDeliveryScheduleWrite)]
    // DEC-SAL-005: cancelling an approved order. Its own name, company-wide and not Critical (the reason is on
    // ErpPermissions.SalesOrdersCancel).
    [InlineData(SalesPermissionManifestV1.OrdersCancel, ErpPermissions.SalesOrdersCancel)]
    // No 30 / SAT-D12: force-closing an approved order. Its own name (the decision's literal, separate from the cancel
    // name), company-wide and not Critical (the reason is on ErpPermissions.SalesOrdersForceClose).
    [InlineData(SalesPermissionManifestV1.OrdersForceClose, ErpPermissions.SalesOrdersForceClose)]
    [InlineData(SalesPermissionManifestV1.OrdersLineClose, ErpPermissions.SalesOrdersLineClose)]
    // SAT-D32 / SAT-D168: the user-closure name, company-wide and not Critical, granted to no role.
    [InlineData(SalesPermissionManifestV1.OrdersClose, ErpPermissions.SalesOrdersClose)]
    // SAT-D30 / SAT-D168: approving an approval-band over-delivery. Its own name, company-wide and not Critical, granted to no
    // role (the reason is on ErpPermissions.SalesOrdersOverDeliveryApprove).
    [InlineData(SalesPermissionManifestV1.OrdersOverDeliveryApprove, ErpPermissions.SalesOrdersOverDeliveryApprove)]
    // API-04: the header-revision name, company-wide and not Critical, granted to no role.
    [InlineData(SalesPermissionManifestV1.OrdersHeaderWrite, ErpPermissions.SalesOrdersHeaderWrite)]
    // API-07 / SAT-D153..SAT-D162: requesting and deciding a single-shipment risk exception. Two separate names, company-wide,
    // not Critical and granted to no role (the reasons are on ErpPermissions.SalesOrdersRiskException*).
    [InlineData(SalesPermissionManifestV1.OrdersRiskExceptionRequest, ErpPermissions.SalesOrdersRiskExceptionRequest)]
    [InlineData(SalesPermissionManifestV1.OrdersRiskExceptionApprove, ErpPermissions.SalesOrdersRiskExceptionApprove)]
    // DEC-SAL-002: the quantity revision of an approved order. Its own name, company-wide and not Critical (the reason is
    // on ErpPermissions.SalesOrdersQuantityWrite).
    [InlineData(SalesPermissionManifestV1.OrdersQuantityWrite, ErpPermissions.SalesOrdersQuantityWrite)]
    // SAT-D2 / API-12: approving an over-limit discount. Its own name (price write, order approval and the floor approval do
    // not confer it), company-wide, not Critical and granted to no role (the reason is on
    // ErpPermissions.SalesOrdersDiscountExceptionApprove).
    [InlineData(SalesPermissionManifestV1.OrdersDiscountExceptionApprove, ErpPermissions.SalesOrdersDiscountExceptionApprove)]
    // SAT-D250 / SAT-D266 / SAT-D267: the margin disclosure name (Genel Müdür / Admin by a human grant). Its own name (the price
    // read does not confer it), company-wide, not Critical and granted to no role (the reason is on ErpPermissions.SalesOrdersMarginRead).
    [InlineData(SalesPermissionManifestV1.OrdersMarginRead, ErpPermissions.SalesOrdersMarginRead)]
    // SAT-D24 / SAT-D44: approving an expired quote's conversion. Its own name (the quote write and order names do not confer
    // it), company-wide, not Critical and granted to no role (the reason is on ErpPermissions.SalesQuotesExpiredConversionApprove).
    [InlineData(SalesPermissionManifestV1.QuotesExpiredConversionApprove, ErpPermissions.SalesQuotesExpiredConversionApprove)]
    // Q9 customer acceptance: registered company-wide, not Critical and not granted by this catalogue.
    [InlineData(SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord, ErpPermissions.SalesOrdersCustomerAcceptanceRecord)]
    // API-20 / API-21 (plan §3.2, S-01): the sales request's record, read and decide names. Each its own name, company-wide and
    // not Critical, registered without any grant (the reason is on ErpPermissions.SalesRequestsWrite).
    [InlineData(SalesPermissionManifestV1.RequestsWrite, ErpPermissions.SalesRequestsWrite)]
    [InlineData(SalesPermissionManifestV1.RequestsRead, ErpPermissions.SalesRequestsRead)]
    [InlineData(SalesPermissionManifestV1.RequestsApprove, ErpPermissions.SalesRequestsApprove)]
    // API-31 (plan §3.3, S-08): the invoice candidates' own read name, company-wide, not Critical, granted to no role.
    [InlineData(SalesPermissionManifestV1.InvoicesRead, ErpPermissions.SalesInvoicesRead)]
    // S5 API-32 (Fatura çekirdeği 1; SAT-D202): the invoice draft's own write name, company-wide, not Critical, granted to no role.
    [InlineData(SalesPermissionManifestV1.InvoicesWrite, ErpPermissions.SalesInvoicesWrite)]
    [InlineData(SalesPermissionManifestV1.InvoicesApprove, ErpPermissions.SalesInvoicesApprove)]
    // S5 API-35 (Fatura çekirdeği 3; SAT-D89/D106): the official match's own name, company-wide, not Critical, granted to no role.
    [InlineData(SalesPermissionManifestV1.InvoicesMatch, ErpPermissions.SalesInvoicesMatch)]
    // S5 API-36 (SAT-D208): the finalisation name; not Critical by SAT-D249 (replaces SAT-D235 (1)).
    [InlineData(SalesPermissionManifestV1.InvoicesFinalize, ErpPermissions.SalesInvoicesFinalize)]
    // S5 API-34 (SAT-D236/D244/D248): the invoice export's own name, company-wide, not Critical, granted to no role.
    [InlineData(SalesPermissionManifestV1.InvoicesExport, ErpPermissions.SalesInvoicesExport)]
    // API-22…24: the sales quote's record (create / revise / loss / conversion with the order create name) and read names.
    // Each its own name, company-wide and not Critical, registered without any grant (the reason is on ErpPermissions.SalesQuotesWrite).
    [InlineData(SalesPermissionManifestV1.QuotesWrite, ErpPermissions.SalesQuotesWrite)]
    [InlineData(SalesPermissionManifestV1.QuotesRead, ErpPermissions.SalesQuotesRead)]
    [InlineData(SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove, ErpPermissions.SalesContractsCommitmentIncreaseApprove)]
    public void The_owner_name_is_the_registered_central_name(string ownerName, string centralName)
    {
        Assert.Equal(ownerName, centralName);
        Assert.True(ErpPermissions.IsKnown(ownerName));
        Assert.Single(ErpPermissions.All, known => known == ownerName);
        Assert.True(ErpPermissions.RequiresCompanyWideScope(ownerName));
        Assert.False(ErpPermissions.IsCritical(ownerName));
    }

    [Fact]
    public void The_finalize_name_is_registered_company_wide_and_no_sales_name_is_critical_under_sat_d249()
    {
        // SAT-D249 (SINAN_KARARLARI_2026-11-09_SATIS_EK49.md, replaces SAT-D235 (1)): sales.invoices.finalize is NOT Critical; it
        // stays a normal, company-wide permission with no grant here. No Sales name is in the Critical class.
        Assert.Equal(SalesPermissionManifestV1.InvoicesFinalize, ErpPermissions.SalesInvoicesFinalize);
        Assert.True(ErpPermissions.IsKnown(SalesPermissionManifestV1.InvoicesFinalize));
        Assert.Single(ErpPermissions.All, known => known == SalesPermissionManifestV1.InvoicesFinalize);
        Assert.True(ErpPermissions.RequiresCompanyWideScope(SalesPermissionManifestV1.InvoicesFinalize));
        Assert.False(ErpPermissions.IsCritical(SalesPermissionManifestV1.InvoicesFinalize));
        Assert.DoesNotContain(SalesPermissionManifestV1.InvoicesFinalize, ErpPermissions.Critical);
        Assert.DoesNotContain(SalesPermissionManifestV1.Names, ErpPermissions.IsCritical);
    }

    [Fact]
    public void Every_owner_name_is_registered_and_nothing_else_under_sales()
    {
        Assert.Equal(SalesPermissionManifestV1.Names.Order(StringComparer.Ordinal),
            ErpPermissions.All.Where(name => name.StartsWith("sales.", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_Sales_authority_is_the_registry_revision_of_the_four_real_providers()
    {
        IShellCapabilityProvider[] providers =
        [
            new CounterpartyShellCapabilityProvider(), new OrganizationShellCapabilityProvider(),
            new ProductShellCapabilityProvider(), new SalesShellCapabilityProvider(),
        ];

        // The complete value is part of the failure so the accepted revision is never guessed from a
        // console-truncated Assert.Equal diagnostic.
        var actual = ShellCapabilityRegistry.ComputeCandidateRevision(providers);
        Assert.True(
            string.Equals(
                ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12AndPublishedSalesV15,
                actual,
                StringComparison.Ordinal),
            $"Sales normal-host authority drifted. Actual: {actual}");
    }

    [Fact]
    public void The_normal_host_with_Sales_gets_its_authority_and_the_published_screens_are_available()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IShellCapabilityProvider, CounterpartyShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, OrganizationShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, ProductShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, SalesShellCapabilityProvider>();

        var authority = C01E2eShellCapabilityActivation.Configure(services, new TestingEnvironment(),
            new ConfigurationBuilder().Build());

        Assert.Equal(ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12AndPublishedSalesV15, authority);
        using var container = services.BuildServiceProvider();
        var registry = new ShellCapabilityRegistry(container.GetServices<IShellCapabilityProvider>(),
            new ShellCapabilityAuthorityCatalog([authority]));
        var sales = registry.Registrations.Where(item => item.Owner == SalesShellCapabilityProvider.OwnerId).ToArray();
        // Three screens plus the SALES-A1 approve, SALES-P commercial-revision, AT-021 floor-exception approval,
        // DEC-SAL-003 delivery-schedule, DEC-SAL-005 cancel, DEC-SAL-002 quantity-revision, Q9 customer-acceptance and
        // No 30 force-close controls; Sales 1.8 (UI-20) adds the six S-01 request/quote screens and their three controls; Sales 1.9
        // (UI-60 / UI-61) the S-07 dispatch list and the S-08 invoice candidates; Sales 1.10 (SAT-D24 / SAT-D44) the expired-quote
        // approval control; Sales 1.11 (UI-80) the reports screen; Sales 1.12 (API-04) the header-revision control; Sales 1.13
        // (SAT-D32) the user-closure control.
        // (SAT-D30) the over-delivery approval control; Sales 1.17 (SAT-D17) the line-closure control; Sales 1.19 (UI-63) the
        // S-09 invoice list screen (on the invoice read alone since Sales 1.20, SAT-D238); Sales 1.22 (S-2 API-11) the source-plan
        // control; Sales 1.24 (API-07) the risk exception request and decision controls; Sales 1.25 (UI-70b) the three S-10 customer
        // return screens and the submit / approve / finalize controls of the return detail.
        // W8: external official cancellation is a distinct route on invoice finalization authority.
        // Sales 1.27 (API-33 / API-36): the four invoice controls of the S-09 list (write, approve, match, finalize).
        // Sales 1.38 (27-30 Nov): the twelve paired Work decision routes (request, quote conversion, order draft, price floor,
        // discount, over-delivery, risk, remainder, contract discount, customer return, invoice and subcontract invoice).
        // Sales 1.39 (AG-079 / AG-108 / AG-109): the S-11 contract screen, its three controls and the S-04 shipment request control.
        Assert.Equal(60, sales.Length);
        Assert.Equal(12, sales.Count(item => item.Declaration.CapabilityId.EndsWith(".work-decision", StringComparison.Ordinal)));
        Assert.Equal(SalesShellCapabilityProvider.CustomerReturnDetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.CustomerReturnApproveCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.SourcePlanWriteCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Null(Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.InvoiceListCapabilityId)
            .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.RequestDetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.RequestApproveCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.QuoteDetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.QuoteWriteCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.QuoteDetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.QuoteConvertCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.ForceCloseCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.QuantityWriteCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.CancelCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.ApproveCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.PriceWriteCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.PriceFloorExceptionApproveCapabilityId)
                .Declaration.ParentCapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId,
            Assert.Single(sales, item => item.Declaration.CapabilityId == SalesShellCapabilityProvider.CustomerAcceptanceRecordCapabilityId)
                .Declaration.ParentCapabilityId);
        // Published (S03-c, #328): available; each still opens only for an actor holding its Sales permission
        // in the context company (SalesShellCapabilitySqlServerRelationalAcceptanceTests).
        Assert.All(sales, item => Assert.True(item.Declaration.ImplementationAvailable));
    }

    [Fact]
    public void The_C01_envelope_removes_the_Sales_provider_too()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IShellCapabilityProvider, CounterpartyShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, SalesShellCapabilityProvider>();

        var authority = C01E2eShellCapabilityActivation.Configure(services, new TestingEnvironment(),
            new ConfigurationBuilder().AddInMemoryCollection(C01E2eShellCapabilityActivationTests.ExactEnvelope()).Build());

        Assert.Equal(ShellCapabilityRegistryAuthorities.C01DisposableListOnlyV1, authority);
        Assert.Equal(typeof(C01E2eShellCapabilityProvider),
            Assert.Single(services, item => item.ServiceType == typeof(IShellCapabilityProvider)).ImplementationType);
    }

    private sealed class TestingEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
