using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Counterparty.Infrastructure.Shell;
using GoymenERP.Modules.Finance.Infrastructure.Shell;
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
/// FIN-UI-1a (#325), central: the normal host registers Finance's provider beside Counterparty,
/// Organization, Product and Sales, and accepts exactly that set's reviewed revision. FIN-UI-1c: the six
/// Finance declarations are published (availability only), and the disposable fin-staged profile is retired.
/// </summary>
public sealed class FinanceShellRegistrationTests
{
    [Fact]
    public void The_Finance_authority_is_the_registry_revision_of_the_five_real_providers()
    {
        IShellCapabilityProvider[] providers =
        [
            new CounterpartyShellCapabilityProvider(), new OrganizationShellCapabilityProvider(),
            new ProductShellCapabilityProvider(), new SalesShellCapabilityProvider(),
            new FinanceShellCapabilityProvider(),
        ];

        var actual = ShellCapabilityRegistry.ComputeCandidateRevision(providers);
        Assert.True(
            string.Equals(ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15AndPublishedFinanceV15, actual,
                StringComparison.Ordinal),
            $"Finance normal-host authority drifted. Actual: {actual}");
    }

    [Fact]
    public void The_normal_host_with_Finance_gets_its_authority_and_serves_the_published_screens()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IShellCapabilityProvider, CounterpartyShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, OrganizationShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, ProductShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, SalesShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, FinanceShellCapabilityProvider>();

        var authority = C01E2eShellCapabilityActivation.Configure(services, new TestingEnvironment(),
            new ConfigurationBuilder().Build());

        Assert.Equal(ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15AndPublishedFinanceV15,
            authority);
        using var container = services.BuildServiceProvider();
        var registry = new ShellCapabilityRegistry(container.GetServices<IShellCapabilityProvider>(),
            new ShellCapabilityAuthorityCatalog([authority]));
        var finance = registry.Registrations
            .Where(item => item.Owner == FinanceShellCapabilityProvider.OwnerId)
            .ToArray();
        // Fifteen routes plus six controls, later grown; API-23 (Finance 1.8) adds the two payment reversal controls; FNS-D25 (Finance 1.9) the expense-payment
        // workspace and its three controls; F-018 L1 (Finance 1.10) the credit-limit route and its two controls;
        // FNS-D24 (Finance 1.11) the cash-transfer workspace and its commit control; F-018 L2 (Finance 1.12) the collateral
        // route and its record control; FIN-S9 (Finance 1.13) the opening-balance route and its propose/approve controls; WP12 (Finance 1.18) the bank-statement route and its import/match controls. A declaration still grants nothing: each route or control service measures its own
        // Finance permission afresh.
        // All current Finance declarations, including the independently staged bank purpose; E-18 (Finance 1.35) adds
        // the cash account master route and its three proposal controls; H-2 (Finance 1.36) the treasury desk route; E-35
        // (Finance 1.37) the cash receipt Onaylarım purpose; FNS-D208 (Finance 1.38) the recorded expense payment purpose;
        // FNS-D208 (Finance 1.39) the virman Onaylarım purpose; İP-15 (Finance 1.40) the two expense claim routes;
        // İP-15 3a-2 (Finance 1.41) the expense claim Onaylarım purpose; İP-15 3b-2 (Finance 1.42) the work advance page's
        // three routes; DBS-2 (Finance 1.43) the DBS workspace route and its propose/approve controls; KK-2 (Finance 1.44)
        // the company card workspace route and its propose/approve/record controls.
        Assert.Equal(94, finance.Length);
        Assert.All(finance, item => Assert.Equal(
            !FinanceShellCapabilityRegistryTests.TrainStagedCapabilities.Contains(item.Declaration.CapabilityId),
            item.Declaration.ImplementationAvailable));
        // Sales 1.20: thirteen routes (three draft, three request, three quote, S-07, S-08, S-09, UI-80 reports) plus detail controls; Sales 1.25 adds the three S-10 return routes and their three controls. Pin identities, parents and authorities here instead of
        // accepting a blind declaration count: another control, parent or permission must receive its own review.
        var sales = registry.Registrations
            .Where(item => item.Owner == SalesShellCapabilityProvider.OwnerId)
            .Select(item => (
                item.Declaration.CapabilityId,
                item.Declaration.ParentCapabilityId,
                Permissions: string.Join("+", item.Declaration.RequiredPermissions)))
            .ToArray();
        Assert.Equal(
            [
                // Sales 1.25 (UI-70b; SAT-D290): the S-10 customer return screens and the controls of the return detail.
                (SalesShellCapabilityProvider.ContractDiscountWorkDecisionCapabilityId, null, SalesPermissionManifestV1.ContractsDiscountApprove),
                // Sales 1.39 (AG-079 / AG-108): the S-11 contract screen on the contract read and its three controls.
                (SalesShellCapabilityProvider.ContractIncreaseApproveCapabilityId, SalesShellCapabilityProvider.ContractListCapabilityId,
                    $"{SalesPermissionManifestV1.ContractsRead}+{SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove}"),
                (SalesShellCapabilityProvider.ContractCreateCapabilityId, SalesShellCapabilityProvider.ContractListCapabilityId,
                    $"{SalesPermissionManifestV1.ContractsRead}+{SalesPermissionManifestV1.ContractsWrite}"),
                (SalesShellCapabilityProvider.ContractDiscountApproveCapabilityId, SalesShellCapabilityProvider.ContractListCapabilityId,
                    $"{SalesPermissionManifestV1.ContractsRead}+{SalesPermissionManifestV1.ContractsDiscountApprove}"),
                (SalesShellCapabilityProvider.ContractListCapabilityId, null, SalesPermissionManifestV1.ContractsRead),
                (SalesShellCapabilityProvider.CustomerReturnWorkDecisionCapabilityId, null, $"{SalesPermissionManifestV1.ReturnsApprove}+{SalesPermissionManifestV1.OrdersPriceRead}"),
                (SalesShellCapabilityProvider.CustomerReturnApproveCapabilityId, SalesShellCapabilityProvider.CustomerReturnDetailCapabilityId,
                    $"{SalesPermissionManifestV1.ReturnsRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.ReturnsApprove}"),
                (SalesShellCapabilityProvider.CustomerReturnCreateCapabilityId, (string?)null, $"{SalesPermissionManifestV1.ReturnsWrite}+{SalesPermissionManifestV1.OrdersPriceRead}"),
                (SalesShellCapabilityProvider.CustomerReturnDetailCapabilityId, null, $"{SalesPermissionManifestV1.ReturnsRead}+{SalesPermissionManifestV1.OrdersPriceRead}"),
                (SalesShellCapabilityProvider.CustomerReturnFinalizeCapabilityId, SalesShellCapabilityProvider.CustomerReturnDetailCapabilityId,
                    $"{SalesPermissionManifestV1.ReturnsRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.ReturnsFinalize}"),
                (SalesShellCapabilityProvider.CustomerReturnListCapabilityId, null, $"{SalesPermissionManifestV1.ReturnsRead}+{SalesPermissionManifestV1.OrdersPriceRead}"),
                (SalesShellCapabilityProvider.CustomerReturnSubmitCapabilityId, SalesShellCapabilityProvider.CustomerReturnDetailCapabilityId,
                    $"{SalesPermissionManifestV1.ReturnsRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.ReturnsWrite}"),
                (SalesShellCapabilityProvider.DiscountWorkDecisionCapabilityId, null, SalesPermissionManifestV1.OrdersDiscountExceptionApprove),
                (SalesShellCapabilityProvider.DispatchListCapabilityId, null, SalesPermissionManifestV1.DraftsRead),
                (SalesShellCapabilityProvider.CreateCapabilityId, null, SalesPermissionManifestV1.DraftsCreate),
                (SalesShellCapabilityProvider.DetailCapabilityId, null, SalesPermissionManifestV1.DraftsRead),
                (SalesShellCapabilityProvider.ListCapabilityId, null, SalesPermissionManifestV1.DraftsRead),
                (SalesShellCapabilityProvider.InvoiceCandidateListCapabilityId, null, SalesPermissionManifestV1.InvoicesRead),
                // Sales 1.27 (API-33 / API-36): the four invoice controls of the S-09 list (invoice read + price read + own name).
                (SalesShellCapabilityProvider.InvoiceWorkDecisionCapabilityId, null, $"{SalesPermissionManifestV1.InvoicesApprove}+{SalesPermissionManifestV1.OrdersPriceRead}"),
                (SalesShellCapabilityProvider.InvoiceApproveCapabilityId, SalesShellCapabilityProvider.InvoiceListCapabilityId,
                    $"{SalesPermissionManifestV1.InvoicesRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.InvoicesApprove}"),
                (SalesShellCapabilityProvider.InvoiceFinalizeCapabilityId, SalesShellCapabilityProvider.InvoiceListCapabilityId,
                    $"{SalesPermissionManifestV1.InvoicesRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.InvoicesFinalize}"),
                // Sales 1.19 (UI-63); 1.20 (SAT-D238): the S-09 invoice list on the invoice read alone; its list read withholds the amounts.
                (SalesShellCapabilityProvider.InvoiceListCapabilityId, null, SalesPermissionManifestV1.InvoicesRead),
                (SalesShellCapabilityProvider.InvoiceMatchCapabilityId, SalesShellCapabilityProvider.InvoiceListCapabilityId,
                    $"{SalesPermissionManifestV1.InvoicesRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.InvoicesMatch}"),
                (SalesShellCapabilityProvider.OfficialCancellationCapabilityId, null, SalesPermissionManifestV1.InvoicesFinalize),
                (SalesShellCapabilityProvider.InvoiceWriteCapabilityId, SalesShellCapabilityProvider.InvoiceListCapabilityId,
                    $"{SalesPermissionManifestV1.InvoicesRead}+{SalesPermissionManifestV1.OrdersPriceRead}+{SalesPermissionManifestV1.InvoicesWrite}"),
                (SalesShellCapabilityProvider.OrderWorkDecisionCapabilityId, null, SalesPermissionManifestV1.OrdersApprove),
                (SalesShellCapabilityProvider.ApproveCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersApprove}"),
                (SalesShellCapabilityProvider.CancelCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersCancel}"),
                // SAT-D32: the user-closure control of the detail.
                (SalesShellCapabilityProvider.CloseCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersClose}"),
                (SalesShellCapabilityProvider.CustomerAcceptanceRecordCapabilityId,
                    SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord}"),
                (SalesShellCapabilityProvider.DeliveryScheduleWriteCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersDeliveryScheduleWrite}"),
                // No 30 / SAT-D12: the force-close control of the detail.
                (SalesShellCapabilityProvider.ForceCloseCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersForceClose}"),
                // API-04: the header-revision control of the detail.
                (SalesShellCapabilityProvider.HeaderWriteCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersHeaderWrite}"),
                // SAT-D17 / SAT-D168: the line-closure control of the detail.
                (SalesShellCapabilityProvider.LineCloseCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersLineClose}"),
                // SAT-D30: the over-delivery approval control of the detail.
                (SalesShellCapabilityProvider.OverDeliveryApproveCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersOverDeliveryApprove}"),
                (SalesShellCapabilityProvider.PriceFloorExceptionApproveCapabilityId,
                    SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove}"),
                (SalesShellCapabilityProvider.PriceWriteCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersPriceWrite}"),
                (SalesShellCapabilityProvider.QuantityWriteCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersQuantityWrite}"),
                // Sales 1.24 (API-07): the risk exception decision and request controls of the detail.
                (SalesShellCapabilityProvider.RiskExceptionApproveCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersRiskExceptionApprove}"),
                (SalesShellCapabilityProvider.RiskExceptionRequestCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersRiskExceptionRequest}"),
                // Sales 1.39 (AG-109): the shipment request control of the detail on the order read alone.
                (SalesShellCapabilityProvider.ShipmentRequestsCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId, SalesPermissionManifestV1.DraftsRead),
                // Sales 1.22 (S-2 API-11): the source-plan control of the detail.
                (SalesShellCapabilityProvider.SourcePlanWriteCapabilityId, SalesShellCapabilityProvider.DetailCapabilityId,
                    $"{SalesPermissionManifestV1.DraftsRead}+{SalesPermissionManifestV1.OrdersSourcePlanWrite}"),
                // Sales 1.8 (UI-20): the S-01 quote and request screens with their controls.
                (SalesShellCapabilityProvider.OverDeliveryRequestWorkDecisionCapabilityId, null, SalesPermissionManifestV1.OrdersOverDeliveryApprove),
                (SalesShellCapabilityProvider.PriceFloorWorkDecisionCapabilityId, null, SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove),
                (SalesShellCapabilityProvider.QuoteConversionWorkDecisionCapabilityId, null, SalesPermissionManifestV1.QuotesExpiredConversionApprove),
                (SalesShellCapabilityProvider.QuoteConvertCapabilityId, SalesShellCapabilityProvider.QuoteDetailCapabilityId,
                    $"{SalesPermissionManifestV1.QuotesRead}+{SalesPermissionManifestV1.QuotesWrite}+{SalesPermissionManifestV1.DraftsCreate}"),
                (SalesShellCapabilityProvider.QuoteCreateCapabilityId, null, SalesPermissionManifestV1.QuotesWrite),
                (SalesShellCapabilityProvider.QuoteDetailCapabilityId, null, SalesPermissionManifestV1.QuotesRead),
                // Sales 1.9 (SAT-D24 / SAT-D44): the expired-quote approval control (read + its own name).
                (SalesShellCapabilityProvider.QuoteExpiredConversionApproveCapabilityId, SalesShellCapabilityProvider.QuoteDetailCapabilityId,
                    $"{SalesPermissionManifestV1.QuotesRead}+{SalesPermissionManifestV1.QuotesExpiredConversionApprove}"),
                (SalesShellCapabilityProvider.QuoteListCapabilityId, null, SalesPermissionManifestV1.QuotesRead),
                (SalesShellCapabilityProvider.QuoteWriteCapabilityId, SalesShellCapabilityProvider.QuoteDetailCapabilityId,
                    $"{SalesPermissionManifestV1.QuotesRead}+{SalesPermissionManifestV1.QuotesWrite}"),
                // Sales 1.11 (UI-80): the reports screen on its own read name.
                (SalesShellCapabilityProvider.RemainderChangeWorkDecisionCapabilityId, null, SalesPermissionManifestV1.OrdersApprove),
                (SalesShellCapabilityProvider.ReportsCapabilityId, null, SalesPermissionManifestV1.ReportsRead),
                (SalesShellCapabilityProvider.RequestWorkDecisionCapabilityId, null, SalesPermissionManifestV1.RequestsApprove),
                (SalesShellCapabilityProvider.RequestApproveCapabilityId, SalesShellCapabilityProvider.RequestDetailCapabilityId,
                    $"{SalesPermissionManifestV1.RequestsRead}+{SalesPermissionManifestV1.RequestsApprove}"),
                (SalesShellCapabilityProvider.RequestCreateCapabilityId, null, SalesPermissionManifestV1.RequestsWrite),
                (SalesShellCapabilityProvider.RequestDetailCapabilityId, null, SalesPermissionManifestV1.RequestsRead),
                (SalesShellCapabilityProvider.RequestListCapabilityId, null, SalesPermissionManifestV1.RequestsRead),
                (SalesShellCapabilityProvider.RiskExceptionWorkDecisionCapabilityId, null, SalesPermissionManifestV1.OrdersRiskExceptionApprove),
                (SalesShellCapabilityProvider.SubcontractInvoiceWorkDecisionCapabilityId, null, $"{SalesPermissionManifestV1.InvoicesApprove}+{SalesPermissionManifestV1.OrdersPriceRead}"),
            ],
            sales);
    }

    [Fact]
    public void Finance_without_Sales_is_not_a_reviewed_set_and_keeps_the_Counterparty_only_authority()
    {
        // Every optional provider set the host may serve has its own reviewed row; an unreviewed set keeps the
        // Counterparty-only authority, which the registry then refuses for the providers it holds.
        var services = new ServiceCollection();
        services.AddSingleton<IShellCapabilityProvider, CounterpartyShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, OrganizationShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, ProductShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, FinanceShellCapabilityProvider>();

        var authority = C01E2eShellCapabilityActivation.Configure(services, new TestingEnvironment(),
            new ConfigurationBuilder().Build());

        Assert.Equal(ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetail, authority);
        using var container = services.BuildServiceProvider();
        Assert.Throws<InvalidOperationException>(() => new ShellCapabilityRegistry(
            container.GetServices<IShellCapabilityProvider>(), new ShellCapabilityAuthorityCatalog([authority])));
    }

    [Fact]
    public void The_C01_envelope_removes_the_Finance_provider_too()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IShellCapabilityProvider, CounterpartyShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, SalesShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, FinanceShellCapabilityProvider>();

        var authority = C01E2eShellCapabilityActivation.Configure(services, new TestingEnvironment(),
            new ConfigurationBuilder().AddInMemoryCollection(C01E2eShellCapabilityActivationTests.ExactEnvelope()).Build());

        Assert.Equal(ShellCapabilityRegistryAuthorities.C01DisposableListOnlyV1, authority);
        Assert.Equal(typeof(C01E2eShellCapabilityProvider),
            Assert.Single(services, item => item.ServiceType == typeof(IShellCapabilityProvider)).ImplementationType);
    }

    // FIN-UI-1c: the disposable fin-staged profile ("finance-bank-accounts-and-drafts", #332) is retired. Its
    // value is no profile any more: inside the C-01 envelope it fails closed at startup, as any unknown one.
    [Fact]
    public void The_retired_fin_staged_profile_value_fails_closed()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IShellCapabilityProvider, CounterpartyShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, FinanceShellCapabilityProvider>();
        var envelope = new Dictionary<string, string?>(C01E2eShellCapabilityActivationTests.ExactEnvelope())
        {
            [C01E2eShellCapabilityActivation.ProfileConfigurationKey] = "finance-bank-accounts-and-drafts",
        };

        Assert.Throws<InvalidOperationException>(() => C01E2eShellCapabilityActivation.Configure(services,
            new TestingEnvironment(), new ConfigurationBuilder().AddInMemoryCollection(envelope).Build()));
    }

    private sealed class TestingEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
