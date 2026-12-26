using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application.Inbox;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// Keeps an open dispatcher and a closed Accounting admission switch from losing vouchers. With
/// <c>Accounting:InvoiceJournal:InboxAdmissionEnabled</c> closed the consumers answer Unavailable; the dispatcher counts that as a failed
/// attempt, and after its last attempt it poisons the delivery and moves on. So while the switch is closed, a source that feeds one of
/// those consumers is not read at all: no delivery is attempted or recorded, the cursor stays, and the dispatcher logs and counts the
/// source as failed. Everything of that source waits, also for its other consumers, because the source has one cursor.
/// </summary>
internal static class AccountingAdmissionOutboxHold
{
    /// <summary>The sources of every consumer whose admission the switch decides.</summary>
    internal static IReadOnlySet<string> HeldSources { get; } = new[]
    {
        AccountingSalesInvoiceFinalizedInboxV1.Subscriptions,
        AccountingPurchaseInvoiceFinalizedInboxV1.Subscriptions,
        AccountingSalesReturnInvoiceFinalizedInboxV1.Subscriptions,
        AccountingSalesInvoiceCancelledInboxV1.Subscriptions,
        AccountingFinancePartyMovementInboxV1.Subscriptions,
        AccountingCompanyCardSpendInboxV1.Subscriptions,
        AccountingEmployeeExpenseInboxV1.Subscriptions,
        AccountingSupplierReturnInvoiceFinalizedInboxV1.Subscriptions,
    }.SelectMany(subscriptions => subscriptions).Select(subscription => subscription.SourceName).ToHashSet(StringComparer.Ordinal);

    /// <summary>Wraps the sources registered so far; call it after the last source that feeds Accounting.</summary>
    public static IServiceCollection HoldOutboxSourcesWhileAccountingAdmissionIsClosed(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        for (var index = 0; index < services.Count; index++)
        {
            if (services[index] is { IsKeyedService: false, ImplementationFactory: { } create } source
                && source.ServiceType == typeof(IOutboxSourceV1))
            {
                services[index] = new ServiceDescriptor(typeof(IOutboxSourceV1), provider =>
                {
                    var inner = (IOutboxSourceV1)create(provider);
                    return HeldSources.Contains(inner.SourceName)
                        ? new AccountingAdmissionHeldOutboxSource(inner,
                            provider.GetService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>())
                        : inner;
                }, source.Lifetime);
            }
        }

        return services;
    }
}

/// <summary>Reads the source only while the admission switch is open; an unknown switch counts as closed.</summary>
internal sealed class AccountingAdmissionHeldOutboxSource(
    IOutboxSourceV1 inner, IOptionsMonitor<AccountingInvoiceJournalHostOptions>? options) : IOutboxSourceV1
{
    public string SourceName => inner.SourceName;

    public Task<IReadOnlyList<OutboxMessageEnvelopeV1>> ReadAfterAsync(string? afterPosition, int maxCount, CancellationToken cancellationToken) =>
        options?.CurrentValue.InboxAdmissionEnabled == true
            ? inner.ReadAfterAsync(afterPosition, maxCount, cancellationToken)
            : throw new InvalidOperationException(
                $"Outbox source '{inner.SourceName}' is held: {AccountingInvoiceJournalHostOptions.SectionName}:"
                + $"{nameof(AccountingInvoiceJournalHostOptions.InboxAdmissionEnabled)} is closed while the dispatcher runs. "
                + "No event is delivered, counted as an attempt or skipped until it is opened.");
}
