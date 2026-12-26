using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Documents.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.DocumentsRuntime;

/// <summary>
/// ERP-000G / AT-065 host composition: the vault module with the audit interceptor (as every module), the owner link
/// ports the host adapts (the Cari party first; the Finance official sales invoice per #66 6860586175; B-26: the Finance
/// manual receipt, manual bank payment and customer instrument, the Manufacturing plan and order), and the
/// development object store and EICAR-only scanner ONLY in
/// Development/Testing. Everywhere else the module registers the server-directory store and the Windows Defender
/// scanner only when BOTH are configured (Documents:ObjectStore:RootPath, Documents:Scanner:Defender:ExecutablePath);
/// unconfigured, uploads and downloads answer 503; a partial or invalid configuration fails startup (DEC-DOC-009).
/// </summary>
public static class DocumentsRuntimeExtensions
{
    public static IServiceCollection AddDocumentsRuntime(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        services.AddScoped<IDocumentOwnerLinkPortV1, CounterpartyDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, InventoryDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, PurchasingDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, SalesDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, LogisticsDispatchDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, FinanceDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, FinanceManualReceiptDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, FinanceManualBankPaymentDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, FinanceCustomerInstrumentDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, FinanceBankStatementImportDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, FinanceExpenseClaimDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, ManufacturingPlanDocumentOwnerLinkPort>();
        services.AddScoped<IDocumentOwnerLinkPortV1, ManufacturingOrderDocumentOwnerLinkPort>();
        // WP13 (YOL-D11): the Sales signed approval checks its vault document through this host adapter (actor's own vault read).
        services.AddScoped<GoymenERP.Modules.Sales.Application.Contracts.ISalesOrderSignedApprovalDocumentPortV1, SalesOrderSignedApprovalDocumentPort>();
        services.AddScoped<PurchaseSupplierConfirmationDocumentBridge>();
        services.AddScoped<GoymenERP.Modules.Purchasing.Application.Contracts.IPurchaseInvoiceImportDraftProofV1,
            GoymenERP.Api.PurchasingRuntime.PurchaseInvoiceImportDraftProof>();
        services.AddScoped<GoymenERP.Modules.Purchasing.Application.Contracts.IPurchaseSupplierConfirmationProofV1>(sp => sp.GetRequiredService<PurchaseSupplierConfirmationDocumentBridge>());
        return services.AddDocumentsModule(
            configuration,
            (provider, options) => options.AddInterceptors(provider.GetRequiredService<AuditSaveChangesInterceptor>()),
            allowDevelopmentStorageAndScanner: environment.IsDevelopment() || environment.IsEnvironment("Testing"));
    }
}
