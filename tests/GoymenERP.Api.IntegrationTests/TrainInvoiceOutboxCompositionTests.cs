using GoymenERP.Api.Shell;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Api.FinanceRuntime;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Infrastructure.Outbox;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Work.Infrastructure;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed class TrainInvoiceOutboxCompositionTests
{
    /// <summary>
    /// AG-064: an event its source hands over but no module asks for stops that source and every event behind it.
    /// </summary>
    [Fact]
    public void Every_Inventory_event_handed_to_other_modules_is_declared_and_has_a_consumer()
    {
        var services = new ServiceCollection();
        services.AddTrainCompletionOwnerBindings();
        services.AddWorkOutboxDispatcher(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<WorkOutboxRegistry>();
        var asked = registry.Consumers.SelectMany(item => item.Subscriptions)
            .Where(item => item.SourceName == InventoryOutboxContractV1.SourceName).Select(item => item.EventType)
            .ToHashSet(StringComparer.Ordinal);
        var declared = Assert.Single(registry.Sources, item => item.SourceName == InventoryOutboxContractV1.SourceName).Publishes
            .Select(item => item.EventType).ToArray();

        Assert.All(declared, type => Assert.Contains(type, asked));
        Assert.Equal(InventoryOutboxContractV1.Publishes.Select(item => item.EventType).Order(StringComparer.Ordinal),
            declared.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_consumer_that_asks_the_Accounting_admission_switch_has_its_sources_held_while_it_is_closed()
    {
        var services = new ServiceCollection();
        services.AddTrainCompletionOwnerBindings();
        services.AddWorkOutboxDispatcher(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        // Found by what the consumer is built from, so a later consumer of these ports cannot be forgotten here.
        var gated = provider.GetRequiredService<WorkOutboxRegistry>().Consumers.Where(consumer => consumer.ImplementationType.GetConstructors()
            .SelectMany(constructor => constructor.GetParameters()).Any(parameter => parameter.ParameterType
                == typeof(IAccountingSourceDocumentAdmissionPortV1) || parameter.ParameterType == typeof(IAccountingSourceInvoiceCancellationPortV1))).ToArray();

        Assert.Equal(8, gated.Length);
        Assert.Equal(gated.SelectMany(consumer => consumer.Subscriptions).Select(item => item.SourceName).Distinct().Order(StringComparer.Ordinal),
            AccountingAdmissionOutboxHold.HeldSources.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_host_binds_actual_Sales_events_to_the_Accounting_consumer_without_starting_dispatch()
    {
        var services = new ServiceCollection();
        services.AddTrainCompletionOwnerBindings();
        services.AddWorkOutboxDispatcher(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        // Runs the real cross-registration validator, not a test substitute.
        Assert.NotNull(provider.GetRequiredService<IOptions<WorkOutboxRegistrationOptions>>().Value);
        var registry = provider.GetRequiredService<WorkOutboxRegistry>();
        var source = Assert.Single(registry.Sources, item => item.SourceName == AccountingSalesInvoiceFinalizedInboxV1.SourceName);
        Assert.Equal(typeof(SalesOutboxEventSourceV1), source.ImplementationType);
        var consumer = Assert.Single(registry.Consumers, item => item.ConsumerName == AccountingSalesInvoiceFinalizedInboxV1.ConsumerName);
        Assert.Equal(typeof(AccountingSalesInvoiceFinalizedInboxConsumer), consumer.ImplementationType);
        foreach (var subscription in consumer.Subscriptions)
            Assert.Contains(source.Publishes, item => item.EventType == subscription.EventType && item.Version == subscription.Version);
        var returnConsumer = Assert.Single(registry.Consumers,
            item => item.ConsumerName == AccountingSalesReturnInvoiceFinalizedInboxV1.ConsumerName);
        Assert.Equal(typeof(AccountingSalesReturnInvoiceFinalizedInboxConsumer), returnConsumer.ImplementationType);
        var returned = Assert.Single(returnConsumer.Subscriptions);
        Assert.Contains(source.Publishes, item => item.EventType == returned.EventType && item.Version == returned.Version);
        var cancellationConsumer = Assert.Single(registry.Consumers,
            item => item.ConsumerName == AccountingSalesInvoiceCancelledInboxV1.ConsumerName);
        Assert.Equal(typeof(AccountingSalesInvoiceCancelledInboxConsumerV1), cancellationConsumer.ImplementationType);
        foreach (var subscription in cancellationConsumer.Subscriptions)
            Assert.Contains(source.Publishes, item => item.EventType == subscription.EventType && item.Version == subscription.Version);
        var accountingCosts = Assert.Single(registry.Consumers,
            item => item.ConsumerName == AccountingInventoryCostInboxV1.ConsumerName);
        Assert.Equal(typeof(AccountingInventoryCostInboxConsumerV1), accountingCosts.ImplementationType);
        Assert.Equal(3, accountingCosts.Subscriptions.Count);
        foreach (var subscription in accountingCosts.Subscriptions)
        {
            var owner = Assert.Single(registry.Sources, item => item.SourceName == subscription.SourceName);
            Assert.Contains(owner.Publishes, item => item.EventType == subscription.EventType && item.Version == subscription.Version);
        }
        Assert.Equal(typeof(AccountingInventoryCostSourceReaderV1),
            Assert.Single(services, item => item.ServiceType == typeof(IAccountingInventoryCostSourceReaderV1)).ImplementationType);
        Assert.Equal(typeof(AccountingInventoryCostStoreV1),
            Assert.Single(services, item => item.ServiceType == typeof(IAccountingInventoryCostStoreV1)).ImplementationType);
        Assert.Equal(typeof(SalesFinalizedShipmentClaimReadPortV1),
            Assert.Single(services, item => item.ServiceType == typeof(ISalesFinalizedShipmentClaimReadPortV1)).ImplementationType);
        var purchaseCostConsumer = Assert.Single(registry.Consumers,
            item => item.ConsumerName == InventoryPurchaseInvoiceCostInboxV1.ConsumerName);
        Assert.Equal(typeof(InventoryPurchaseInvoiceCostInboxConsumerV1), purchaseCostConsumer.ImplementationType);
        var purchasing = Assert.Single(registry.Sources,
            item => item.SourceName == InventoryPurchaseInvoiceCostInboxV1.SourceName);
        // K-112: the purchase invoice and, for goods that were on the way, Inventory's own "due" event.
        Assert.Equal(2, purchaseCostConsumer.Subscriptions.Count);
        foreach (var subscription in purchaseCostConsumer.Subscriptions)
            Assert.Contains((subscription.SourceName == purchasing.SourceName ? purchasing
                    : Assert.Single(registry.Sources, item => item.SourceName == subscription.SourceName)).Publishes,
                item => item.EventType == subscription.EventType && item.Version == subscription.Version);
        var costStore = Assert.Single(services,
            item => item.ServiceType == typeof(IInventoryPurchaseInvoiceCostStoreV1));
        var manufacturingLineage = Assert.Single(services,
            item => item.ServiceType == typeof(IManufacturingAttributionLineageReaderV1));
        Assert.Equal(typeof(ManufacturingAttributionLineageReaderV1), manufacturingLineage.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, manufacturingLineage.Lifetime);
        var purchaseLineage = Assert.Single(services,
            item => item.ServiceType == typeof(IPurchaseFirstCostLineageReaderV1));
        Assert.Equal(typeof(PurchaseFirstCostLineageReaderV1), purchaseLineage.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, purchaseLineage.Lifetime);
        var postedPurchase = Assert.Single(services,
            item => item.ServiceType == typeof(IPostedPurchaseShipmentCostReaderV1));
        Assert.Equal(typeof(PurchasePostedCostAttributionStoreV1), postedPurchase.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, postedPurchase.Lifetime);
        Assert.Equal(typeof(InventoryPurchaseInvoiceCostStoreV1), costStore.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, costStore.Lifetime);
        var supplierReturnCost = Assert.Single(services,
            item => item.ServiceType == typeof(IPurchaseSupplierReturnInvoiceCostReadPortV1));
        Assert.Equal(typeof(PurchaseSupplierReturnInvoiceCostReadPort), supplierReturnCost.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, supplierReturnCost.Lifetime);
        var inventory = Assert.Single(registry.Sources,
            item => item.SourceName == InventoryOutboxContractV1.SourceName);
        Assert.Contains(inventory.Publishes,
            item => item.EventType == InventoryPurchaseInvoiceCostDifferenceV1.EventType && item.Version == 1);
        var finance = Assert.Single(registry.Sources, item => item.SourceName == FinanceFinancialMovementEventsV1.SourceName);
        Assert.Equal(typeof(FinanceCreditOutboxEventSourceV1), finance.ImplementationType);
        var financeConsumer = Assert.Single(registry.Consumers, item => item.ConsumerName == FinanceJournalSourceInboxV1.ConsumerName);
        Assert.Equal(typeof(FinanceJournalSourceInboxConsumerV1), financeConsumer.ImplementationType);
        Assert.Equal(4, financeConsumer.Subscriptions.Count);
        // AG-078/AG-080: every party movement, card and supplier return event is declared by its source and has its own consumer.
        foreach (var (name, type, count, owner) in new[]
        {
            (AccountingFinancePartyMovementInboxV1.ConsumerName, typeof(AccountingFinancePartyMovementInboxConsumerV1), 10, finance),
            (AccountingCompanyCardSpendInboxV1.ConsumerName, typeof(AccountingCompanyCardSpendInboxConsumerV1), 3, finance),
            (AccountingEmployeeExpenseInboxV1.ConsumerName, typeof(AccountingEmployeeExpenseInboxConsumerV1), 8, finance),
            (AccountingSupplierReturnInvoiceFinalizedInboxV1.ConsumerName, typeof(AccountingSupplierReturnInvoiceFinalizedInboxConsumerV1), 1, purchasing),
        })
        {
            var bound = Assert.Single(registry.Consumers, item => item.ConsumerName == name);
            Assert.Equal((type, count), (bound.ImplementationType, bound.Subscriptions.Count));
            Assert.All(bound.Subscriptions, subscription => Assert.Contains(owner.Publishes,
                item => item.EventType == subscription.EventType && item.Version == subscription.Version));
        }

        foreach (var subscription in financeConsumer.Subscriptions)
            Assert.Contains(finance.Publishes, item => item.EventType == subscription.EventType && item.Version == subscription.Version);
        Assert.Contains(finance.Publishes, item => item.EventType == CreditMovementProposalInboxV1.EventType);
        Assert.Equal(typeof(CashExchangeBookValueServiceV1),
            Assert.Single(services, item => item.ServiceType == typeof(ICashExchangeBookValueServiceV1)).ImplementationType);
        Assert.Equal(typeof(DocumentsCashExchangeBookValueEvidencePortV1),
            Assert.Single(services, item => item.ServiceType == typeof(ICashExchangeBookValueEvidencePortV1)).ImplementationType);
        Assert.DoesNotContain(services, item => item.ServiceType == typeof(IHostedService));
        Assert.DoesNotContain(services, item => item.ServiceType == typeof(WorkOutboxDispatcher));
    }
}
