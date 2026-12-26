using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// FIN-S13 (B-04): the host composition of Accounting's sales, purchase and customer return invoice journal consumers. It registers scoped
/// consumers; dispatcher subscriptions are composed separately after their owning source registrations. It also registers the
/// host-owned admission authority for the inbox caller. The authority is fail-closed: unless
/// <c>Accounting:InvoiceJournal:InboxAdmissionEnabled</c> is explicitly true it answers Unavailable for every caller, exactly like the
/// module default it replaces. Which permission measures a system admission is not decided (NEEDS-SINAN); turning the switch on is a
/// human decision, as is enabling the dispatcher (<c>Work:OutboxDispatcher:Enabled</c>). No permission, role or grant is added.
/// </summary>
internal static class AccountingInvoiceJournalHost
{
    public static IServiceCollection AddAccountingInvoiceJournal(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<AccountingInvoiceJournalHostOptions>()
            .Bind(configuration.GetSection(AccountingInvoiceJournalHostOptions.SectionName));
        services.AddScoped<AccountingSalesInvoiceFinalizedInboxConsumer>();
        services.AddScoped<AccountingPurchaseInvoiceFinalizedInboxConsumer>();
        services.AddScoped<AccountingSalesReturnInvoiceFinalizedInboxConsumer>();
        services.AddScoped<AccountingSalesInvoiceCancelledInboxConsumerV1>();
        services.AddScoped<AccountingFinancePartyMovementInboxConsumerV1>();
        services.AddScoped<AccountingCompanyCardSpendInboxConsumerV1>();
        services.AddScoped<AccountingEmployeeExpenseInboxConsumerV1>();
        services.AddScoped<AccountingSupplierReturnInvoiceFinalizedInboxConsumerV1>();
        // Replaces the module's fail-closed default (registered with TryAdd); with the switch off it answers the same.
        services.Replace(ServiceDescriptor.Scoped<IAccountingSourceDocumentAdmissionAuthorityV1, AccountingInvoiceJournalInboxAuthorityV1>());
        services.Replace(ServiceDescriptor.Scoped<IAccountingSourceInvoiceCancellationAuthorityV1, AccountingInvoiceJournalCancellationAuthorityV1>());
        return services;
    }
}

/// <summary>The existing off-by-default host switch admits only the cancellation consumer's own source kind.
/// The audit identity is not a grantable permission. This does not activate a dispatcher or authorize a journal reversal.</summary>
internal sealed class AccountingInvoiceJournalCancellationAuthorityV1(IOptionsMonitor<AccountingInvoiceJournalHostOptions> options)
    : IAccountingSourceInvoiceCancellationAuthorityV1
{
    public Task<AccountingSourceDocumentAuthorityAnswerV1> CheckAsync(Guid companyId, string actorId,
        string documentKind, Guid sourceDocumentId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(options.CurrentValue.InboxAdmissionEnabled && companyId != Guid.Empty && sourceDocumentId != Guid.Empty
            && actorId == AccountingSalesInvoiceCancelledInboxV1.ActorId && documentKind == AccountingSourceDocumentKindsV1.SalesInvoice
            ? new AccountingSourceDocumentAuthorityAnswerV1(AccountingSourceDocumentAuthorityDecisionV1.Allowed,
                AccountingSalesInvoiceCancelledInboxV1.ActorId, [])
            : AccountingSourceDocumentAuthorityAnswerV1.Unavailable);
    }
}

/// <summary>The host switch of the inbox caller's admission authority (off unless configured).</summary>
internal sealed class AccountingInvoiceJournalHostOptions
{
    public const string SectionName = "Accounting:InvoiceJournal";

    /// <summary>When false (the default) no caller is admitted: the port answers Unavailable, and the sources that feed the
    /// consumers are not read (<see cref="AccountingAdmissionOutboxHold"/>), so no delivery is used up.</summary>
    public bool InboxAdmissionEnabled { get; set; }
}

/// <summary>
/// The admission authority of the invoice journal consumers. It allows ONLY each consumer's own caller identity paired with
/// its own invoice kind, only for a resolved company and only while the host switch is on; every other caller stays Unavailable (no user
/// measurement is composed for the port yet). The audit permission field names the consumer, outside the grantable names.
/// </summary>
internal sealed class AccountingInvoiceJournalInboxAuthorityV1(IOptionsMonitor<AccountingInvoiceJournalHostOptions> options)
    : IAccountingSourceDocumentAdmissionAuthorityV1
{
    public Task<AccountingSourceDocumentAuthorityAnswerV1> CheckAsync(
        Guid companyId,
        string actorId,
        string documentKind,
        Guid sourceDocumentId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var auditPermission = (actorId, documentKind) switch
        {
            (AccountingSalesInvoiceFinalizedInboxV1.ActorId, AccountingSourceDocumentKindsV1.SalesInvoice) =>
                AccountingSalesInvoiceFinalizedInboxV1.AuditPermissionCode,
            (AccountingPurchaseInvoiceFinalizedInboxV1.ActorId, AccountingSourceDocumentKindsV1.PurchaseInvoice) =>
                AccountingPurchaseInvoiceFinalizedInboxV1.AuditPermissionCode,
            (AccountingSalesReturnInvoiceFinalizedInboxV1.ActorId, AccountingSourceDocumentKindsV1.SalesReturnInvoice) =>
                AccountingSalesReturnInvoiceFinalizedInboxV1.AuditPermissionCode,
            (AccountingFinancePartyMovementInboxV1.ActorId, _) when AccountingSourceDocumentKindsV1.IsFinanceMovement(documentKind)
                && documentKind != AccountingSourceDocumentKindsV1.CompanyCardSpend
                && documentKind != AccountingSourceDocumentKindsV1.RejectedExpenseReceivable
                && !AccountingSourceDocumentKindsV1.IsEmployeeDocument(documentKind) => AccountingFinancePartyMovementInboxV1.ActorId,
            (AccountingCompanyCardSpendInboxV1.ActorId, AccountingSourceDocumentKindsV1.CompanyCardSpend) => AccountingCompanyCardSpendInboxV1.ActorId,
            (AccountingEmployeeExpenseInboxV1.ActorId, _) when documentKind == AccountingSourceDocumentKindsV1.RejectedExpenseReceivable
                || AccountingSourceDocumentKindsV1.IsEmployeeDocument(documentKind) =>
                AccountingEmployeeExpenseInboxV1.ActorId,
            (AccountingSupplierReturnInvoiceFinalizedInboxV1.ActorId, AccountingSourceDocumentKindsV1.SupplierReturnInvoice) =>
                AccountingSupplierReturnInvoiceFinalizedInboxV1.ActorId,
            _ => null,
        };
        if (!options.CurrentValue.InboxAdmissionEnabled || companyId == Guid.Empty || sourceDocumentId == Guid.Empty
            || auditPermission is null)
        {
            return Task.FromResult(AccountingSourceDocumentAuthorityAnswerV1.Unavailable);
        }

        return Task.FromResult(new AccountingSourceDocumentAuthorityAnswerV1(
            AccountingSourceDocumentAuthorityDecisionV1.Allowed,
            auditPermission,
            []));
    }
}
