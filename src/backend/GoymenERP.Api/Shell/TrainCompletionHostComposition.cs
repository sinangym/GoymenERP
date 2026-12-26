using GoymenERP.Api.FinanceRuntime;
using GoymenERP.Api.SettingsRuntime;
using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.InventoryRuntime;
using GoymenERP.Api.ProductRuntime;
using GoymenERP.Api.ManufacturingRuntime;
using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.AiKnowledge.Infrastructure.ScheduledTasks;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Outbox;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Infrastructure.Outbox;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.Shell;

/// <summary>W8 owner composition. Registration creates neither records nor grants and does not enable dispatch.</summary>
public static class TrainCompletionHostComposition
{
    public static IServiceCollection AddTrainCompletionOwnerBindings(this IServiceCollection services)
    {
        services.AddFinanceCreditLenderOwnerRead();
        services.AddFinanceCashExchangeSources();
        services.AddFinanceCashExchangeBookValuesV1();
        services.AddSettingsFinancePolicyRuntime();
        services.AddPurchaseInvoiceFinanceAdmissionHost();
        services.AddPurchaseServiceOrderHostV1();
        services.AddScoped<IPurchaseUnorderedAcceptanceDocumentReadV1, PurchaseUnorderedAcceptanceDocumentReadV1>();
        services.AddScoped<PurchaseUnorderedAcceptanceReadHostV1>();
        services.AddScoped<PurchaseUnorderedPhysicalReceiptStoreV1>();
        services.AddScoped<IPurchaseUnorderedPhysicalReceiptServiceV1, PurchaseUnorderedPhysicalReceiptHostV1>();
        services.AddInventoryTransferPolicyHostPorts();
        services.AddFinancePartyBalanceTransfersV1();
        services.AddFinanceExpenseClaimsV1();
        services.AddFinanceBankStatementImportsV1();
        services.AddAccountingInvoiceLineCogsRuntime();
        services.AddScoped<IAccountingCogsAccountResolverV1, AccountingCogsAccountResolverV1>();
        services.AddScoped<IAccountingInventoryCostSourceReaderV1, AccountingInventoryCostSourceReaderV1>();
        // İP-08 / M1b: the reconciliation's stock row reads Inventory's current stock value through its owner contract.
        services.AddInventoryCompanyStockValueRead();
        services.AddScoped<IAccountingStockValueReadPortV1, InventoryAccountingStockValueReadPortV1>();
        // Q-19: the opening journal approval asks Inventory whether a non-opening stock movement exists.
        services.AddInventoryNonOpeningMovementRead();
        services.AddScoped<IAccountingOpeningStockMovementReadPortV1, InventoryAccountingOpeningStockMovementReadPortV1>();
        // Q-19 v2.4: the opening approval holds Inventory's stock fence for its save and re-reads movements and value under it.
        services.AddInventoryOpeningApprovalStockFence();
        services.AddScoped<IAccountingOpeningStockFencePortV1, InventoryAccountingOpeningStockFencePortV1>();
        // Q-19 küçük paket (a): Finance reads the approved opening cutoff date from Accounting (replacing Finance's
        // not_registered default), and Accounting asks Finance's own port which accepted invoices depend on it.
        services.Replace(ServiceDescriptor.Scoped<IFinanceOpeningCutoffDateReadPortV1, AccountingFinanceOpeningCutoffDatePortV1>());
        services.AddScoped<IAccountingOpeningCutoffDependencePortV1, FinanceAccountingOpeningCutoffDependencePortV1>();
        // YOL-D259 / ASSUMPTION-YOLD259-2: Finance's cut-off guard asks Accounting's release fence before it writes an opening
        // record dated on or before the cut-off; without this adapter every such record is 503.
        services.AddScoped<IFinanceOpeningReleaseReadPortV1, AccountingFinanceOpeningReleasePortV1>();
        // kural + YOL-D152: Finance's late opening batches read whether the opening journal is posted (Accounting) and the
        // late-transfer last day (Settings), replacing Finance's not_registered defaults.
        services.Replace(ServiceDescriptor.Scoped<IFinanceOpeningJournalGateReadPortV1, AccountingFinanceOpeningJournalGatePortV1>());
        services.Replace(ServiceDescriptor.Scoped<IFinanceOpeningLateTransferDeadlineReadPortV1, SettingsFinanceOpeningLateTransferDeadlinePortV1>());
        // Q-19 küçük paket (a): the opening journal state compares Inventory's approved opening-count dates with the cutoff.
        services.AddInventoryApprovedOpeningCountDatesRead();
        services.AddScoped<IAccountingOpeningCountDatesPortV1, InventoryAccountingOpeningCountDatesPortV1>();
        services.AddScoped<IManufacturingAttributionLineageReaderV1, ManufacturingAttributionLineageReaderV1>();
        services.AddScoped<IPurchaseFirstCostLineageReaderV1, PurchaseFirstCostLineageReaderV1>();
        services.AddScoped<IPostedPurchaseShipmentCostReaderV1, PurchasePostedCostAttributionStoreV1>();
        services.AddScoped<IAccountingInventoryCostStoreV1, AccountingInventoryCostStoreV1>();
        services.AddScoped<IAccountingWaitingInventoryCostStoreV1, AccountingInventoryCostStoreV1>();
        services.AddScoped<AccountingInventoryCostServiceV1>();
        services.AddScoped<IAccountingInventoryCostDecisionReadV1>(provider => provider.GetRequiredService<AccountingInventoryCostServiceV1>());
        services.AddScoped<IAccountingInventoryCostCancellationDecisionReadV1>(provider => provider.GetRequiredService<AccountingInventoryCostServiceV1>());
        services.AddWorkInboxConsumer<AccountingInventoryCostInboxConsumerV1>(AccountingInventoryCostInboxV1.ConsumerName,
            AccountingInventoryCostInboxV1.Subscriptions.ToArray());
        services.AddInventoryPurchaseInvoiceCostsV1();
        services.AddScoped<IInventoryFirstCostPrerequisitesV1, InventoryFirstCostPrerequisitesSourceV1>();
        services.AddScoped<IPurchaseSupplierReturnInvoiceCostReadPortV1, PurchaseSupplierReturnInvoiceCostReadPort>();
        services.AddScoped<ISalesMarginCostReadPortV1, InventorySalesMarginCostReadPortV1>();
        services.AddScoped<ISalesFinalizedShipmentClaimReadPortV1, SalesFinalizedShipmentClaimReadPortV1>();
        services.AddScoped<IPurchasingPartyAccountPortV2>(provider =>
            (IPurchasingPartyAccountPortV2)provider.GetRequiredService<IPurchasingPartyAccountPortV1>());
        services.AddProductPurchaseUnitConversion(provider => provider.GetRequiredService<ProductRuntimeOptions>().IsEnabled);
        services.AddScoped<IInventoryProductUnitConversionSourceV1, ProductOwnerInventoryUnitConversionSource>();
        // FNS-D283: the exchange-rate screen shows which documents still wait for a day's rate, each module answering for its own.
        services.AddScoped<IExchangeRateOpenAmountSourceV1, FinanceRateDayOpenAmountSource>();
        services.AddScoped<IExchangeRateOpenAmountSourceV1, PurchaseRateDayOpenAmountSource>();
        services.AddScoped<IExchangeRateOpenAmountSourceV1, SalesRateDayOpenAmountSourceV1>();
        // AK-1: Inventory's kg/unit seam reads the Product owner (replaces the module's fail-closed NoSource default).
        services.Replace(ServiceDescriptor.Scoped<IInventoryKilogramsPerUnitSourceV1, ProductOwnerInventoryKilogramsPerUnitSource>());
        services.AddScoped<IManufacturingPaintSelectionSourceV1, ManufacturingPaintSelectionSourceV1>();
        // İP-15 (FNS-D152): Organization's fixed asset class question is answered by the Settings reference list.
        services.AddScoped<GoymenERP.Modules.Organization.Application.Contracts.IOrganizationFixedAssetClassSourceV1, GoymenERP.Api.SettingsRuntime.OrganizationFixedAssetClassSourceV1>();
        // İP-15: the acquisition amount's scale is the Settings money profile of its own operation.
        services.AddScoped<GoymenERP.Modules.Organization.Application.Contracts.IOrganizationFixedAssetMoneySourceV1, GoymenERP.Api.SettingsRuntime.OrganizationFixedAssetMoneySourceV1>();
        // İP-15: an employee's ERP user link is checked against Identity company membership.
        services.AddScoped<GoymenERP.Modules.Organization.Application.Contracts.IOrganizationEmployeeUserSourceV1, GoymenERP.Api.OrganizationRuntime.OrganizationEmployeeUserSourceV1>();
        services.AddScoped<PurchaseReceiptAdjustmentParticipantFactoryV1>(provider => (connection, transaction, company, token) =>
            PurchaseReceiptAdjustmentParticipant.EnlistAsync(connection, transaction, company,
                provider.GetRequiredService<IAuditEventCollector>(), provider.GetRequiredService<IAuditTransactionWriterV1>(), token));
        services.AddScoped<PurchaseReceiptAdjustmentBatchParticipantFactoryV1>(provider => (connection, transaction, company, token) =>
            PurchaseReceiptAdjustmentParticipant.EnlistBatchAsync(connection, transaction, company,
                provider.GetRequiredService<IAuditEventCollector>(), provider.GetRequiredService<IAuditTransactionWriterV1>(), token));
        services.AddScoped<PurchaseReceiptReversalHost>();
        services.AddScoped<IPurchaseReceiptReversalTransactionV1>(provider => provider.GetRequiredService<PurchaseReceiptReversalHost>());
        services.AddScoped<IPurchaseReceiptReversalBatchTransactionV1>(provider => provider.GetRequiredService<PurchaseReceiptReversalHost>());

        services.AddWorkOutboxEventSource<InventoryOutboxEventSource>(InventoryOutboxContractV1.SourceName,
            // Every event the source hands over is declared and has its consumer; the composition test compares the two lists.
            InventoryOutboxContractV1.Publishes.ToArray());
        services.AddWorkOutboxEventSource<PurchasingOutboxEventSource>(AccountingPurchaseInvoiceFinalizedInboxV1.SourceName,
            new(PurchasingOrderLineRevivedEventV1.EventType, 1),
            new(AccountingSupplierReturnInvoiceFinalizedInboxV1.EventType, 1),
            new(PurchasingOrderLineClosedEventV1.EventType, PurchasingOrderLineClosedEventV1.SchemaVersion),
            new(AccountingPurchaseInvoiceFinalizedInboxV1.EventType, AccountingPurchaseInvoiceFinalizedInboxV1.Version));
        services.AddWorkOutboxEventSource<FinanceCreditOutboxEventSourceV1>(CreditMovementProposalInboxV1.SourceName,
            new WorkOutboxEventTypeV1(CreditMovementProposalInboxV1.EventType, 1),
            new(AccountingFinancePartyMovementEventV1.ReceiptRecorded, AccountingFinancePartyMovementEventV1.Version),
            new(AccountingFinancePartyMovementEventV1.ReceiptReversed, AccountingFinancePartyMovementEventV1.Version),
            new(AccountingFinancePartyMovementEventV1.PaymentRecorded, AccountingFinancePartyMovementEventV1.Version),
            new(AccountingFinancePartyMovementEventV1.PaymentReversed, AccountingFinancePartyMovementEventV1.Version),
            new(AccountingFinancePartyMovementEventV1.CustomerInstrumentMoved, AccountingFinancePartyMovementEventV1.Version),
            new(AccountingFinancePartyMovementEventV1.GivenInstrumentMoved, AccountingFinancePartyMovementEventV1.Version),
            new(AccountingFinancePartyMovementEventV1.OffsetApproved, AccountingFinancePartyMovementEventV1.Version),
            new(AccountingFinancePartyMovementEventV1.OffsetReversalApproved, AccountingFinancePartyMovementEventV1.Version),
            new(AccountingCompanyCardSpendInboxV1.SpendRecorded, 1),
            new(AccountingCompanyCardSpendInboxV1.PayableSpendRecorded, 1),
            new(AccountingCompanyCardSpendInboxV1.SpendCancelled, 1),
            new(AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, 1),
            new(AccountingEmployeeAdvanceMovementEventV1.RefundRecorded, 1),
            new(AccountingEmployeeAdvanceMovementEventV1.RejectionReversed, 1),
            // FNS-D150: an advance closing an open item and its release; both are Accounting's own subscriptions.
            new(AccountingAdvanceAllocationEventV1.Applied, 1),
            new(AccountingAdvanceAllocationEventV1.Released, 1),
            new(AccountingEmployeeExpenseInboxV1.ClaimOffset, 1),
            new(AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded, 1),
            new(AccountingEmployeeExpenseInboxV1.ClaimPaymentRejected, 1),
            // FNS-D249: a rejected expense payment whose money is still out.
            new(AccountingEmployeeExpenseInboxV1.ExpensePaymentRejectedToReceivable, 1),
            new(AccountingEmployeeExpenseInboxV1.ClaimPaymentRejectedToReceivable, 1),
            new(FinanceFinancialMovementEventsV1.ExpensePaymentRecorded, FinanceFinancialMovementEventsV1.SchemaVersion),
            new(FinanceFinancialMovementEventsV1.ExpensePaymentRejectionReversed, FinanceFinancialMovementEventsV1.SchemaVersion),
            new(FinanceFinancialMovementEventsV1.CashTransferRecorded, FinanceFinancialMovementEventsV1.SchemaVersion),
            new(FinanceFinancialMovementEventsV1.CashExchangeRecorded, FinanceFinancialMovementEventsV1.SchemaVersion),
            new(FinanceFinancialMovementEventsV1.CashExchangeBookValueApproved, FinanceFinancialMovementEventsV1.SchemaVersion),
            // FNS-D220/D221/D227: the rejection counter events; Accounting's finance-rejection-reversal consumer reads them (S9b).
            new(FinanceFinancialMovementEventsV1.CashTransferRejectionReversed, FinanceFinancialMovementEventsV1.SchemaVersion),
            new(FinanceFinancialMovementEventsV1.CashExchangeRejectionReversed, FinanceFinancialMovementEventsV1.SchemaVersion));
        services.AddWorkOutboxEventSource<SalesOutboxEventSourceV1>(SalesOutboxContractV1.SourceName,
            SalesOutboxContractV1.Publishes.ToArray());
        services.AddInventoryOutboxEventsWithoutConsumer();
        services.AddPurchasingOutboxEventsWithoutConsumer();
        services.AddWorkNotificationHostV1(InventoryOutboxContractV1.SourceName, AccountingPurchaseInvoiceFinalizedInboxV1.SourceName);
        services.AddWorkOutboxEventSource<AccountingCostProposalStaleOutboxSourceV1>(AccountingCostProposalStaleEventV1.SourceName,
            new WorkOutboxEventTypeV1(AccountingCostProposalStaleEventV1.EventType, 1));
        services.AddAccountingCostProposalStaleNotificationHostV1();
        services.AddWorkOutboxEventSource<AiScheduledTaskStoppedOutboxSourceV1>(AiScheduledTaskStoppedEventV1.SourceName,
            new WorkOutboxEventTypeV1(AiScheduledTaskStoppedEventV1.EventType, 1));
        services.AddWorkInboxConsumer<AiScheduledTaskStoppedNotificationConsumerV1>("work.ai-scheduled-task-stopped",
            new WorkInboxSubscriptionV1(AiScheduledTaskStoppedEventV1.SourceName, AiScheduledTaskStoppedEventV1.EventType, 1));
        services.AddWorkInboxConsumer<InventoryPurchaseInvoiceCostInboxConsumerV1>(InventoryPurchaseInvoiceCostInboxV1.ConsumerName,
            InventoryPurchaseInvoiceCostInboxV1.SubscriptionsWithArrivals.ToArray());
        services.AddWorkInboxConsumer<ManufacturingCostDifferenceInboxConsumerV1>(ManufacturingCostDifferenceInboxV1.ConsumerName,
            ManufacturingCostDifferenceInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingStockEventHoldInboxConsumerV1>(AccountingStockEventHoldInboxV1.ConsumerName,
            AccountingStockEventHoldInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingProductionCostInboxConsumerV1>(AccountingProductionCostInboxV1.ConsumerName,
            AccountingProductionCostInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingStockClassTransferInboxConsumerV1>(AccountingStockClassTransferInboxV1.ConsumerName,
            AccountingStockClassTransferInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingPurchaseCostReversalInboxConsumerV1>(AccountingPurchaseCostReversalInboxV1.ConsumerName,
            AccountingPurchaseCostReversalInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<CreditMovementProposalInboxConsumerV1>(CreditMovementProposalInboxV1.ConsumerName,
            CreditMovementProposalInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingPurchaseInvoiceFinalizedInboxConsumer>(AccountingPurchaseInvoiceFinalizedInboxV1.ConsumerName,
            AccountingPurchaseInvoiceFinalizedInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingSalesInvoiceFinalizedInboxConsumer>(AccountingSalesInvoiceFinalizedInboxV1.ConsumerName,
            AccountingSalesInvoiceFinalizedInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingSalesReturnInvoiceFinalizedInboxConsumer>(
            AccountingSalesReturnInvoiceFinalizedInboxV1.ConsumerName, AccountingSalesReturnInvoiceFinalizedInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingSalesInvoiceCancelledInboxConsumerV1>(AccountingSalesInvoiceCancelledInboxV1.ConsumerName,
            AccountingSalesInvoiceCancelledInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<FinanceJournalSourceInboxConsumerV1>(FinanceJournalSourceInboxV1.ConsumerName,
            FinanceJournalSourceInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingFinanceRejectionReversalInboxConsumerV1>(
            AccountingFinanceRejectionReversalInboxV1.ConsumerName, AccountingFinanceRejectionReversalInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingFinancePartyMovementInboxConsumerV1>(AccountingFinancePartyMovementInboxV1.ConsumerName,
            AccountingFinancePartyMovementInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingCompanyCardSpendInboxConsumerV1>(AccountingCompanyCardSpendInboxV1.ConsumerName,
            AccountingCompanyCardSpendInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingEmployeeExpenseInboxConsumerV1>(AccountingEmployeeExpenseInboxV1.ConsumerName,
            AccountingEmployeeExpenseInboxV1.Subscriptions.ToArray());
        services.AddWorkInboxConsumer<AccountingSupplierReturnInvoiceFinalizedInboxConsumerV1>(
            AccountingSupplierReturnInvoiceFinalizedInboxV1.ConsumerName, AccountingSupplierReturnInvoiceFinalizedInboxV1.Subscriptions.ToArray());
        // After every source above: an open dispatcher with the Accounting admission switch closed must not use up deliveries.
        services.HoldOutboxSourcesWhileAccountingAdmissionIsClosed();
        return services;
    }
}
