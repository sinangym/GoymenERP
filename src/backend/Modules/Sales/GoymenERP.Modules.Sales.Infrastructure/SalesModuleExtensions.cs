using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Ai;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Infrastructure.WorkInbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Sales.Infrastructure;

/// <summary>
/// Sales's module registration: the DbContext, the store and the draft service of the API slice.
/// The host calls it (the central writer's step) with the audit interceptor through
/// <paramref name="configureDbContext"/>, as for every module, and supplies the Cari account port,
/// the Settings provider, the optional Product eligibility port and the central authority. The
/// shell capability provider is registered by the host once the Sales names are in the catalogue.
/// </summary>
public static class SalesModuleExtensions
{
    public static IServiceCollection AddSalesModule(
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

        services.AddDbContext<SalesDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(
                connectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SalesDbContext.Schema));
            configureDbContext?.Invoke(serviceProvider, options);
        });
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<SalesStore>();
        services.AddScoped<ISalesOfficialInvoiceCancellationStoreV1>(p => p.GetRequiredService<SalesStore>());
        services.TryAddScoped<ISalesOfficialCancellationEvidenceReadPortV1, DeclaredSalesOfficialCancellationEvidenceReadPortV1>();
        services.AddScoped<ISalesOfficialCancellationDeclarationStoreV1>(provider => provider.GetRequiredService<SalesStore>());
        services.AddScoped<ISalesOfficialInvoiceCancellationServiceV1, SalesOfficialInvoiceCancellationServiceV1>();
        services.AddScoped<ISalesOfficialCancellationDeclarationServiceV1, SalesOfficialInvoiceCancellationServiceV1>();
        services.AddScoped<ISalesOrderDraftStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<ISalesOrderInvoicedQuantityReadPortV1, SalesOrderInvoicedQuantityReadPortV1>();
        services.AddScoped<ISalesFinalizedInvoiceIdentityReadPortV1, SalesFinalizedInvoiceIdentityReadPortV1>();
        // API-20 / API-21: the sales request store is the same Sales store (one context, one attempt table).
        services.AddScoped<ISalesRequestStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        // API-22…24: the sales quote store is the same Sales store (the conversion writes the order in the quote's one save).
        services.AddScoped<ISalesQuoteStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        // API-41 / API-42: the read-only report queries are the same Sales store (one company-filtered context).
        services.AddScoped<ISalesReportReadStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        // The draft use cases (Sales API slice). The host supplies the Cari account port, the Settings
        // provider, the optional Product eligibility port and the central authority; the shell
        // capability provider is registered by the host once the Sales names are in the catalogue.
        services.TryAddSingleton(new SalesDraftServiceBindings());
        // C5 / S16 / S29 / S31 / A11: the shipment request and bağlantı re-checks and the same-transaction
        // share releases are composed in the host (both stores are this Sales store, registered below).
        services.AddScoped(sp => CreateDraftService(sp).WithRequestApprovalSafety().WithQuoteApprovalSafety().WithPriceFloorApprovalSafety().WithDiscountApprovalSafety().WithOverDeliveryRequestApprovalSafety().WithRemainderDecisionSafety()
            .WithRevisionRequestFit(sp.GetRequiredService<ISalesShipmentRequestStore>(), sp.GetRequiredService<ISalesContractCommitmentStore>())
            // Decision 1A: the risk check's cash notice reads the payment gate's working-terms source (host composed; absent = none).
            .WithCashTermsNotice(sp.GetService<ISalesCashTermsSourceV1>())
            // inceleme (Soru 12): without the Logistics caller of the payment gate a converted order's vehicle holds at risk.
            .WithCashShipmentGateCalled(sp.GetService<SalesCashShipmentGateCallerV1>() is not null)
            // inceleme: the conversion to cash takes every line's F-017 lock before its vehicle reading.
            .WithOrderLineLocks(sp.GetService<GoymenERP.BuildingBlocks.Concurrency.ISalesOrderLineSerializationLockBinderV1>()));
        services.AddScoped<ISalesDraftService>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        // API-20 / API-21: the request use cases share the draft service's fence and owner reads (one scoped instance).
        services.AddScoped<ISalesRequestService>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<ISalesRequestDecisionReadV1>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<ISalesQuoteService>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<ISalesQuoteConversionDecisionReadV1>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<ISalesPriceFloorDecisionReadV1>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<ISalesDiscountDecisionReadV1>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<ISalesOverDeliveryRequestDecisionReadV1>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<ISalesRemainderDecisionReadV1>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        // WP13 / SAT-D471: the signed approval performs the customer acceptance through the SAME draft command.
        services.AddScoped<ISalesOrderCustomerAcceptanceWithSignedApprovalV1>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        // API-41 / API-42: the Sales reports share the draft service's fence, measurement basis and price-read decision.
        services.AddScoped<ISalesReportService>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        // MOD-03 → Sales: the order's tax reads share the draft service's fence and price-read decision.
        services.AddScoped<ISalesDraftTaxService>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        // MOD-07: the sales order PDF's price facts share the draft service's fence and its price-read decision.
        services.AddScoped<ISalesOrderPrintReadServiceV1>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<ISalesOrderDraftPendingApprovalReadServiceV1,
            SalesOrderDraftPendingApprovalReadServiceV1>();
        services.AddScoped<SalesOrderWorkDecisionReadV1>();
        // WP-A3a: Sales owner READ tools over the owner's own measured reads (registration only; Ai:AllowedTools stays
        // empty, so the catalog admits none).
        services.AddScoped<IAiOwnerToolV1, SalesPendingApprovalsAiTool>();
        services.AddScoped<IAiOwnerToolV1, SalesQuoteStatusAiTool>();
        services.AddScoped<IAiOwnerToolV1, SalesOrderStatusAiTool>();
        // W1-A (AI-D31, AI-D32): the read-only Work inbox sources over Sales's own pending exception approvals.
        services.AddScoped<ISalesWorkInboxStoreV1, SalesWorkInboxStoreV1>();
        services.AddScoped<IWorkInboxSourceV1, SalesPriceFloorExceptionWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, SalesDiscountExceptionWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, SalesRiskExceptionWorkInboxSourceV1>();
        // WP4: the remaining Sales approval kinds in the one Work inbox.
        services.AddScoped<ISalesWorkInboxApprovalStoreV1, SalesWorkInboxApprovalStoreV1>();
        services.AddScoped<IWorkInboxSourceV1, SalesRequestWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, SalesInvoiceWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, SalesSubcontractInvoiceWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, SalesCustomerReturnWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, SalesContractDiscountWorkInboxSourceV1>();
        // SAT-D475 / SAT-D476: the request-based kinds (an expired quote or an over-delivery waits only through its request).
        services.AddScoped<IWorkInboxSourceV1, SalesQuoteConversionRequestWorkInboxSourceV1>();
        services.AddScoped<IWorkInboxSourceV1, SalesOverDeliveryRequestWorkInboxSourceV1>();
        // SALES-A1: the Sales-owned line reference port (Business 5737989917 = B) for the allocation
        // and loading consumers, over the same company-filtered store. Registered here, in the module
        // (no host file), so that a consumer module reads Sales only through this port.
        services.AddScoped<ISalesOrderLineReferencePortV1, SalesOrderLineReferencePort>();
        // WP14 (YOL-D29): order lines by promised day for the OTIF report; no authority, creates nothing.
        services.AddScoped<ISalesOrderPromiseReadPortV1, SalesOrderPromiseReadPort>();
        // KLN-D126: the company's customer returns by customer document date for the read-only report; no authority, creates nothing.
        services.AddScoped<ISalesCustomerReturnReportReadPortV1, SalesCustomerReturnReportReadPort>();
        services.AddScoped<ISalesOrderCostRateSourceReadPortV1, SalesOrderCostRateSourceReadPortV1>();
        // S-3 / SAT-D175 (EK25): the Sales-owned subcontract service order read port for the Production consumer (URT-D22), over
        // the same company-filtered store; the Production lane binds its consumer to it.
        services.AddScoped<ISalesSubcontractServiceOrderReadPortV1, SalesSubcontractServiceOrderReadPort>();
        // API-30 / API-31: the read-only dispatch list and invoice candidates over the Logistics dispatch owner's ports
        // (registered by that module), the Sales store's own order references and the Cari party display (host adapter).
        services.TryAddSingleton(new SalesDispatchReadBindings());
        services.AddScoped<ISalesOrderDispatchReferenceReader, SalesOrderDispatchReferenceReader>();
        services.AddScoped<ISalesLineResponsibleReadPortV1, SalesLineResponsibleReadPort>();
        services.AddScoped<ISalesDispatchReadService>(CreateDispatchReadService);
        // SAT-S13: the same read service answers one note's weighing difference (the Logistics owner's read through the host adapter).
        services.AddScoped<ISalesDispatchWeighingDifferenceReadService>(CreateDispatchReadService);
        // S5 API-32 (Fatura çekirdeği 1): the invoice draft over the Sales store, the Logistics shares and the Settings rate.
        // AG-006: whose document an invoice, a return or a dispatch note's order is (reads only).
        services.AddScoped<ISalesDocumentVisibilityStoreV1, SalesDocumentVisibilityStoreV1>();
        services.AddScoped<ISalesInvoiceStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<ISalesInvoiceService>(CreateInvoiceService);
        // F2 (SAT-D309/D312, LOJ-D9/D12): the subcontract service invoice draft over the Sales store; the delivery weighing read is
        // the host's adapter of the Logistics owner's net-weight port. Without it the create is 503, never an assumed quantity.
        services.AddScoped<ISalesSubcontractServiceInvoiceStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<ISalesSubcontractServiceInvoiceService>(CreateInvoiceService);
        services.AddScoped<ISalesSubcontractInvoiceLifecycleStoreV1>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<ISalesSubcontractInvoiceLifecycleServiceV1>(CreateInvoiceService);
        services.AddScoped<ISalesSubcontractInvoiceListStoreV1>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<ISalesSubcontractInvoiceListServiceV1>(CreateInvoiceService);
        // API-35 (SAT-D229): the tolerance policy defaults to the decided 0.05 TL; the Ayarlar link is deferred (SAT-D209). The official
        // invoice read port is the Finance owner's and Finance's AddFinanceServices registers it (FIN-S6, SAT-S1); Sales never registers a
        // default, so a host without Finance answers the match with 503, never an assumed document.
        services.TryAddSingleton(new SalesInvoiceMatchTolerancePolicy());
        services.TryAddSingleton<ISalesInvoiceDiagnosticsV1>(serviceProvider => new SalesInvoiceDiagnostics(
            serviceProvider.GetService<ILoggerFactory>()?.CreateLogger<SalesInvoiceDiagnostics>()));
        // API-37 (Kontrol Merkezi): the read-only follow-up list over the invoice store and the Logistics shares.
        services.TryAddSingleton(new SalesControlCenterPolicy());
        services.AddScoped<ISalesControlCenterService>(CreateControlCenterService);
        // API-07 (SAT-D153…D162): the single-shipment risk exception over the Sales store, and its versioned read port for the
        // Logistics shipment gate (the consumer binds to it later; no Logistics port is composed here, SAT-D209).
        services.AddScoped<ISalesRiskExceptionStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        // EK56 SAT-D284: the request's within-limit refusal reads the same deterministic risk evaluation as the S-04 risk check.
        services.AddScoped<ISalesOrderRiskOutcomeSource>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<SalesRiskExceptionService>(CreateRiskExceptionService);
        services.AddScoped<ISalesRiskExceptionService>(p => p.GetRequiredService<SalesRiskExceptionService>());
        services.AddScoped<ISalesRiskExceptionDecisionReadV1>(p => p.GetRequiredService<SalesRiskExceptionService>());
        services.AddScoped<ISalesShipmentRiskExceptionReadPortV1, SalesShipmentRiskExceptionReadPort>();
        // LOJ-D19 (SAT-D285): the usage mirror of the Logistics definite-shipment events over the Sales store, and its inbox
        // consumer. The host hands the consumer to the Work dispatcher (SAT-S10, AddSalesRiskExceptionUsageInbox) after the Logistics
        // outbox source; this module does not reference Work's infrastructure. The dispatcher itself stays off (a human gate).
        services.AddScoped<ISalesRiskExceptionUsageStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<SalesLogisticsShipmentInboxConsumer>();
        // F-018 / plan S2 (FNS-D30, SAT-D310): the shipment risk gate read for the Logistics gate — the same deterministic risk
        // evaluation as a company-scoped system read, with the shipment's risk exception embedded. Read-only; amount-free.
        services.AddScoped<ISalesShipmentRiskGateSource>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<ISalesShipmentRiskGateReadPortV1, SalesShipmentRiskGateReadPort>();
        // YOL-D143 / S-22 (H-8): the report centre's shipment report read — API-41's own open-order computation as a company-scoped
        // system read of the whole company. Read-only; the report centre measures its own names.
        services.AddScoped<ISalesShipmentReportReadPortV1>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        // KT-16 / SAT-D545: the Sales-owned "credited?" read Logistics' returned-goods list consumes (adapted by the host).
        services.AddScoped<ISalesCustomerReturnCreditReadPortV1, SalesCustomerReturnCreditReadPort>();
        // WP4 (SAT-D475 / SAT-D476): the approval requests — store, service and the Logistics over-delivery gate port.
        services.AddScoped<ISalesApprovalRequestStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<ISalesApprovalRequestService>(serviceProvider => serviceProvider.GetRequiredService<SalesDraftService>());
        services.AddScoped<ISalesOverDeliveryGatePortV1, SalesOverDeliveryGatePort>();
        // API-40 (SAT-D288…SAT-D294): the customer return invoice over the Sales store and the invoice store. The Finance reversal
        // port is the Finance owner's and is NOT composed here: without it the finalisation is 503 before any read (SAT-D294).
        services.AddScoped<ISalesCustomerReturnStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<SalesCustomerReturnService>(CreateCustomerReturnService);
        services.AddScoped<ISalesCustomerReturnService>(serviceProvider => serviceProvider.GetRequiredService<SalesCustomerReturnService>());
        services.AddScoped<ISalesCustomerReturnDecisionReadV1>(serviceProvider => serviceProvider.GetRequiredService<SalesCustomerReturnService>());
        services.AddScoped<ISalesCustomerReturnStockStatusServiceV1>(serviceProvider => serviceProvider.GetRequiredService<SalesCustomerReturnService>());
        // S-11 (SAT-D28, NS-13, SAT-D346): the sales contract over the Sales store. The discount limit source is the Settings
        // owner's and is NOT composed here: without it no limit is defined and every discount goes to approval (SAT-D346).
        services.AddScoped<ISalesContractStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<SalesContractService>(CreateContractService);
        services.AddScoped<ISalesContractService>(serviceProvider => serviceProvider.GetRequiredService<SalesContractService>());
        services.AddScoped<ISalesContractDiscountDecisionReadV1>(serviceProvider => serviceProvider.GetRequiredService<SalesContractService>());
        // WP13 (YOL-D11): the order's signed approval records over the Sales store. The Document Vault port is the host's (Api) and
        // is NOT composed here: without it a record is 503 before anything is written (fail-closed).
        services.AddScoped<ISalesOrderSignedApprovalStore>(serviceProvider => serviceProvider.GetRequiredService<SalesStore>());
        services.AddScoped<ISalesOrderSignedApprovalServiceV1>(CreateSignedApprovalService);
        // AG-079 / AG-108 / AG-109: the bağlantı and shipment request services, stores and read ports.
        services.AddSalesContractCommitmentsAndShipmentRequests();
        // Peşin sevk ödeme kapısı: the participant factory Logistics enlists (its sources come from the host; uncomposed = off).
        services.AddScoped<ISalesShipmentPaymentParticipantFactoryV1, SalesShipmentPaymentParticipantFactory>();
        // S10: the read of what cash shipments hold on an account (the refund check's Sales side).
        services.AddScoped<ISalesShipmentCashUseReadV1, SalesShipmentCashUseRead>();
        return services;
    }

    // Named for the same architecture guard as the factories below: the company context is resolved, never registered.
    // A missing Document Vault port stays null: a record fails closed (503), never a guessed document.
    private static SalesOrderSignedApprovalService CreateSignedApprovalService(IServiceProvider serviceProvider) =>
        new SalesOrderSignedApprovalService(
            serviceProvider.GetRequiredService<ICompanyContext>(),
            serviceProvider.GetRequiredService<ICurrentUser>(),
            serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
            serviceProvider.GetRequiredService<ICorrelationContext>(),
            serviceProvider.GetRequiredService<ISalesOrderSignedApprovalStore>(),
            serviceProvider.GetRequiredService<TimeProvider>(),
            serviceProvider.GetService<ISalesOrderSignedApprovalDocumentPortV1>(),
            serviceProvider.GetService<ISalesOrderCustomerAcceptanceWithSignedApprovalV1>());

    // Named for the same architecture guard as the factories below: the company context is resolved, never registered.
    // A missing discount limit source stays null: "sınır tanımlı değil", every discount goes to approval (SAT-D346).
    private static SalesContractService CreateContractService(IServiceProvider serviceProvider) => new SalesContractService(
        serviceProvider.GetRequiredService<ICompanyContext>(),
        serviceProvider.GetRequiredService<ICurrentUser>(),
        serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
        serviceProvider.GetRequiredService<ICorrelationContext>(),
        serviceProvider.GetRequiredService<ISalesContractStore>(),
        serviceProvider.GetRequiredService<ISalesPartyAccountPortV1>(),
        serviceProvider.GetRequiredService<ISettingsPrerequisiteProvider>(),
        serviceProvider.GetRequiredService<TimeProvider>(),
        serviceProvider.GetService<ISalesContractDiscountLimitSourceV1>()).WithContractDiscountDecisionSafety();

    // Named for the same architecture guard as the factories below: the company context is resolved, never registered.
    // A missing Finance port stays null: the finalisation fails closed, never a silent admission.
    private static SalesCustomerReturnService CreateCustomerReturnService(IServiceProvider serviceProvider) => new SalesCustomerReturnService(
        serviceProvider.GetRequiredService<ICompanyContext>(),
        serviceProvider.GetRequiredService<ICurrentUser>(),
        serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
        serviceProvider.GetRequiredService<ICorrelationContext>(),
        serviceProvider.GetRequiredService<ISalesCustomerReturnStore>(),
        serviceProvider.GetRequiredService<ISalesInvoiceStore>(),
        serviceProvider.GetRequiredService<TimeProvider>(),
        serviceProvider.GetService<ISalesCustomerReturnFinancePortV1>(),
        serviceProvider.GetRequiredService<ISalesDocumentVisibilityStoreV1>(),
        stockStatus: serviceProvider.GetService<ISalesReturnStockStatusReadPortV1>(),
        acceptedReturns: serviceProvider.GetService<ISalesAcceptedReturnReadPortV1>()).WithCustomerReturnDecisionSafety()
        .WithPartyDisplays(serviceProvider.GetService<ISalesPartyDisplaySourceV1>())
        // KT-16: Finance's refusal record (unbound until Finance 52702: the closure stays 503) and the physical arrival (unbound: "Bilinmiyor").
        .WithFinanceRefusals(serviceProvider.GetService<ISalesCustomerReturnFinanceRefusalSourceV1>())
        .WithPhysicalReceipts(serviceProvider.GetService<ISalesCustomerReturnPhysicalReceiptSourceV1>());

    // Named for the same architecture guard as the factories below: the company context is resolved, never registered.
    private static SalesRiskExceptionService CreateRiskExceptionService(IServiceProvider serviceProvider) => new SalesRiskExceptionService(
        serviceProvider.GetRequiredService<ICompanyContext>(),
        serviceProvider.GetRequiredService<ICurrentUser>(),
        serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
        serviceProvider.GetRequiredService<ICorrelationContext>(),
        serviceProvider.GetRequiredService<ISalesRiskExceptionStore>(),
        serviceProvider.GetRequiredService<ISalesOrderDraftStore>(),
        serviceProvider.GetRequiredService<TimeProvider>(),
        serviceProvider.GetRequiredService<ISalesOrderRiskOutcomeSource>()).WithRiskExceptionDecisionSafety()
        // Decision 1A: the payment gate's working-terms source (host composed; absent = today's behaviour).
        .WithCashTermsRefusal(serviceProvider.GetService<ISalesCashTermsSourceV1>());

    // Named for the same architecture guard as the factories below: the company context is resolved, never registered.
    // A missing Logistics port stays null: the overdue check answers Unavailable, never a silent zero.
    private static SalesControlCenterService CreateControlCenterService(IServiceProvider serviceProvider) => new SalesControlCenterService(
        serviceProvider.GetRequiredService<ICompanyContext>(),
        serviceProvider.GetRequiredService<ICurrentUser>(),
        serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
        serviceProvider.GetRequiredService<ISalesInvoiceStore>(),
        serviceProvider.GetRequiredService<SalesControlCenterPolicy>(),
        serviceProvider.GetRequiredService<TimeProvider>(),
        serviceProvider.GetService<ISalesInvoiceableShipmentReadPortV1>(),
        serviceProvider.GetRequiredService<ISalesDocumentVisibilityStoreV1>());

    // Named for the same architecture guard as the factories below: the company context is resolved, never registered.
    private static SalesInvoiceService CreateInvoiceService(IServiceProvider serviceProvider) => new SalesInvoiceService(
        serviceProvider.GetRequiredService<ICompanyContext>(),
        serviceProvider.GetRequiredService<ICurrentUser>(),
        serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
        serviceProvider.GetRequiredService<ICorrelationContext>(),
        serviceProvider.GetRequiredService<ISalesInvoiceStore>(),
        serviceProvider.GetRequiredService<ISalesOrderDraftStore>(),
        serviceProvider.GetRequiredService<ISettingsPrerequisiteProvider>(),
        serviceProvider.GetRequiredService<TimeProvider>(),
        serviceProvider.GetService<ISalesInvoiceableShipmentReadPortV1>(),
        serviceProvider.GetService<ISettingsExchangeRateResolverV1>(),
        serviceProvider.GetService<ISalesOfficialInvoiceReadPortV1>(),
        serviceProvider.GetRequiredService<SalesInvoiceMatchTolerancePolicy>(),
        serviceProvider.GetService<ISalesFinanceAdmissionPortV1>(),
        serviceProvider.GetService<ISalesInvoiceDiagnosticsV1>(),
        serviceProvider.GetService<ISalesSubcontractServiceInvoiceStore>(),
        serviceProvider.GetService<ISalesSubcontractDeliveryWeighingReadPortV1>(),
        // SAT-S13 (SAT-D389 / SAT-D319 (6)): absent, every share waits with weighing_difference_unavailable — never invoiced unread.
        serviceProvider.GetService<ISalesDispatchWeighingDifferenceReadPortV1>(),
        serviceProvider.GetService<ISalesSubcontractInvoiceLifecycleStoreV1>(),
        serviceProvider.GetService<ISalesSubcontractInvoiceListStoreV1>(),
        serviceProvider.GetRequiredService<ISalesDocumentVisibilityStoreV1>(),
        partyCountry: serviceProvider.GetService<ISalesPartyCountryReadPortV1>())
        // D list finding: the list's customer names (Cari, host composed; absent = named by identity).
        .WithPartyDisplays(serviceProvider.GetService<ISalesPartyDisplaySourceV1>());

    // Named for the same architecture guard as the draft service factory below: the company context is resolved, never registered.
    // A missing owner port (Logistics or Cari not composed) stays null and the read answers 503, never an empty list.
    private static SalesDispatchReadService CreateDispatchReadService(IServiceProvider serviceProvider) => new SalesDispatchReadService(
        serviceProvider.GetRequiredService<ICompanyContext>(),
        serviceProvider.GetRequiredService<ICurrentUser>(),
        serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
        serviceProvider.GetRequiredService<SalesDispatchReadBindings>(),
        serviceProvider.GetRequiredService<ISalesOrderDispatchReferenceReader>(),
        serviceProvider.GetService<ISalesPartyDisplaySourceV1>(),
        serviceProvider.GetService<ISalesDispatchNoteReadPortV1>(),
        serviceProvider.GetService<ISalesInvoiceableShipmentReadPortV1>(),
        // SAT-D90 / SAT-D101: the Settings rate-day port for the invoice-group rate (absent: unresolved, never a guess).
        serviceProvider.GetService<ISettingsExchangeRateResolverV1>(),
        // SAT-S13: the weighing-difference seam (absent: 503, never a zero).
                serviceProvider.GetService<ISalesDispatchWeighingDifferenceReadPortV1>(),
                serviceProvider.GetService<ISalesOrderDraftStore>(),
                serviceProvider.GetService<ISalesInvoiceStore>(),
                serviceProvider.GetRequiredService<ISalesDocumentVisibilityStoreV1>());

    // Built in a named factory so that no registration statement of this module names the company
    // context: the host's scoped ICompanyContext is resolved here, never registered (architecture guard).
    private static SalesDraftService CreateDraftService(IServiceProvider serviceProvider) => new SalesDraftService(
        serviceProvider.GetRequiredService<ICompanyContext>(),
        serviceProvider.GetRequiredService<ICurrentUser>(),
        serviceProvider.GetRequiredService<IErpAuthorityRevalidationService>(),
        serviceProvider.GetRequiredService<IActiveRoleCodeReader>(),
        serviceProvider.GetRequiredService<ICorrelationContext>(),
        serviceProvider.GetRequiredService<ISalesPartyAccountPortV1>(),
        serviceProvider.GetRequiredService<ISettingsPrerequisiteProvider>(),
        serviceProvider.GetService<IProductSalesEligibilityV1>(),
        serviceProvider.GetRequiredService<ISalesOrderDraftStore>(),
        serviceProvider.GetRequiredService<SalesDraftServiceBindings>(),
        serviceProvider.GetRequiredService<TimeProvider>(),
        // SALES-A2a: the Cari contact-information port is the host's registration (central); until it is
        // registered a draft naming a delivery address or contact is 503, never stored unvalidated.
        serviceProvider.GetService<ISalesPartyContactInformationPortV1>(),
        // AT-024: the delivery owner's read port, registered by that owner's module (Logistics); until it is, the
        // delivered / remaining read is 503, never an assumed zero.
        serviceProvider.GetService<ISalesOrderDeliveryReadPortV1>(),
        // DEC-SAL-005: the impact owners' read ports, registered by those owners' modules (Inventory: active allocations;
        // Logistics: loading-instruction lines); until one is, its category of the cancellation preview is unreadable and a
        // cancellation is refused, never decided on an assumed zero.
        serviceProvider.GetService<ISalesOrderAllocationReadPortV1>(),
        serviceProvider.GetService<ISalesOrderLoadingReadPortV1>(),
        // AT-018 / AT-021 / MOD-02: the Product price tier chain (SAT-D9), registered by the Product owner's
        // AddProductPriceLists; until it is, a list-price reference is 503, never an assumed "no price".
        serviceProvider.GetService<IProductQuantityPriceReferenceReaderV2>(),
        // SAT-D8 / API-10: the customer-return owner's read port, registered by that owner's module (Logistics); until it
        // is, the order's approved-returns read is 503, never an assumed "nothing returned".
        serviceProvider.GetService<ISalesOrderCustomerReturnReadPortV1>(),
        // API-20 / API-21: the sales request store (this module's own).
        serviceProvider.GetRequiredService<ISalesRequestStore>(),
        // API-22…24: the sales quote store (this module's own).
        serviceProvider.GetRequiredService<ISalesQuoteStore>(),
        // DEC-SAL-001 / API-08 (SAT-D5): the Settings Sales policy port, registered by the host from the Settings owner;
        // until it is, the realization axis is "PolicyUnavailable", never a default tolerance. SAT-D2 / API-12 reads the
        // discount limits through the same port.
        serviceProvider.GetService<ISettingsSalesPolicyProviderV1>(),
        // SAT-D2 / SAT-D34 / SAT-D63: the actor's discount limit groups (the person → group bindings, the Settings owner's
        // record, composed by the host). Without groups no limit is defined: every line below its list price goes to approval;
        // with groups but no Settings source, such a line is 503, never checked against a guessed limit.
        serviceProvider.GetService<ISalesDiscountLimitGroupSourceV1>(),
        // MOD-01 / API-06: the customer-finance owner's risk-input port, registered by that owner's module (Finance); until it
        // is, open receivables, the credit limit and collateral are "Unavailable" and the risk check is never "Within".
        serviceProvider.GetService<ISalesPartyRiskReadPortV1>(),
        // SAT-D25 / SAT-D39: the Settings quote policy port (loss reason list, default validity), registered by the host from the
        // Settings owner; until it is, a loss is 503 (never a guessed reason) and no validity is suggested (503 on the read).
        serviceProvider.GetService<ISettingsSalesQuotePolicyProviderV1>(),
        // API-04 / SAT-D27: the Identity user directory adapters (the host's central registrations) — the sales owner's display
        // and eligibility; until they are, a sales-owner change is 503, never an unverified person.
        serviceProvider.GetService<ISalesUserDisplaySourceV1>(),
        serviceProvider.GetService<ISalesOwnerCandidateSourceV1>(),
        // API-41 / API-42: the report queries (this module's own store).
        serviceProvider.GetRequiredService<ISalesReportReadStore>(),
        // API-41 / API-42: the Cari party display (host adapter, registered centrally); until it is, a report naming a customer is
        // 503, never a guessed name.
        serviceProvider.GetService<ISalesPartyDisplaySourceV1>(),
        // MOD-03 → Sales (SAT-D93/D139/D140): the Settings line tax port, registered by the Settings owner's module; until it is,
        // a create stores no tax snapshot ("kaynak yok") and a command naming a tax choice is 503, never a guessed rate.
        serviceProvider.GetService<ISettingsLineTaxResolverV1>(),
        // SAT-D181 (EK26): the Settings VAT rate / withholding ratio lists a line change picks from (empty until entered).
        serviceProvider.GetService<ISettingsTaxRateListReaderV1>(),
        // SAT-D47 / DEC-FIN-010: the Settings rate-day port (the exchange-rate record), registered by the Settings owner's module;
        // until it is, a foreign-currency risk amount stays "exchange_rate_unavailable", never converted with a guessed rate.
        serviceProvider.GetService<ISettingsExchangeRateResolverV1>(),
        // SAT-D176 (EK25): the Product owner's item type of the shared product card (SAT-D149), registered by the Product owner;
        // until it is, a subcontract service order is 503, never a line assumed to be a service.
        serviceProvider.GetService<IProductItemTypeReaderV1>(),
        // SAT-D175 (EK25): the Production / customer-goods binding of a subcontract service order (host adapter, the Production
        // lane's); until it is composed, the customer of such an order does not change (503, fail-closed).
        serviceProvider.GetService<ISalesSubcontractOrderBindingReadPortV1>(),
        // SAT-D32: the source (MOD-05), invoicing (S5) and financial-closure (MOD-04) axes; nothing registers it on main, so they
        // stay "NoSource" and "kapanmaya hazır" stays false (the user closure is 409), never an assumed complete axis.
        serviceProvider.GetService<ISalesOrderOwnerAxesSourceV1>(),
        // S-1 / MOD-03 (DEC-SAL-005, No 30 / SAT-D12): the supply owners' linked-supply adapters (Production U2-b / API-16,
        // Purchasing MOD-03), one per supply kind; the host registers Purchasing's (#998) and Production's (#1085).
        serviceProvider.GetServices<ISalesOrderLinkedSupplyReadPortV1>(),
        // SAT-D219 (EK38): the declarations of the supply owners that RECORD links to Sales order lines (Purchasing #998, Production #1085): a recorded kind
        // without an adapter is Unreadable, and only a kind nobody records is "no source".
        serviceProvider.GetServices<ISalesOrderLinkedSupplyRecorderV1>(),
        // API-06 / plan S0 (DEC-FIN-007 second stage): Sales' own invoice records (which shares a FINALIZED invoice took) and the
        // Logistics owner's posted shipment shares; without the latter "shipped, not invoiced" is "Unavailable", never zero.
        serviceProvider.GetService<ISalesInvoiceStore>(),
        serviceProvider.GetService<ISalesInvoiceableShipmentReadPortV1>(),
        // F-017 STOK §5.1 (STK-S16): the allocation owner's read WITH its kind (Inventory: physical kg and future supply in the
        // purchase unit). Only the cancellation impact read asks it (the preview, the cancel, and the header revision's customer or
        // currency check); until it is registered that category is unreadable and the command is refused, never decided on an
        // assumed "no future allocation". Every other caller keeps V1 (physical).
        serviceProvider.GetService<ISalesOrderAllocationReadPortV2>(),
        // X1 (KLN-D28): the host participant that releases a cancelled order's future supply allocations through Inventory's
        // release port in the cancellation's own transaction. Until it is registered a future allocation keeps blocking the
        // cancellation (fail-closed); it is never released outside the Sales transaction.
        serviceProvider.GetService<ISalesOrderFutureAllocationReleaseParticipantV1>(),
        // SAT-D406 / SAT-D367: the risk remainder's plan quantity (issued, not yet shipped loading instructions), bound by the host to
        // the Logistics owner's read; until it is, the "approved, not shipped" remainder is "Unavailable", never an assumed zero.
        serviceProvider.GetService<ISalesOrderPlannedQuantityReadPortV1>(),
        // SAT-D268..274 / URT-D67: the Inventory owner's currency-proven company-wide cost read.
        // Missing evidence remains an unavailable margin snapshot; it never becomes zero cost.
        // SAT-S8 / KLN-D105: the accepted reduced revision uses the host's participant in the Sales transaction.
        futureDemandReduction: serviceProvider.GetService<ISalesOrderFutureDemandReductionParticipantV1>(),
        marginCosts: serviceProvider.GetService<ISalesMarginCostReadPortV1>(),
        invoicedQuantities: serviceProvider.GetService<ISalesOrderInvoicedQuantityReadPortV1>(),
        // SAT-D437 (AK-4): the Product owner's theoretical kg/unit read, pinned on piece lines at the internal approval. Absent, a
        // piece line's approval is refused (fail-closed); kilogram lines never read it.
        kilogramsPerUnitSource: serviceProvider.GetService<GoymenERP.Modules.Product.Application.Contracts.IProductTheoreticalKilogramsPerUnitReadPortV1>(),
        partyRiskV2: serviceProvider.GetService<ISalesPartyRiskReadPortV2>(),
        // S17: "Hazır miktar tahsisin kendi birimiyle
        // gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." The allocation owner's per-unit physical read (Inventory)
        // and the Settings unit codes for the order's "hazır"; until both are composed it is "Unavailable", never zero.
        readyAllocations: serviceProvider.GetService<ISalesOrderAllocationReadPortV3>(),
        unitIdentities: serviceProvider.GetService<ISettingsUnitIdentityCatalogV1>(),
        // URT-D113: the host participant that opens the production planner's decision for a cancelled order's linked production, in
        // the cancellation's own transaction. Until it is registered linked production keeps blocking the cancellation.
        productionDecisions: serviceProvider.GetService<ISalesOrderCancellationProductionDecisionParticipantV1>());

    /// <summary>Applies Sales's migrations. Its foreign keys need Organization's tables first.</summary>
    public static async Task InitializeSalesModuleAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SalesDbContext>();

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
