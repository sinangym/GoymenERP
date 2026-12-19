using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Printing.Application.Contracts;
using GoymenERP.Modules.Printing.Infrastructure;
using GoymenERP.Modules.Printing.Infrastructure.Inbox;
using GoymenERP.Modules.Work.Infrastructure;

namespace GoymenERP.Api.PrintingRuntime;

/// <summary>
/// AG-112/AG-113 host composition: the print module with the audit interceptor (as every module), the Finance switch
/// (<see cref="FinanceReceiptAutoPrintOptionsV1"/>: <c>Finance:ReceiptAutoPrint:Enabled</c> default OFF and <c>…:Trigger</c> default None — OPEN-PRINT-03) and the inbox
/// consumer of Finance's dekont event. The development printer adapter only in Development/Testing; everywhere else the
/// fail-closed adapter (jobs fail visibly until a real printer adapter is approved — OPEN-PRINT-01).
/// <para>
/// NOT CALLED YET. It needs, in the same train step: the Finance outbox source to declare
/// <see cref="FinanceReceiptDocumentEventsV1.SubmittedForApproval"/> (v1) in <c>TrainCompletionHostComposition</c> — the
/// consumer's subscription is validated against it at start —, the print permission names in the central catalogue, the
/// migration and pins. The hand-off lists each line.
/// </para>
/// </summary>
public static class PrintingHostComposition
{
    public static IServiceCollection AddPrintingHost(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        // Switch off and trigger point None by default (OPEN-PRINT-03): no event, no automatic job until decided.
        services.AddFinanceReceiptAutoPrint(configuration);
        services.AddPrintingModule(
            configuration,
            (provider, options) => options.AddInterceptors(provider.GetRequiredService<AuditSaveChangesInterceptor>()),
            allowDevelopmentPrinter: environment.IsDevelopment() || environment.IsEnvironment("Testing"));
        services.AddScoped<IPrintDocumentVerificationPortV1, DocumentVaultPrintDocumentVerificationPortV1>();
        services.AddWorkInboxConsumer<AutomaticReceiptPrintInboxConsumerV1>(PrintingReceiptInboxContractV1.ConsumerName,
            PrintingReceiptInboxContractV1.Subscriptions.ToArray());
        return services;
    }
}
