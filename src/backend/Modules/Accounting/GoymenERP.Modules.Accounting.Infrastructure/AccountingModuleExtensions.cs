using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Ai;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>
/// Accounting's module registration. The API host does not call it yet: host wiring, permissions
/// and HTTP are a later slice, and the central writer's reviewed-inventory registration of this
/// DbContext and initializer comes with it. The audit interceptor is the host's to add through
/// <paramref name="configureDbContext"/>, as for every module.
/// </summary>
public static class AccountingModuleExtensions
{
    public static IServiceCollection AddAccountingModule(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureDbContext = null)
    {
        var provider = configuration["DB_PROVIDER"] ?? "SqlServer";
        if (!string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Desteklenmeyen veritabanı sağlayıcısı: {provider}");
        }

        var connectionString = configuration["DB_CONNECTION_STRING"]
            ?? configuration.GetConnectionString("GoymenErp");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "SQL Server bağlantı dizesi DB_CONNECTION_STRING secret/env değeriyle tanımlanmalıdır.");
        }

        services.AddDbContext<AccountingDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(
                connectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AccountingDbContext.Schema));
            configureDbContext?.Invoke(serviceProvider, options);
        });
        services.TryAddSingleton(TimeProvider.System);
        // Ö2 (ACC-V0): journal amounts are checked against the Settings owner's money profile; the host
        // registers ISettingsPrerequisiteProvider (the Settings module), never a default here.
        services.AddScoped<AccountingAmountScaleVerifier>();
        services.AddScoped<AccountingStore>();
        services.AddScoped<AccountingTrialBalanceReader>();
        services.AddScoped<IAccountingTrialBalanceReadStore>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingTrialBalanceReader>());
        services.AddScoped<AccountingTrialBalanceServiceV1>();
        services.AddScoped<IAccountingPeriodStore>(serviceProvider => serviceProvider.GetRequiredService<AccountingStore>());
        services.AddScoped<IAccountingPostingStore>(serviceProvider => serviceProvider.GetRequiredService<AccountingStore>());
        services.AddScoped<IAccountingCommandLog>(serviceProvider => serviceProvider.GetRequiredService<AccountingStore>());
        services.AddScoped<IAccountingNormalJournalDraftStore>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingStore>().WithNormalDraftApprovalSafety());
        services.AddScoped<IAccountingJournalReversalProposalStoreV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingStore>());
        services.TryAddSingleton<IApprovedAccountingSourcePackageParserV1,
            ApprovedAccountingSourcePackageParserV1>();
        services.AddScoped<ApprovedAccountingSourceCatalogStoreV1>();
        services.AddScoped<IApprovedAccountingSourceCatalogStoreV1>(serviceProvider =>
            serviceProvider.GetRequiredService<ApprovedAccountingSourceCatalogStoreV1>());
        services.TryAddSingleton<NormalJournalPermissionBindingV1>();
        // AG-078 (S1): an approved package answers first; a source no package names gets its rule from the active account mapping.
        services.AddScoped<IFinanceNormalJournalAccountReaderV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingPostingAccountMappingStoreV1>());
        services.AddScoped(serviceProvider =>
        {
            var packages = serviceProvider.GetRequiredService<ApprovedAccountingSourceCatalogStoreV1>();
            return new FinanceNormalJournalRuleResolverV1(serviceProvider.GetRequiredService<AccountingDbContext>(), packages, packages,
                serviceProvider.GetRequiredService<IFinanceNormalJournalAccountReaderV1>(),
                serviceProvider.GetRequiredService<IManualReceiptService>(), serviceProvider.GetRequiredService<IExpensePaymentService>(),
                serviceProvider.GetRequiredService<ICashTransferService>(), serviceProvider.GetRequiredService<ICompanyContext>(),
                serviceProvider.GetRequiredService<ICurrentUser>(), serviceProvider.GetRequiredService<ICorrelationContext>());
        });
        services.AddScoped<IApprovedNormalJournalSourceBindingCatalogV1>(serviceProvider =>
            serviceProvider.GetRequiredService<FinanceNormalJournalRuleResolverV1>());
        services.AddScoped<IApprovedNormalJournalSourceKindCatalogV1>(serviceProvider =>
            serviceProvider.GetRequiredService<FinanceNormalJournalRuleResolverV1>());
        services.TryAddScoped<FinanceManualReceiptNormalJournalSourceProviderV1>();
        services.TryAddScoped<IFinanceCashExchangeJournalSourceProviderV1, FinanceCashExchangeJournalSourceProviderV1>();
        services.TryAddScoped<ICreditMovementNormalJournalSourceProviderV1, CreditMovementNormalJournalSourceProviderV1>();
        services.TryAddScoped<INormalJournalDraftServerSourceProviderV1,
            FinanceFinancialMovementNormalJournalSourceProviderV1>();
        services.AddScoped<NormalJournalDraftApprovalPolicyV1>();
        services.AddScoped<NormalJournalDraftServiceV1>();
        services.AddScoped<INormalJournalDraftDecisionReadV1>(serviceProvider =>
            serviceProvider.GetRequiredService<NormalJournalDraftServiceV1>());
        services.AddScoped<INormalJournalDraftLifecycleV1>(serviceProvider =>
            serviceProvider.GetRequiredService<NormalJournalDraftServiceV1>());
        services.AddScoped<NormalJournalDraftPublicServiceV1>();
        services.AddScoped<IAccountPlanMirrorReaderV1, ApprovedAccountPlanMirrorReaderV1>();
        services.AddScoped<NormalJournalDraftAccountReadServiceV1>();
        services.AddScoped<NormalJournalDraftSourceReadServiceV1>();
        services.AddScoped<AccountingJournalReversalServiceV1>();
        services.AddScoped<IAccountingJournalReversalDecisionReadV1>(provider => provider.GetRequiredService<AccountingJournalReversalServiceV1>());
        services.AddScoped<IAccountingJournalReversalLifecycleV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingJournalReversalServiceV1>());
        services.AddScoped<AccountingJournalReversalPublicServiceV1>();
        services.AddScoped<ApprovedAccountingSourceCatalogServiceV1>();
        services.AddScoped<IApprovedAccountingSourceCatalogDecisionReadV1>(serviceProvider =>
            serviceProvider.GetRequiredService<ApprovedAccountingSourceCatalogServiceV1>());
        // FIN-S16 (M-05): the read-only active account plan; no bypass, no permission granted here.
        services.AddScoped<IActiveAccountPlanReaderV1, ApprovedActiveAccountPlanReaderV1>();
        services.AddScoped<AccountPlanReadServiceV1>();
        // B-04a: the posting account mapping catalog and its read port for the invoice voucher draft.
        services.AddScoped<AccountingPostingAccountMappingStoreV1>();
        services.AddScoped<IAccountingPostingAccountMappingStoreV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingPostingAccountMappingStoreV1>());
        services.AddScoped<IAccountingPostingAccountMappingResolverV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingPostingAccountMappingStoreV1>());
        services.AddScoped<AccountingPostingAccountMappingServiceV1>();
        services.AddScoped<IAccountingPostingAccountMappingDecisionReadV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingPostingAccountMappingServiceV1>());
        // B-04b: the source document acceptance port. The authority measurement is host-provided (never registered here:
        // with none composed the port answers Unavailable); no permission and no grant are added.
        services.TryAddScoped<IAccountingSourceDocumentAdmissionAuthorityV1,
            UnavailableAccountingSourceDocumentAdmissionAuthorityV1>();
        services.AddScoped<AccountingSourceDocumentAdmissionStoreV1>();
        services.AddScoped<IAccountingSourceDocumentAdmissionStoreV1>(sp => sp.GetRequiredService<AccountingSourceDocumentAdmissionStoreV1>());
        // AG-078: exact accounts of a Finance document, and the retry of held waiting documents once a mapping is activated.
        services.AddScoped<IAccountingFinanceDocumentAccountReaderV1>(sp => sp.GetRequiredService<AccountingPostingAccountMappingStoreV1>());
        services.AddScoped<IAccountingWaitingSourceDocumentReadV1>(sp => sp.GetRequiredService<AccountingSourceDocumentAdmissionStoreV1>());
        services.AddScoped<IAccountingWaitingSourceDocumentLogV1, AccountingWaitingSourceDocumentLogV1>();
        services.AddScoped<AccountingWaitingSourceDocumentRetryServiceV1>();
        services.AddScoped<IAccountingSourceDocumentAdmissionPortV1, AccountingSourceDocumentAdmissionServiceV1>();
        services.AddScoped<IAccountingSourceVoucherStoreV1, AccountingSourceVoucherStoreV1>();
        services.AddScoped<AccountingSourceVoucherServiceV1>();
        services.AddScoped<IAccountingSourceVoucherDecisionReadV1>(sp => sp.GetRequiredService<AccountingSourceVoucherServiceV1>());
        services.TryAddScoped<IAccountingSourceInvoiceCancellationAuthorityV1, UnavailableAccountingSourceInvoiceCancellationAuthorityV1>();
        services.AddScoped<IAccountingSourceInvoiceCancellationStoreV1, AccountingSourceInvoiceCancellationStoreV1>();
        services.AddScoped<IAccountingSourceInvoiceCancellationPortV1, AccountingSourceInvoiceCancellationServiceV1>();
        services.AddScoped<AccountingApiService>();
        services.AddScoped<IAccountingPeriodDecisionReadV1>(provider => provider.GetRequiredService<AccountingApiService>());
        // WP-A3c: the narrow read view of the same authorized service, and the Accounting READ tools of the AI catalog.
        // Registration only makes them candidates of the default-deny catalog; Ai:AllowedTools stays empty.
        services.AddScoped<IAccountingOwnerReadV1>(provider => provider.GetRequiredService<AccountingApiService>());
        services.AddScoped<IAiOwnerToolV1, AccountingPeriodStatusAiTool>();
        services.AddScoped<IAiOwnerToolV1, AccountingPostingQueuesAiTool>();
        services.AddScoped<IAiOwnerToolV1, AccountingPeriodJournalsAiTool>();
        services.AddScoped<IManufacturingCostDifferenceStoreV1, ManufacturingCostDifferenceStoreV1>();
        services.AddScoped<ManufacturingPostedCostAttributionStoreV1>();
        services.AddScoped<IPostedManufacturingShipmentCostReaderV1>(provider => provider.GetRequiredService<ManufacturingPostedCostAttributionStoreV1>());
        services.AddScoped<ManufacturingCostDifferenceServiceV1>();
        services.AddScoped<IManufacturingCostDifferenceDecisionReadV1>(serviceProvider =>
            serviceProvider.GetRequiredService<ManufacturingCostDifferenceServiceV1>());
        services.AddScoped<IInvoiceLineCogsCorrectionStoreV1, InvoiceLineCogsCorrectionStoreV1>();
        services.AddScoped<InvoiceLineCogsCorrectionServiceV1>();
        services.AddScoped<IInvoiceLineCogsDecisionReadV1>(serviceProvider =>
            serviceProvider.GetRequiredService<InvoiceLineCogsCorrectionServiceV1>());
        services.AddScoped<ICreditMovementProposalStoreV1, CreditMovementProposalStoreV1>();
        services.AddScoped<CreditMovementProposalServiceV1>();
        services.AddScoped<IFinanceJournalSourceStoreV1, FinanceJournalSourceStoreV1>();
        services.AddScoped<FinanceJournalSourceServiceV1>();
        services.AddScoped<FinanceJournalSourceInboxConsumerV1>();
        services.AddScoped<GoymenERP.Modules.Accounting.Application.Inbox.CreditMovementProposalInboxConsumerV1>();
        services.AddScoped<GoymenERP.Modules.Accounting.Application.Inbox.ManufacturingCostDifferenceInboxConsumerV1>();
        // W1-A (AI-D31): Accounting's own pending approvals for the Work inbox. Read-only, company-wide approvers only.
        services.AddScoped<WorkInbox.AccountingWorkInboxFence>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingPeriodOpeningWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingPeriodReopeningWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingNormalJournalDraftWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingJournalReversalWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingApprovedSourceCatalogWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingPostingAccountMappingWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingManufacturingCostDifferenceWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingInvoiceLineCogsCorrectionWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingInvoicedShipmentCostWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingPurchaseCostDifferenceWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingInventoryCostCancellationWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingSourceVoucherWorkInboxSourceV1>();
        return services;
    }

    /// <summary>Applies Accounting's migrations. Its foreign keys need Organization's tables first.</summary>
    public static async Task InitializeAccountingModuleAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        if (dbContext.Database.IsRelational())
        {
            await dbContext.Database.MigrateAsync(cancellationToken);
        }
        else
        {
            await dbContext.Database.EnsureCreatedAsync(cancellationToken);
        }
    }
}
