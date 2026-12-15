using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Shell;
using GoymenERP.Modules.Counterparty.Infrastructure.Shell;
using GoymenERP.Modules.Finance.Infrastructure.Shell;
using GoymenERP.Modules.Logistics.Infrastructure.Shell;
using GoymenERP.Modules.Manufacturing.Infrastructure.Shell;
using GoymenERP.Modules.Organization.Infrastructure.Shell;
using GoymenERP.Modules.Product.Infrastructure.Shell;
using GoymenERP.Modules.Purchasing.Infrastructure.Shell;
using GoymenERP.Modules.Sales.Infrastructure.Shell;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ACC-V0c: the Accounting shell provider joins the host set with its own reviewed normal-host authority,
/// publishing six of its seven declarations and leaving the journal detail staged. The disposable
/// acc-staged profile that carried these screens before the flip is retired, and the test below pins
/// what its value means now: nothing, failing closed. The permission names themselves were registered
/// with ACC-V0a and are pinned by <c>AccountingPermissionRegistrationTests</c>.
/// </summary>
public sealed class AccountingShellRegistrationTests
{
    [Fact]
    public void The_Accounting_authority_is_the_registry_revision_of_the_nine_real_providers()
    {
        IShellCapabilityProvider[] providers =
        [
            new CounterpartyShellCapabilityProvider(), new OrganizationShellCapabilityProvider(),
            new ProductShellCapabilityProvider(), new SalesShellCapabilityProvider(),
            new FinanceShellCapabilityProvider(), new ManufacturingShellCapabilityProvider(),
            new LogisticsShellCapabilityProvider(), new PurchasingShellCapabilityProvider(),
            new AccountingShellCapabilityProvider(),
        ];

        var actual = ShellCapabilityRegistry.ComputeCandidateRevision(providers);
        Assert.True(
            string.Equals(ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV21PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14AndPublishedAccountingV13, actual,
                StringComparison.Ordinal),
            $"Accounting normal-host authority drifted. Actual: {actual}");
    }

    [Fact]
    public void The_normal_host_with_Accounting_gets_its_authority_and_the_staged_screens_grant_nothing()
    {
        var services = NormalHost();

        var authority = C01E2eShellCapabilityActivation.Configure(services, new TestingEnvironment(),
            new ConfigurationBuilder().Build());

        Assert.Equal(ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV21PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14AndPublishedAccountingV13,
            authority);
        using var container = services.BuildServiceProvider();
        var registry = new ShellCapabilityRegistry(container.GetServices<IShellCapabilityProvider>(),
            new ShellCapabilityAuthorityCatalog([authority]));
        var accounting = registry.Registrations
            .Where(item => item.Owner == AccountingShellCapabilityProvider.OwnerId)
            .ToArray();
        // The twelve native WP8 purpose routes are published alongside the original owner routes;
        // classification is declared but remains staged under its own narrow, ungranted permission.
        Assert.Equal(43, accounting.Length);
        // IP-27 (Accounting 1.24) adds the ten stock cost routes to the published set.
        // Keep the exact published set: registration is not a grant, and staged declarations
        // must not become available merely because a new native purpose route was added.
        string[] published =
        [
            "accounting.approved-source-catalog.work-decision",
            "accounting.inventory-cost-cancellation.work-decision",
            "accounting.invoice-line-cogs-correction.work-decision",
            "accounting.invoice-line-cogs.approve",
            "accounting.invoice-line-cogs.prepare",
            "accounting.invoiced-shipment-cost.work-decision",
            "accounting.invoiced-shipment-costs.approve",
            "accounting.invoiced-shipment-costs.prepare",
            "accounting.invoiced-shipment-costs.reverse",
            "accounting.invoiced-shipment-costs.reverse-approve",
            "accounting.journal-reversal.work-decision",
            "accounting.journals.detail",
            "accounting.journals.list",
            "accounting.manufacturing-cost-difference.work-decision",
            "accounting.manufacturing-cost-differences.approve",
            "accounting.manufacturing-cost-differences.prepare",
            "accounting.normal-journal-draft.work-decision",
            "accounting.normal-journal-drafts.approve",
            "accounting.normal-journal-drafts.create",
            "accounting.normal-journal-drafts.detail",
            "accounting.period-opening.work-decision",
            "accounting.period-reopening.work-decision",
            "accounting.periods.approve",
            "accounting.periods.close",
            "accounting.periods.list",
            "accounting.periods.propose",
            "accounting.periods.reopen",
            "accounting.posting-mapping.work-decision",
            "accounting.posting-queues",
            "accounting.purchase-cost-difference.work-decision",
            "accounting.purchase-cost-differences.approve",
            "accounting.purchase-cost-differences.prepare",
            "accounting.source-voucher.work-decision",
            "accounting.trial-balance",
        ];
        // IP-27 (Accounting 1.25): the remaining nine declarations are published too; nothing stays staged.
        string[] ip27Setup =
        [
            "accounting.account-plan", "accounting.fiscal-classifications.manage", "accounting.journal-reversals.approve",
            "accounting.journal-reversals.propose", "accounting.posting-mappings.activate", "accounting.posting-mappings.prepare",
            "accounting.posting-mappings.read", "accounting.source-vouchers.approve", "accounting.source-vouchers.list",
        ];
        Assert.Equal(published.Concat(ip27Setup).Order(StringComparer.Ordinal).ToArray(),
            accounting.Where(item => item.Declaration.ImplementationAvailable)
                .Select(item => item.Declaration.CapabilityId).Order(StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain(accounting, item => !item.Declaration.ImplementationAvailable);
        // ACC-REV-UI phase 1: M-04-DETAIL and M-06 are published because acc01 now walks them (ACC01-09: the
        // seed's posted journal opened from M-04, closed and reopened; M-06 totals against its lines). The
        // reversal propose control and approval route are published by IP-27 (1.25) with the owner read GET.
        var journalDetail = Assert.Single(accounting,
            item => item.Declaration.CapabilityId == AccountingShellCapabilityProvider.JournalDetailCapabilityId);
        Assert.True(journalDetail.Declaration.ImplementationAvailable);
        var trialBalance = Assert.Single(accounting,
            item => item.Declaration.CapabilityId == AccountingShellCapabilityProvider.TrialBalanceCapabilityId);
        Assert.True(trialBalance.Declaration.ImplementationAvailable);
        Assert.True(Assert.Single(accounting, item => item.Declaration.CapabilityId
            == AccountingShellCapabilityProvider.JournalReversalProposeCapabilityId).Declaration.ImplementationAvailable);
        Assert.True(Assert.Single(accounting, item => item.Declaration.CapabilityId
            == AccountingShellCapabilityProvider.JournalReversalApproveCapabilityId).Declaration.ImplementationAvailable);
        // FIN-S16: M-05 is published by IP-27 (1.25); its read name is registered, not granted.
        Assert.True(Assert.Single(accounting, item => item.Declaration.CapabilityId
            == AccountingShellCapabilityProvider.AccountPlanCapabilityId).Declaration.ImplementationAvailable);
        var classification = Assert.Single(accounting, item => item.Declaration.CapabilityId
            == AccountingShellCapabilityProvider.FiscalClassificationManageCapabilityId).Declaration;
        Assert.True(classification.ImplementationAvailable);
        Assert.Null(classification.ParentCapabilityId);
        Assert.Equal([AccountingFiscalClassificationPermissionNamesV1.Manage], classification.RequiredPermissions);
        Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, classification.ContextRequirement);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, classification.ScopeRequirement);
        string[] expected =
        [
            "accounting.account-plan",
            "accounting.approved-source-catalog.work-decision",
            "accounting.fiscal-classifications.manage",
            "accounting.inventory-cost-cancellation.work-decision",
            "accounting.invoice-line-cogs-correction.work-decision",
            "accounting.invoice-line-cogs.approve",
            "accounting.invoice-line-cogs.prepare",
            "accounting.invoiced-shipment-cost.work-decision",
            "accounting.invoiced-shipment-costs.approve",
            "accounting.invoiced-shipment-costs.prepare",
            "accounting.invoiced-shipment-costs.reverse",
            "accounting.invoiced-shipment-costs.reverse-approve",
            "accounting.journal-reversal.work-decision",
            "accounting.journal-reversals.approve",
            "accounting.journal-reversals.propose",
            "accounting.journals.detail",
            "accounting.journals.list",
            "accounting.manufacturing-cost-difference.work-decision",
            "accounting.manufacturing-cost-differences.approve",
            "accounting.manufacturing-cost-differences.prepare",
            "accounting.normal-journal-draft.work-decision",
            "accounting.normal-journal-drafts.approve",
            "accounting.normal-journal-drafts.create",
            "accounting.normal-journal-drafts.detail",
            "accounting.period-opening.work-decision",
            "accounting.period-reopening.work-decision",
            "accounting.periods.approve",
            "accounting.periods.close",
            "accounting.periods.list",
            "accounting.periods.propose",
            "accounting.periods.reopen",
            "accounting.posting-mapping.work-decision",
            "accounting.posting-mappings.activate",
            "accounting.posting-mappings.prepare",
            "accounting.posting-mappings.read",
            "accounting.posting-queues",
            "accounting.purchase-cost-difference.work-decision",
            "accounting.purchase-cost-differences.approve",
            "accounting.purchase-cost-differences.prepare",
            "accounting.source-voucher.work-decision",
            "accounting.source-vouchers.approve",
            "accounting.source-vouchers.list",
            "accounting.trial-balance",
        ];
        Assert.Equal(expected,
            accounting.Select(item => item.Declaration.CapabilityId).Order(StringComparer.Ordinal).ToArray());
    }

    // ACC-V0c: the disposable acc-staged profile ("accounting-periods-and-journals", ACC-V0b) is retired.
    // Its value is no profile any more: inside the C-01 envelope it fails closed at startup, as any unknown
    // one. The string is kept HERE rather than deleted with the case arm, so that the day someone puts it
    // back the failure names it; a retirement that leaves no test leaves no way to notice the return.
    [Fact]
    public void The_retired_acc_staged_profile_value_fails_closed()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IShellCapabilityProvider, CounterpartyShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, AccountingShellCapabilityProvider>();
        var envelope = new Dictionary<string, string?>(C01E2eShellCapabilityActivationTests.ExactEnvelope())
        {
            [C01E2eShellCapabilityActivation.ProfileConfigurationKey] = "accounting-periods-and-journals",
        };

        var error = Assert.Throws<InvalidOperationException>(() => C01E2eShellCapabilityActivation.Configure(services,
            new TestingEnvironment(), new ConfigurationBuilder().AddInMemoryCollection(envelope).Build()));

        // The TYPE alone would not have proved the refusal: this minimal two-provider collection can
        // raise InvalidOperationException for reasons of its own, so "it threw" and "it refused the
        // profile" are different claims. Assert the default arm's own message.
        Assert.Contains("profili tanınmıyor", error.Message, StringComparison.Ordinal);
    }

    private static ServiceCollection NormalHost()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IShellCapabilityProvider, CounterpartyShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, OrganizationShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, ProductShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, SalesShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, FinanceShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, ManufacturingShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, LogisticsShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, PurchasingShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, AccountingShellCapabilityProvider>();
        return services;
    }

    private sealed class TestingEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
