using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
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
        // FNS-D248 / inceleme: the virman recorder from Finance's own record when no received row names it.
        services.AddScoped<FinanceCashTransferRecorderReadV1>(serviceProvider => new FinanceCashTransferRecorderReadV1(
            serviceProvider.GetService<IFinanceJournalSourceHoldPortV1>(), serviceProvider.GetRequiredService<ICompanyContext>()));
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
        // FNS-D238 (S26b): the General Manager step of Finance-rejection reversals; the store reads the Settings limit and
        // currency candidates the host registers (never a default here: missing ports are answered as unavailable).
        services.AddScoped<IAccountingJournalReversalGeneralManagerStoreV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingStore>());
        services.AddScoped<IAccountingFinanceRejectionReversalStoreV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingStore>());
        services.AddScoped<AccountingFinanceRejectionReversalInboxConsumerV1>();
        // S9p: the admission's pending party reversal reads its closure here (no event, no write to the admission row).
        services.AddScoped<IAccountingFinancePartyReversalLinkReaderV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingStore>());
        // S9b / FNS-D227/D229: the one-time re-read's progress store and runner (the host decides whether it runs).
        services.AddScoped<IAccountingFinanceRejectionReplayStoreV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingStore>());
        services.TryAddSingleton<AccountingFinanceRejectionReplayV1>();
        services.AddScoped<IAccountingFinanceRejectionStoreV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingStore>());
        services.AddScoped<AccountingFinanceRejectionServiceV1>();
        services.TryAddSingleton<IApprovedAccountingSourcePackageParserV1,
            ApprovedAccountingSourcePackageParserV1>();
        services.AddScoped<ApprovedAccountingSourceCatalogStoreV1>();
        services.AddScoped<IApprovedAccountingSourceCatalogStoreV1>(serviceProvider =>
            serviceProvider.GetRequiredService<ApprovedAccountingSourceCatalogStoreV1>());
        services.TryAddSingleton<NormalJournalPermissionBindingV1>();
        // AG-078 (S1): an approved package answers first; a source no package names gets its rule from the active account mapping.
        services.AddScoped<IFinanceNormalJournalAccountReaderV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingPostingAccountMappingStoreV1>());
        services.AddSingleton<AccountingFinanceReadsWarningV1>();
        services.AddScoped(serviceProvider =>
        {
            _ = serviceProvider.GetRequiredService<AccountingFinanceReadsWarningV1>();
            var packages = serviceProvider.GetRequiredService<ApprovedAccountingSourceCatalogStoreV1>();
            return new FinanceNormalJournalRuleResolverV1(serviceProvider.GetRequiredService<AccountingDbContext>(), packages, packages,
                serviceProvider.GetRequiredService<IFinanceNormalJournalAccountReaderV1>(),
                serviceProvider.GetService<IManualReceiptService>(), serviceProvider.GetService<IExpensePaymentService>(),
                serviceProvider.GetService<ICashTransferService>(), serviceProvider.GetRequiredService<ICompanyContext>(),
                serviceProvider.GetRequiredService<ICurrentUser>(), serviceProvider.GetRequiredService<ICorrelationContext>());
        });
        services.AddScoped<IApprovedNormalJournalSourceBindingCatalogV1>(serviceProvider =>
            serviceProvider.GetRequiredService<FinanceNormalJournalRuleResolverV1>());
        services.AddScoped<IApprovedNormalJournalSourceKindCatalogV1>(serviceProvider =>
            serviceProvider.GetRequiredService<FinanceNormalJournalRuleResolverV1>());
        // Q-19 Şekil B: the opening journal (source rows of the active package, gate, state and difference report). No
        // permission name, grant or mapping value is added here.
        services.AddScoped<IAccountingOpeningJournalSourceCatalogV1>(serviceProvider =>
            serviceProvider.GetRequiredService<ApprovedAccountingSourceCatalogStoreV1>());
        services.AddScoped<IAccountingOpeningJournalLedgerReadV1, AccountingOpeningJournalLedgerReaderV1>();
        services.TryAddScoped<AccountingOpeningJournalSourceProviderV1>();
        // YOL-D151: the chosen purpose per Mikro stock code (the gate's per-account stock comparison reads it).
        services.AddScoped<IAccountingOpeningStockPurposeStoreV1, AccountingOpeningStockPurposeStoreV1>();
        services.AddScoped<IAccountingOpeningJournalGateV1, AccountingOpeningJournalGateV1>();
        // YOL-D259: the release fence between the opening approval and Finance's opening records.
        services.AddScoped<IAccountingOpeningReleaseLockV1, AccountingOpeningReleaseLockV1>();
        services.AddSingleton<IAccountingOpeningReleaseReadV1, AccountingOpeningReleaseFenceV1>();
        services.AddScoped<AccountingOpeningJournalServiceV1>();
        services.TryAddScoped<FinanceManualReceiptNormalJournalSourceProviderV1>();
        services.TryAddScoped<IFinanceCashExchangeJournalSourceProviderV1, FinanceCashExchangeJournalSourceProviderV1>();
        services.TryAddScoped<ICreditMovementNormalJournalSourceProviderV1, CreditMovementNormalJournalSourceProviderV1>();
        services.TryAddScoped<INormalJournalDraftServerSourceProviderV1,
            FinanceFinancialMovementNormalJournalSourceProviderV1>();
        // AG-078: the approval's own check of the source; it asks for no Finance permission of the approver.
        services.TryAddScoped<INormalJournalDraftSourceHoldPortV1>(serviceProvider =>
        {
            var packages = serviceProvider.GetRequiredService<ApprovedAccountingSourceCatalogStoreV1>();
            return new NormalJournalDraftSourceHoldPortV1(serviceProvider.GetRequiredService<AccountingDbContext>(), packages, packages,
                serviceProvider.GetRequiredService<FinanceNormalJournalRuleResolverV1>(), serviceProvider.GetService<IFinanceJournalSourceHoldPortV1>());
        });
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
        services.AddScoped<IAccountingJournalReversalGeneralManagerV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingJournalReversalServiceV1>());
        services.AddScoped<IAccountingJournalReversalRejectionV1>(serviceProvider =>
            serviceProvider.GetRequiredService<AccountingJournalReversalServiceV1>());
        services.AddScoped<AccountingJournalReversalPublicServiceV1>();
        services.AddScoped<ApprovedAccountingSourceCatalogServiceV1>();
        services.AddScoped<IApprovedAccountingSourceCatalogDecisionReadV1>(serviceProvider =>
            serviceProvider.GetRequiredService<ApprovedAccountingSourceCatalogServiceV1>());
        // FIN-S16 (M-05): the read-only active account plan; no bypass, no permission granted here.
        services.AddScoped<IActiveAccountPlanReaderV1, ApprovedActiveAccountPlanReaderV1>();
        services.AddScoped<AccountPlanReadServiceV1>();
        // İP-08 / M1: control accounts and the ledger ↔ sub-ledger reconciliation. Sub-ledger figures come only through
        // Finance's own authorized contracts (absent ones answer Unavailable); stock has no owner value read yet.
        services.AddScoped<IAccountingSubledgerControlAccountStoreV1, AccountingSubledgerControlAccountStoreV1>();
        services.AddScoped<AccountingSubledgerControlAccountServiceV1>();
        // YOL-D151 / kural: the account-root table (two people) and the purpose screen's read and bulk command.
        services.AddScoped<IAccountingAccountRootStoreV1, AccountingAccountRootStoreV1>();
        services.AddScoped<AccountingAccountRootServiceV1>();
        services.AddScoped<AccountingOpeningStockPurposeServiceV1>();
        // Q-19 küçük paket (a): the opening cutoff date (proposed and approved by two people); no permission name of its own.
        services.AddScoped<IAccountingOpeningCutoffStoreV1, AccountingOpeningCutoffStoreV1>();
        services.AddScoped<IAccountingOpeningCutoffReadV1, AccountingOpeningCutoffReadV1>();
        services.AddScoped<AccountingOpeningCutoffServiceV1>();
        services.TryAddScoped<IAccountingSubledgerBalanceReadPortV1, FinanceAccountingSubledgerBalanceReadPortV1>();
        services.TryAddScoped<IAccountingOpeningForeignItemsReadPortV1, FinanceAccountingOpeningReadPortV1>();
        services.TryAddScoped<IAccountingOpeningPendingLinesReadPortV1, FinanceAccountingOpeningReadPortV1>();
        services.TryAddScoped<IAccountingSubledgerScopeListPortV1, FinanceAccountingSubledgerScopeListPortV1>();
        services.AddScoped<AccountingSubledgerReconciliationServiceV1>();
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
        // M-01: until the ownership record of the Mikro export is composed every owner is unknown and no invoice voucher is made.
        services.TryAddScoped<IAccountingVoucherOwnerReadPortV1, UndefinedAccountingVoucherOwnerReadPortV1>();
        services.AddScoped<AccountingSourceDocumentAdmissionStoreV1>();
        services.AddScoped<IAccountingSourceDocumentAdmissionStoreV1>(sp => sp.GetRequiredService<AccountingSourceDocumentAdmissionStoreV1>());
        // AG-078: exact accounts of a Finance document, and the retry of held waiting documents once a mapping is activated.
        services.AddScoped<IAccountingRejectedExpenseReceivableGuardV1, AccountingRejectedExpenseReceivableGuardV1>();
        services.AddScoped<IAccountingFinanceDocumentAccountReaderV1>(sp => sp.GetRequiredService<AccountingPostingAccountMappingStoreV1>());
        services.AddScoped<IAccountingWaitingSourceDocumentReadV1>(sp => sp.GetRequiredService<AccountingSourceDocumentAdmissionStoreV1>());
        services.AddLogging(); // Keeps the host's own logging; only fills it in where a composition has none.
        services.AddScoped<IAccountingWaitingSourceDocumentLogV1, AccountingWaitingSourceDocumentLogV1>();
        services.AddScoped<IAccountingWaitingRetryAuditV1>(sp => sp.GetRequiredService<AccountingSourceDocumentAdmissionStoreV1>());
        services.AddScoped<AccountingWaitingSourceDocumentRetryServiceV1>();
        services.AddScoped<IAccountingSourceDocumentAdmissionPortV1, AccountingSourceDocumentAdmissionServiceV1>();
        // AG-078: a person separates the VAT of a held expense claim; its draft goes through the same admission.
        services.AddScoped<IAccountingExpenseVatSplitAdmissionV1, AccountingSourceDocumentAdmissionServiceV1>();
        services.AddScoped<AccountingExpenseVatSplitServiceV1>();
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
        services.AddScoped<IAccountingProductionCostStoreV1, AccountingProductionCostStoreV1>();
        services.AddScoped<AccountingProductionCostServiceV1>();
        services.AddScoped<IAccountingPeriodWaitsStoreV1, AccountingPeriodWaitsStoreV1>();
        services.AddScoped<AccountingPeriodWaitsServiceV1>();
        services.AddScoped<IAccountingStockClassTransferStoreV1, AccountingStockClassTransferStoreV1>();
        services.AddScoped<AccountingStockClassTransferServiceV1>();
        services.AddScoped<GoymenERP.Modules.Accounting.Application.Inbox.AccountingStockClassTransferInboxConsumerV1>();
        services.AddScoped<IAccountingPurchaseCostReversalStoreV1, AccountingPurchaseCostReversalStoreV1>();
        services.AddScoped<AccountingPurchaseCostReversalServiceV1>();
        services.AddScoped<GoymenERP.Modules.Accounting.Application.Inbox.AccountingPurchaseCostReversalInboxConsumerV1>();
        services.AddScoped<GoymenERP.Modules.Accounting.Application.Inbox.IAccountingStockEventHoldStoreV1, AccountingStockEventHoldStoreV1>();
        services.AddScoped<GoymenERP.Modules.Accounting.Application.Inbox.AccountingStockEventHoldInboxConsumerV1>();
        services.AddScoped<AccountingProductAccountStoreV1>();
        services.AddScoped<IAccountingProductAccountStoreV1>(sp => sp.GetRequiredService<AccountingProductAccountStoreV1>());
        services.AddScoped<IAccountingProductAccountReaderV1>(sp => sp.GetRequiredService<AccountingProductAccountStoreV1>());
        services.AddScoped<AccountingProductAccountServiceV1>();
        // The stock values of 150, 152 and 153 come from Inventory; until its reader is registered those rows say "no source".
        services.AddScoped<IAccountingCostComparisonStoreV1, AccountingCostComparisonStoreV1>();
        services.AddScoped<AccountingCostComparisonServiceV1>();
        services.AddScoped<IFinanceJournalSourceStoreV1, FinanceJournalSourceStoreV1>();
        services.AddScoped<FinanceJournalSourceServiceV1>();
        services.AddScoped<FinanceJournalSourceInboxConsumerV1>();
        services.AddScoped<GoymenERP.Modules.Accounting.Application.Inbox.AccountingProductionCostInboxConsumerV1>();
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
        // WRK-03 (KLN-D124/KLN-D129): the General Manager step waits in Onaylarım too (the separate GM list stays).
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingJournalReversalGeneralManagerWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1>();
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
