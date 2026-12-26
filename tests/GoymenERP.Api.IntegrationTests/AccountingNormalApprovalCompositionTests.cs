using System.Data;
using System.Reflection;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AccountingNormalApprovalCompositionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(AccountingCommandNames.ApprovePeriod)]
    [InlineData("accounting.period.reopening.approve.v1")]
    [InlineData(ApprovedAccountingSourceCatalogCommandNamesV1.Activate)]
    [InlineData(AccountingPostingAccountMappingCommandNamesV1.Activate)]
    [InlineData("accounting.source-voucher.approve.v1")]
    public async Task Real_module_approval_alias_preserves_caller_audit_added_during_its_fence_without_opening_SQL(string? periodCommand)
    {
        var company = Guid.Parse("ac490000-0000-4000-8000-000000000001");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DB_CONNECTION_STRING"] = "Server=unused.invalid;Database=unused;Connect Timeout=1;",
            // Same synthetic AddAuditModule fixture settings as the native Finance composition test.
            ["Audit:RefusedAttempts:Retention:Period"] = "P2Y",
            ["Audit:RefusedAttempts:Retention:PolicyRef"] = "policy-ref-1",
            ["Audit:RefusedAttempts:Retention:AutoDisposalEnabled"] = "false",
            ["Audit:RefusedAttempts:StandaloneWrite:Timeout"] = "00:00:02",
        }).Build();
        var services = new ServiceCollection();
        services.AddScoped<ICompanyContext>(_ =>
        {
            var context = new CompanyContext(); context.Set(company); return context;
        });
        services.AddScoped<ISettingsPrerequisiteProvider>(_ =>
            new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(company));
        services.AddScoped<ISettingsMoneyCandidateReader, UnusedMoneyCandidates>();
        services.AddScoped<IManufacturingAttributionLineageReaderV1, UnusedManufacturingLineage>();
        services.AddScoped<IAccountingFinalizedInvoiceLineSourceV1, UnusedInvoiceLineSource>();
        services.AddScoped<IAccountingInvoiceLineProductReferenceV1, UnusedInvoiceLineProducts>();
        services.AddScoped<ICurrentUser, AnonymousUser>();
        services.AddScoped<IErpAuthorityRevalidationService, DenyAuthority>();
        services.AddScoped<ICorrelationContext, CorrelationContext>();
        // AG-078/AG-080: the normal-journal rule resolver takes Finance's read services (the real host registers them);
        // a composition-only alias resolution must never call them.
        services.AddScoped(_ => UnusedFinance.Create<IManualReceiptService>());
        services.AddScoped(_ => UnusedFinance.Create<IExpensePaymentService>());
        services.AddScoped(_ => UnusedFinance.Create<ICashTransferService>());
        services.AddLogging(); // the real host has logging; the waiting-source-document log takes an ILogger.
        services.AddAuditModule(config);
        services.AddAccountingModule(config);
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var owner = provider.CreateScope();
        var scope = owner.ServiceProvider;
        var core = scope.GetRequiredService<AccountingStore>();
        var guarded = scope.GetRequiredService<IAccountingNormalJournalDraftStore>();
        Assert.NotSame(core, guarded);
        Assert.Same(guarded, scope.GetRequiredService<IAccountingNormalJournalDraftStore>());
        Assert.Same(core, scope.GetRequiredService<IAccountingCommandLog>());
        Assert.Same(core, scope.GetRequiredService<IAccountingPostingStore>());
        var periods = scope.GetRequiredService<IAccountingPeriodStore>();
        Assert.Same(core, periods);
        var api = scope.GetRequiredService<AccountingApiService>();
        Assert.Same(api, scope.GetRequiredService<IAccountingPeriodDecisionReadV1>());
        Assert.Same(scope.GetRequiredService<AccountingJournalReversalServiceV1>(), scope.GetRequiredService<IAccountingJournalReversalDecisionReadV1>());
        var catalog = scope.GetRequiredService<ApprovedAccountingSourceCatalogStoreV1>();
        Assert.Same(catalog, scope.GetRequiredService<IApprovedAccountingSourceCatalogStoreV1>());
        // AG-078 (S1): the normal-journal source catalogs are answered by the rule resolver (an approved package first, then
        // the active account mapping), one instance per scope; the package store stays its own registration.
        var resolver = scope.GetRequiredService<FinanceNormalJournalRuleResolverV1>();
        Assert.Same(resolver, scope.GetRequiredService<IApprovedNormalJournalSourceBindingCatalogV1>());
        Assert.Same(resolver, scope.GetRequiredService<IApprovedNormalJournalSourceKindCatalogV1>());
        Assert.NotSame((object)catalog, resolver);
        Assert.Same(scope.GetRequiredService<ApprovedAccountingSourceCatalogServiceV1>(), scope.GetRequiredService<IApprovedAccountingSourceCatalogDecisionReadV1>());
        var mappings = scope.GetRequiredService<AccountingPostingAccountMappingStoreV1>();
        Assert.Same(mappings, scope.GetRequiredService<IAccountingPostingAccountMappingStoreV1>());
        Assert.Same(scope.GetRequiredService<AccountingPostingAccountMappingServiceV1>(), scope.GetRequiredService<IAccountingPostingAccountMappingDecisionReadV1>());
        Assert.Same(scope.GetRequiredService<ManufacturingCostDifferenceServiceV1>(), scope.GetRequiredService<IManufacturingCostDifferenceDecisionReadV1>());
        Assert.Same(scope.GetRequiredService<InvoiceLineCogsCorrectionServiceV1>(), scope.GetRequiredService<IInvoiceLineCogsDecisionReadV1>());
        Assert.Same(scope.GetRequiredService<AccountingSourceVoucherServiceV1>(), scope.GetRequiredService<IAccountingSourceVoucherDecisionReadV1>());
        var collector = scope.GetRequiredService<AuditEventCollector>();
        Assert.Same(collector, scope.GetRequiredService<IAuditEventCollector>());
        var writer = scope.GetRequiredService<IAuditTransactionWriterV1>();
        Assert.False(writer.HasPendingDrafts);
        var draft = new AuditEventDraft(company, "SENTETIK.caller.v1", "Accounting.NormalJournalDraft", "SENTETIK-caller",
            "Caller", null, 1, AuditActorTypes.User, "SENTETIK-actor", NormalJournalPermissionNamesV1.DraftApprove,
            [], "{}", "{}", "SENTETIK caller draft", null, AuditAiInvolvement.None, null, "test", null, null,
            "SENTETIK-normal-composition", null, "SENTETIK-caller-key");
        var attempts = 0; var fences = 0;
        Task<AccountingApiResult<NormalJournalDraftViewV1>> Attempt(bool replayOnly)
        {
            attempts++;
            throw new InvalidOperationException("A refused clean-entry boundary must not invoke the native attempt.");
        }
        Task Fence(CancellationToken token)
        {
            fences++; collector.Enqueue(draft); return Task.CompletedTask;
        }
        if (periodCommand == ApprovedAccountingSourceCatalogCommandNamesV1.Activate)
        {
            var result = await catalog.RunActivationAsync(_ =>
            {
                attempts++;
                throw new InvalidOperationException("A refused catalog boundary must preserve the caller draft.");
            }, Fence);
            Assert.Equal(AccountingApiStatus.Unavailable, result.Status); Assert.Null(result.Resource); Assert.False(result.IsReplay);
        }
        else if (periodCommand == AccountingPostingAccountMappingCommandNamesV1.Activate)
        {
            var result = await mappings.RunActivationAsync(_ =>
            {
                attempts++;
                throw new InvalidOperationException("A refused mapping boundary must preserve the caller draft.");
            }, Fence);
            Assert.Equal(AccountingApiStatus.Unavailable, result.Status); Assert.Null(result.Resource); Assert.False(result.IsReplay);
        }
        else if (periodCommand == "accounting.source-voucher.approve.v1")
        {
            var vouchers = scope.GetRequiredService<IAccountingSourceVoucherStoreV1>();
            Assert.IsType<AccountingSourceVoucherStoreV1>(vouchers);
            Assert.Same(vouchers, scope.GetRequiredService<IAccountingSourceVoucherStoreV1>());
            var result = await vouchers.RunApprovalAsync(_ =>
            {
                attempts++;
                throw new InvalidOperationException("A refused voucher boundary must preserve the caller draft.");
            }, Fence);
            Assert.Equal(AccountingApiStatus.Unavailable, result.Status); Assert.Null(result.Resource); Assert.False(result.IsReplay);
        }
        else
        {
            var result = periodCommand is null
                ? await guarded.RunNormalApprovalAsync(Attempt, Fence)
                : await periods.RunPeriodApprovalAsync(periodCommand, Attempt, Fence);
            Assert.Equal(AccountingApiStatus.Unavailable, result.Status); Assert.Null(result.Resource); Assert.False(result.IsReplay);
        }
        Assert.Equal(1, fences); Assert.Equal(0, attempts);
        // Only this exact caller draft was enqueued. The real writer still sees it after the refusal;
        // an owner DiscardPending/WritePending cleanup would have emptied this same collector.
        Assert.True(writer.HasPendingDrafts);
        var db = scope.GetRequiredService<AccountingDbContext>();
        Assert.False(db.ChangeTracker.HasChanges()); Assert.Null(db.Database.CurrentTransaction);
        Assert.Equal(ConnectionState.Closed, db.Database.GetDbConnection().State);
        Assert.Equal(ConnectionState.Closed, scope.GetRequiredService<AuditDbContext>().Database.GetDbConnection().State);
        using var other = provider.CreateScope();
        Assert.NotSame(collector, other.ServiceProvider.GetRequiredService<AuditEventCollector>());
        Assert.NotSame(writer, other.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>());
        Assert.False(other.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>().HasPendingDrafts);
        Assert.True(writer.HasPendingDrafts);
        // Explicit caller teardown, after preservation assertions; never command-owned cleanup.
        writer.DiscardPending(); Assert.False(writer.HasPendingDrafts);
    }

    private sealed class UnusedInvoiceLineSource : IAccountingFinalizedInvoiceLineSourceV1
    {
        public Task<FinalizedInvoiceCogsSelectionReadV1> FindAsync(Guid companyId, string officialInvoiceNumber,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("A composition-only alias resolution must not search invoice lines.");

        public Task<FinalizedInvoiceLineSourceReadV1> GetAsync(Guid companyId, Guid invoiceId, Guid invoiceLineId,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("A composition-only alias resolution must not read invoice lines.");
    }

    private sealed class UnusedInvoiceLineProducts : IAccountingInvoiceLineProductReferenceV1
    {
        public Task<InvoiceLineCogsProductReferenceV1> GetAsync(Guid companyId, Guid productId,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("A composition-only alias resolution must not read product references.");
    }

    private sealed class UnusedManufacturingLineage : IManufacturingAttributionLineageReaderV1
    {
        public Task<ManufacturingAttributionLineageV1> ReadAsync(ManufacturingCostDifferenceEventV1 source,
            Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("A composition-only alias resolution must not read manufacturing lineage.");
    }

    private sealed class UnusedMoneyCandidates : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("A composition-only alias resolution must not read currency candidates.");
    }

    public class UnusedFinance : DispatchProxy
    {
        public static T Create<T>() where T : class => DispatchProxy.Create<T, UnusedFinance>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new InvalidOperationException(
                $"A composition-only alias resolution must not call Finance ({targetMethod?.DeclaringType?.Name}.{targetMethod?.Name}).");
    }

    private sealed class AnonymousUser : ICurrentUser
    {
        public bool IsAuthenticated => false;
        public string? UserId => null;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>();
        public bool CanAccessCompany(Guid companyId) => false;
    }

    private sealed class DenyAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(PermissionScope.Denied);
    }
}
