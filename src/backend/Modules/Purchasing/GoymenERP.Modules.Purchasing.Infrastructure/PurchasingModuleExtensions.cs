using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Purchasing.Application.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Purchasing.Infrastructure;

/// <summary>
/// Purchasing's module registration (PUR-4a): the DbContext, the store, the unit verifier, the purchasing
/// service and the supply reference port. The host calls it (the central writer's step) with the audit
/// interceptor through <paramref name="configureDbContext"/>, as for every module, and supplies the Cari
/// supplier account port (<see cref="IPurchasingPartyAccountPortV1"/>), the Settings provider and the central
/// authority. The Product purchase-eligibility port (<see cref="IProductPurchaseEligibilityPortV1"/>) is
/// optional: until the Product owner publishes it the service answers 503 fail-closed. The shell capability
/// provider is registered by the host once the Purchasing names are in the catalogue.
/// </summary>
public static class PurchasingModuleExtensions
{
    public static IServiceCollection AddPurchasingModule(this IServiceCollection services, IConfiguration configuration,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureDbContext = null)
    {
        var provider = configuration["DB_PROVIDER"] ?? "SqlServer";
        if (!string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Desteklenmeyen veritabanı sağlayıcısı: {provider}");
        }

        var connectionString = configuration["DB_CONNECTION_STRING"] ?? configuration.GetConnectionString("GoymenErp");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("SQL Server bağlantı dizesi DB_CONNECTION_STRING secret/env değeriyle tanımlanmalıdır.");
        }

        services.AddDbContext<PurchasingDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PurchasingDbContext.Schema));
            configureDbContext?.Invoke(serviceProvider, options);
        });
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<PurchasingStore>();
        services.AddScoped<IPurchaseSupplierConfirmationServiceV1, PurchaseSupplierConfirmationServiceV1>();
        services.AddScoped<PurchaseUnorderedAcceptanceStoreV1>();
        services.AddScoped<IPurchaseUnorderedAcceptanceStoreV1>(sp => sp.GetRequiredService<PurchaseUnorderedAcceptanceStoreV1>());
        services.AddScoped<IPurchaseUnorderedAcceptanceSourceV1>(sp => sp.GetRequiredService<PurchaseUnorderedAcceptanceStoreV1>());
        services.AddScoped<IPurchaseUnorderedAcceptanceServiceV1, PurchaseUnorderedAcceptanceServiceV1>();
        services.AddScoped<IPurchaseUnorderedCommercialReviewServiceV1, PurchaseUnorderedCommercialReviewServiceV1>();
        services.AddScoped<IPurchaseUnorderedServiceControlV1, PurchaseUnorderedServiceControlServiceV1>();
        services.AddScoped<IPurchaseUnorderedInvoiceMatchSourceV1, PurchaseUnorderedInvoiceMatchSourceV1>();
        services.AddScoped<IPurchaseUnorderedAcceptancePrerequisitesV1, PurchaseUnorderedAcceptancePrerequisitesV1>();
        // No permissive substitute for the actual NOPO document-line/business-date owner bridge is registered.
        services.AddScoped<PurchaseServiceOrderStoreV1>();
        services.AddScoped<IPurchaseServiceOrderStoreV1>(sp => sp.GetRequiredService<PurchaseServiceOrderStoreV1>());
        services.AddScoped<IPurchaseSubcontractOrderReadPortV1>(sp => sp.GetRequiredService<PurchaseServiceOrderStoreV1>());
        services.AddScoped<IPurchaseServiceAcceptanceReadPortV1>(sp => sp.GetRequiredService<PurchaseServiceOrderStoreV1>());
        services.AddScoped<PurchaseServiceOrderServiceV1>();
        services.AddScoped<IPurchaseServiceOrderServiceV1>(sp => sp.GetRequiredService<PurchaseServiceOrderServiceV1>());
        // Both aliases use the same native owner and its scoped store/audit boundary; this grants no permission.
        services.AddScoped<IPurchaseServiceOrderApprovalPreparationV1>(sp => sp.GetRequiredService<PurchaseServiceOrderServiceV1>());
        services.AddScoped<IPurchaseAdditionalCostStoreV1, PurchaseAdditionalCostStoreV1>();
        services.AddScoped<IPurchaseAdditionalCostServiceV1, PurchaseAdditionalCostServiceV1>();
        // Direct ALC-S8 answer: the existing purchase-order reviser records expenses. Registration grants nothing.
        services.TryAddSingleton(new PurchaseAdditionalCostWriteAdmissionV1(PurchasingPermissionManifestV1.OrdersRevise,
            "Issue #1189 issuecomment-6946921285: alış siparişini revize etme yetkilisi"));
        services.AddScoped<IPurchasingStore>(serviceProvider => serviceProvider.GetRequiredService<PurchasingStore>());
        services.AddScoped<IPurchasingIncomingInvoiceStoreV1>(serviceProvider => serviceProvider.GetRequiredService<PurchasingStore>());
        services.AddScoped<IPurchaseInvoiceWeightShareStoreV1>(serviceProvider => serviceProvider.GetRequiredService<PurchasingStore>());
        // ALS-D162: read by Inventory's invoice cost; a waiting share stops the ratio.
        services.AddScoped<IPurchaseInvoiceWeightShareReadPortV1, PurchaseInvoiceWeightShareReadPort>();
        // AG-006: the document half of the record separation; reads only, grants nothing.
        services.AddScoped<IPurchasingDocumentVisibilityStoreV1, PurchasingDocumentVisibilityStoreV1>();
        services.AddScoped<IPurchaseIncomingInvoiceWorkflowV1, PurchaseIncomingInvoiceWorkflow>();
        // WP15 (1.16): read-only duplicate check; warns, never blocks (ALS-D125; the record command asks for a reason).
        services.AddScoped<IPurchasingInvoiceDuplicateCandidateSourceV1>(serviceProvider => serviceProvider.GetRequiredService<PurchasingStore>());
        services.AddScoped<IPurchaseInvoiceDuplicateCheckV1, PurchaseInvoiceDuplicateCheck>();
        services.AddScoped<IPurchaseIncomingInvoiceMatchSourceV1, PurchaseIncomingInvoiceMatchSource>();
        services.AddScoped<IPurchaseIncomingInvoiceWorkspaceV1, PurchaseIncomingInvoiceWorkspace>();
        services.AddScoped<IPurchaseIncomingInvoiceDiagnosticsV1, PurchaseIncomingInvoiceDiagnostics>();
        services.AddScoped<IPurchaseInvoiceImportReservationStoreV1>(provider => provider.GetRequiredService<PurchasingStore>());
        services.AddScoped<IPurchaseInvoiceFileReaderV1, Imports.PurchaseInvoiceFileReader>();
        services.AddScoped<IPurchaseInvoiceImportV1, PurchaseInvoiceImport>();
        services.AddScoped<PurchaseInvoiceImportAdmission>();
        services.AddScoped<IPurchaseInvoiceImportAdmissionV1>(provider => provider.GetRequiredService<PurchaseInvoiceImportAdmission>());
        services.AddScoped<IPurchaseInvoiceImportMappingV1>(provider => provider.GetRequiredService<PurchaseInvoiceImportAdmission>());
        services.AddScoped<PurchaseUnitVerifier>();
        services.TryAddSingleton(new PurchasingServiceBindings());
        // ROL-D60: whose invoices, return invoices, service orders, imports and receipts without an order a person sees.
        services.AddScoped<IPurchasingRecordGateV1, PurchasingRecordGateV1>();
        services.AddScoped<PurchasingService>(CreatePurchasingService);
        services.AddScoped<IPurchasingService>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchaseRequestSourcingServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchaseMixedOrderMembershipServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchaseMixedOrderApprovalPreviewV1>(provider => provider.GetRequiredService<PurchasingService>());
        // ALS-D167: goods and the service bound to them close together, proposed by one person and approved by another.
        services.AddScoped<IPurchaseJointClosureStoreV1>(provider => provider.GetRequiredService<PurchasingStore>());
        services.AddScoped<IPurchaseJointClosureServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        // ALS-D9: an approved order is revised by one person and approved by another.
        services.AddScoped<IPurchaseOrderRevisionStoreV1>(provider => provider.GetRequiredService<PurchasingStore>());
        services.AddScoped<IPurchaseOrderRevisionServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchaseReturnShareStoreV1>(provider => provider.GetRequiredService<PurchasingStore>());
        services.AddScoped<IPurchaseReturnShareServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchaseMixedServicePriceRevisionServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchaseMixedServicePriceRevisionPreviewV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchasingSupplierRevisionServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchasingOrderRecordReadSourceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchasingOrderReadServiceV1, PurchasingOrderReadServiceV1>();
        services.AddScoped<IPurchaseGoodsReceiptServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        // YOL-D42 (WP9): the receipt by acceptance id alone, for Work's record notes/tasks; the authorized receipt read decides.
        services.AddScoped<IPurchaseAcceptanceOrderLookupV1, PurchaseAcceptanceOrderLookup>();
        services.AddScoped<IPurchaseGoodsReceiptRecordReadPortV1, PurchaseGoodsReceiptRecordReadV1>();
        services.AddScoped<IPurchaseGoodsReceiptQuantityComparisonServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        // ALC-S16 (F-027): the bulk goods receipt (KLN-D41/D43/D45).
        services.AddScoped<IPurchaseGoodsReceiptBatchStore, PurchaseGoodsReceiptBatchStore>();
        services.AddScoped<IPurchaseGoodsReceiptBatchServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchaseSupplierReturnStore, PurchaseSupplierReturnStore>();
        // AG-080: the supplier return invoice records and the amount Finance holds back until such an invoice is accepted.
        services.AddScoped<IPurchaseSupplierReturnInvoiceStoreV1, PurchaseSupplierReturnInvoiceStore>();
        services.AddScoped<IPurchaseSupplierReturnPendingReadPortV1, PurchaseSupplierReturnPendingReadPort>();
        services.AddScoped<IPurchaseSupplierReturnInvoiceServiceV1, PurchaseSupplierReturnInvoiceService>();
        services.AddScoped<PurchaseSupplierReturnPurchaseSourceReader>();
        services.AddScoped<IPurchaseSupplierReturnServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchaseReceiptReversalServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchaseReceiptReversalBatchServiceV1>(provider => provider.GetRequiredService<PurchasingService>());
        services.AddScoped<IPurchaseAcceptanceSourceV1, PurchaseAcceptanceSource>();
        services.AddScoped<IPurchaseSupplyReferencePortV1, PurchaseSupplyReferencePort>();
        // AT-025: the purchase section of the operations work list reads the approved lines awaiting receipt through this port only.
        services.AddScoped<IPurchaseOpenLineReadPortV1, PurchaseOpenLineReadPort>();
        // YOL-D143 / S-22: the report centre's goods receipts and receipt corrections of a period, company-scoped, no authority.
        services.AddScoped<IPurchaseGoodsReceiptPeriodQuantityReadPortV1, PurchaseGoodsReceiptPeriodQuantityReadPort>();
        // Kabul bekleyenler kuyruğu (UX AG-044 / AG-033): one SQL per page and the order read's fence.
        services.AddScoped<IPurchaseAwaitingReceiptReadPortV1, PurchaseAwaitingReceiptReadPort>();
        services.AddScoped<IPurchasingAwaitingReceiptServiceV1, PurchasingOrderReadServiceV1>();
        // WP-A3b: Purchasing READ tools over the owner's own authorized reads (registration only; Ai:AllowedTools admits a tool).
        services.AddScoped<IAiOwnerToolV1, PurchasingOrderStatusAiTool>();
        services.AddScoped<IAiOwnerToolV1, PurchasingPendingReceiptsAiTool>();
        services.AddScoped<IAiOwnerToolV1, PurchasingInvoiceVariancesAiTool>();
        // A4 / MOD-03: the open purchase lines serving a Sales order (the host adapts it to Sales's linked-supply read contract).
        services.AddScoped<IPurchaseSalesLinkedSupplyReadPortV1, PurchaseSalesLinkedSupplyReadPort>();
        services.AddScoped<IPurchaseSalesOrderObligationReadPortV1, PurchaseSalesOrderObligationReadPortV1>();
        services.AddScoped<IPurchaseNotificationRecipientsV1, PurchaseNotificationRecipients>();
        // NOPO owner follow-up is derived read-only information, not a new approval kind/SLA or persisted task.
        services.AddScoped<IPurchaseUnorderedCommercialFollowUpReadV1, PurchaseUnorderedCommercialFollowUpReadV1>();
        services.AddScoped<IPurchaseUnorderedServiceFollowUpReadV1, PurchaseUnorderedServiceFollowUpReadV1>();
        // W1-A (AI-D31/AI-D32): the read-only Work inbox sources of Purchasing's pending approvals; they decide nothing.
        services.AddScoped<PurchasingWorkInboxFence>();
        services.AddScoped<IWorkInboxSourceV1, PurchaseOrderWorkInboxSourceV1>();
        // AG-031: one source per line approval step; all are empty while the company's line approval setting is off.
        services.AddScoped<IWorkInboxSourceV1, PurchaseOrderStockLineWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, PurchaseOrderDepartmentLineWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, PurchaseOrderGeneralManagerLineWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, PurchaseOrderSecondManagerLineWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, PurchaseIncomingInvoiceVarianceWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, PurchaseGoodsReceiptBatchWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, PurchaseRequestWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, PurchaseSupplierReturnCostExceptionWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, PurchaseServiceOrderWorkInboxSourceV1>();
        // F-017 F17-1 (ALS-D82): the allocatable amount of an approved general line, read by Inventory's future allocation only.
        services.AddScoped<IPurchaseFutureSupplyReadPortV1, PurchaseFutureSupplyReadPort>();
        // F17-1b / KLN-D30: current unreceived schedule slices, on the same scoped owner context/transaction.
        services.AddScoped<IPurchaseFutureSupplyScheduleReadPortV1, PurchaseFutureSupplyScheduleReadPort>();
        // BS-1 (F-011): the invoiced exchange rate of one goods receipt line, read by Inventory's average cost (Unavailable until invoiced).
        services.AddScoped<IPurchaseInvoiceCostRateReadPortV1, PurchaseInvoiceCostRateReadPort>();
        // SAT-D295 (BS-1): the recorded price of one purchase order line, read by Inventory's average cost (the rate is the invoice's).
        services.AddScoped<IPurchaseOrderLineCostReadPortV1, PurchaseOrderLineCostReadPort>();
        // FNS-D73: the exchange rate specified on one purchase order (none recorded yet: answered fail-closed, NEEDS-SINAN).
        services.AddScoped<IPurchaseOrderExchangeRateReadPortV1, PurchaseOrderExchangeRateReadPort>();
        // AG-043 (FNS-D144): the order a supplier advance is linked to, translated for Finance by the host.
        services.AddScoped<IPurchaseOrderAdvanceReadPortV1, PurchaseOrderAdvanceReadPort>();
        // FNS-D277: what a finalised invoice asks to be paid for each order it bills.
        services.AddScoped<IPurchaseInvoiceOrderShareReadPortV1, PurchaseInvoiceOrderShareReadPort>();
        // ALS-D99 (3): whether a passive supplier still has an order or acceptance its invoice can close.
        services.AddScoped<IPurchaseEarlierDocumentReadPortV1, PurchaseEarlierDocumentReadPort>();
        return services;
    }

    // A named factory so that no registration statement of this module names the company context (architecture guard).
    private static PurchasingService CreatePurchasingService(IServiceProvider serviceProvider) => new PurchasingService(
        serviceProvider.GetRequiredService<ICompanyContext>(),
        serviceProvider.GetRequiredService<ICurrentUser>(),
        serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
        serviceProvider.GetRequiredService<ICorrelationContext>(),
        serviceProvider.GetRequiredService<IPurchasingPartyAccountPortV1>(),
        serviceProvider.GetService<IProductPurchaseEligibilityPortV1>(),
        serviceProvider.GetRequiredService<PurchaseUnitVerifier>(),
        serviceProvider.GetRequiredService<IPurchasingStore>(),
        serviceProvider.GetRequiredService<PurchasingServiceBindings>(),
        serviceProvider.GetRequiredService<TimeProvider>(),
        serviceProvider.GetService<IPurchaseGoodsReceiptTransactionV1>(),
        serviceProvider.GetService<IPurchaseGoodsReceiptReadsV1>(),
        // A2a-1 (TEK-01): the existing Settings money port and its operation-aware candidate read (ALS-D58: no new Settings port).
        serviceProvider.GetService<ISettingsPrerequisiteProvider>(),
        serviceProvider.GetService<ISettingsMoneyCandidateReaderV2>(),
        // A2a-2 (API-20, ALS-D74): the existing Settings line tax port for the item type's default VAT (no new Settings port).
        serviceProvider.GetService<ISettingsLineTaxResolverV1>(),
        // A4b (SAT-D220): Sales's approved line read, adapted by the host (not registered: Sales-sourced new lines stay closed).
        serviceProvider.GetService<IPurchaseRequestSalesSourcePortV1>(),
        // ALC-S16 (F-027): the bulk receipt's store and host transaction; the Ayarlar policy and Inventory's label register are optional
        // (unwired: no tolerance = every kg difference waits for approval, no generated code and no suffix suggestion — KLN-D41/D45).
        serviceProvider.GetRequiredService<IPurchaseGoodsReceiptBatchStore>(),
        serviceProvider.GetService<IPurchaseGoodsReceiptBatchTransactionV1>(),
        serviceProvider.GetService<IPurchaseGoodsReceiptPolicyReadPortV1>(),
        serviceProvider.GetService<IPurchaseLabelCodeRegisterReadPortV1>(),
        // ALC-SC33 (FNS-D79): the existing Settings exchange-rate resolver for a foreign-currency order's default rate (no new port).
        serviceProvider.GetService<ISettingsExchangeRateResolverV1>(),
        // ALC-S3 (F-017 §3.5 F17-4): the host's bridge to the Inventory release port; unwired, the link list, the link drop and the
        // release-with-cancel/close are 503 and the plain cancel/close keep their earlier behavior (no allocation guard).
        serviceProvider.GetService<IPurchaseFutureAllocationLinkParticipantV1>(),
        // ALC-S5 (B-19; SAT-D306/D392/D393/D396): the supplier return store and host transaction. The invoice unit cost reader is
        // optional and unwired until supplier invoices exist (every return then takes the manual cost + exception path, SAT-D393);
        // the same-actor exception policy is not registered, so the default (a different approver) applies — OPEN, see SAT-D396.
        serviceProvider.GetRequiredService<IPurchaseSupplierReturnStore>(),
        serviceProvider.GetService<IPurchaseSupplierReturnTransactionV1>(),
        serviceProvider.GetService<IPurchaseSupplierReturnInvoiceCostReadPortV1>(),
        serviceProvider.GetService<PurchaseSupplierReturnPolicyV1>(),
        serviceProvider.GetService<IPurchaseReceiptReversalTransactionV1>(),
        serviceProvider.GetService<IPurchaseReceiptReversalBatchTransactionV1>(),
        serviceProvider.GetService<IPurchaseSupplierReturnCostSourceReadPortV1>(),
        // AK-3 (SAT-D437): the host's Product theoretical kg/piece adapter; unwired, an order with a piece line is not approved (503).
        serviceProvider.GetService<IPurchaseTheoreticalKilogramsPerUnitPortV1>(),
        // AK-8 (SAT-D433/SAT-D445): the host's adapter of Inventory's label lineage; unwired, a foreign-label return is 503.
        serviceProvider.GetService<IPurchaseSupplierReturnLineageReadPortV1>(),
        serviceProvider.GetRequiredService<IPurchaseServiceOrderApprovalPreparationV1>(),
        // AG-177 (ALS-D114): the existing Settings overdelivery thresholds; unwired, a kilogram delivery is 503.
        serviceProvider.GetService<ISettingsGoodsReceiptOverdeliveryPolicyProviderV1>(),
        // AG-020 / KIM-D128: the host's product-card read "is ADET a unit of this card"; unwired, a kilogram delivery is 503.
        serviceProvider.GetService<IPurchaseProductPieceUnitPortV1>(),
        // AG-031 (ALS-D140): the host's read of the company's line approval setting; unwired, an order keeps its one approval (ALS-D129).
        serviceProvider.GetService<IPurchaseOrderLineApprovalPolicyPortV1>(),
        // ASSUMPTION-ALSD165-1: who else may approve; unwired, a refused author is not told that nobody else can.
        serviceProvider.GetService<IPurchaseOrderApproverListPortV1>(),
        // ALS-D167: Inventory's answer on goods still at the subcontractor; unwired, no service line is closed (503).
        serviceProvider.GetService<IPurchaseUnreturnedMaterialReadPortV1>())
        // UX (23 Dec 2026): the request sourcing view's product identity (host adapter over Product; absent = no names).
        .WithProductDisplays(serviceProvider.GetService<IPurchasingProductDisplayPortV1>());

    /// <summary>Applies Purchasing's migrations. Its foreign keys need Organization's tables first.</summary>
    public static async Task InitializePurchasingModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>();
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
