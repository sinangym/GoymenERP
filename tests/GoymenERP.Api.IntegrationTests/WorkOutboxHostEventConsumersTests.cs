using GoymenERP.Modules.Work.Infrastructure.Outbox;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-064: every event the host's sources declare and who asks for it, as the host registers them. An event without a consumer is
/// passed by for good once the dispatcher runs, so a change here is a decision to make before the dispatcher is enabled; the same
/// list is in the Work README. No SQL, no dispatch.
/// </summary>
public sealed class WorkOutboxHostEventConsumersTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    [Fact]
    public void Every_declared_event_has_exactly_the_reviewed_consumers()
    {
        var registry = factory.Services.GetRequiredService<WorkOutboxRegistry>();
        Assert.Empty(registry.Validate());
        var actual = registry.Sources.SelectMany(source => source.Publishes.Select(item => $"{source.SourceName}|{item.EventType}|{item.Version}|"
                + string.Join(",", registry.Consumers.Where(consumer => consumer.Subscriptions.Any(s => s.SourceName == source.SourceName
                    && s.EventType == item.EventType && s.Version == item.Version)).Select(consumer => consumer.ConsumerName).Order(StringComparer.Ordinal))))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.True(Reviewed.SequenceEqual(actual), "The host's list is now:\n" + string.Join('\n', actual));
    }

    private static readonly string[] Reviewed =
    [
        "accounting.cost-proposals|accounting.inventory-cost.proposal-stale.v1|1|work.accounting-cost-proposal-stale",
        "ai.scheduled-tasks|ai.scheduled-task.authority-stopped.v1|1|work.ai-scheduled-task-stopped",
        "finance.outbox.v1|finance.cash-exchange.book-value-approved.v1|1|accounting.finance-journal-source",
        "finance.outbox.v1|finance.cash-exchange.recorded.v1|1|accounting.finance-journal-source",
        "finance.outbox.v1|finance.cash-transfer.recorded.v1|1|accounting.finance-journal-source",
        "finance.outbox.v1|finance.credit-movement.recorded.v1|1|accounting.credit-movement-proposal",
        "finance.outbox.v1|finance.expense-payment.recorded.v1|1|accounting.finance-journal-source",
        "finance.outbox.v1|finance.expense-payment.rejection-reversed.v1|1|",
        "identity.company-setup|identity.company.first_admin_assigned.v1|1|organization.company-first-admin",
        "inventory.outbox.v1|inventory.future-allocation.released.v1|1|work.allocation-release-notification",
        "inventory.outbox.v1|inventory.manufacturing-cost-difference.proposed.v1|1|accounting.manufacturing-cost-difference",
        "inventory.outbox.v1|inventory.purchase-invoice-cost-difference.proposed.v1|1|accounting.inventory-cost-proposals",
        "logistics|logistics.definite-shipment.cancelled.v1|1|sales.risk-exception-usage",
        "logistics|logistics.definite-shipment.recorded.v1|1|sales.risk-exception-usage",
        "organization.company-setup|organization.company.opened.v1|1|identity.company-opened",
        "purchasing|purchasing.invoice.finalized.v1|1|accounting.purchase-invoice-journal,inventory.purchase-invoice-cost",
        "purchasing|purchasing.order-line.revived.v1|1|work.purchase-supply-revived-notification",
        "sales|sales.invoice.cancelled.v1|1|accounting.sales-invoice-cancellation",
        "sales|sales.invoice.finalized.v1|1|accounting.inventory-cost-proposals,accounting.invoice-journal",
        "sales|sales.return-invoice.finalized.v1|1|",
    ];
}
