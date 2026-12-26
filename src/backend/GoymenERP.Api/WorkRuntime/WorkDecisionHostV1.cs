using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using IOrganizationCompanyTaxIdService = GoymenERP.Modules.Organization.Application.Contracts.IOrganizationCompanyTaxIdService;
using OrganizationCompanyTaxIdPermissionsV1 = GoymenERP.Modules.Organization.Application.Contracts.OrganizationCompanyTaxIdPermissionsV1;
using GoymenERP.Modules.Organization.Infrastructure.WorkInbox;
using GoymenERP.Modules.Sales.Infrastructure.WorkInbox;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Identity.Infrastructure.WorkInbox;

namespace GoymenERP.Api.WorkRuntime;

public sealed record WorkDecisionRequestV1(string ExpectedVersion, bool Approve, string? Reason, Guid? DelegationId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkManufacturingPlanReapprovalSelectionV1? ManufacturingPlanReapproval = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkInventoryTransferLossSelectionV1? InventoryTransferLoss = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkLogisticsPlanExcessSelectionV1? LogisticsPlanExcess = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkInventoryTransferOverageSelectionV1? InventoryTransferOverage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkSupplierReturnCostExceptionSelectionV1? SupplierReturnCostException = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkLogisticsCustomerReturnSelectionV1? LogisticsCustomerReturn = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkProductPackageStandardSelectionV1? ProductPackageStandard = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkNormalJournalDraftSelectionV1? NormalJournalDraft = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkAccountingPeriodReopeningSelectionV1? AccountingPeriodReopening = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkApprovedSourceCatalogSelectionV1? ApprovedSourceCatalogSelection = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkPostingAccountMappingSelectionV1? PostingAccountMappingSelection = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkInventoryCostCancellationSelectionV1? InventoryCostCancellation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkIdentityAccessGrantSelectionV1? IdentityAccessGrant { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesQuoteConversionSelectionV1? SalesQuoteConversion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesPriceFloorSelectionV1? SalesPriceFloor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesDiscountSelectionV1? SalesDiscount { get; init; }
}
public sealed record WorkInventoryCostCancellationSelectionV1(string ExpectedProposalVersion);
public sealed record WorkAccountingPeriodReopeningSelectionV1(string ExpectedPeriodVersion);
public sealed record WorkNormalJournalDraftSelectionV1(Guid PeriodId);
public sealed record WorkProductPackageStandardSelectionV1(string EffectiveFrom);
public sealed record WorkLogisticsCustomerReturnSelectionV1(Guid InventoryMovementId);
public sealed record WorkSupplierReturnCostExceptionSelectionV1([property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExpectedPurchaseOrderVersion = null);
public sealed record WorkInventoryTransferOverageSelectionV1(int RequestNumber, DateTimeOffset DecidedAtUtc);
public sealed record WorkLogisticsPlanExcessSelectionV1(string ExpectedInstructionVersion);
public sealed record WorkInventoryTransferLossSelectionV1(int RequestNumber, DateTimeOffset DecidedAtUtc);
/// <summary>The human's explicit selection. Only the Manufacturing reapproval command accepts it.</summary>
public sealed record WorkManufacturingPlanReapprovalSelectionV1(IReadOnlyList<Guid>? SelectedLabelIds = null);
public sealed record WorkDecisionPreviewV1(Guid CompanyId, string Kind, Guid ItemId, string DocumentLabel,
    string SourceVersion, bool Pending, bool ApprovalReasonRequired, IReadOnlyList<WorkApprovalReferenceV1> References,
    IReadOnlyList<WorkApprovalRuleResultV1> Rules, bool RejectionSupported = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkManufacturingPlanReapprovalOptionsV1? ManufacturingPlanReapproval = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkInventoryTransferLossOptionsV1? InventoryTransferLoss = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkCounterpartyTaxIdentityChangePreviewV1? CounterpartyTaxIdentityChange = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkCounterpartyLegalNameChangePreviewV1? CounterpartyLegalNameChange = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkLogisticsPlanExcessPreviewV1? LogisticsPlanExcess = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkInventoryTransferOveragePreviewV1? InventoryTransferOverage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkLogisticsWeighingDifferencePreviewV1? LogisticsWeighingDifference = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkSupplierReturnCostExceptionPreviewV1? SupplierReturnCostException = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkInventoryStockCountPreviewV1? InventoryStockCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkBankAccountPreviewV1? BankAccount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkInventoryStockScrapPreviewV1? InventoryStockScrap = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkLogisticsDispatchNotePreviewV1? LogisticsDispatchNote = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    WorkLogisticsCustomerReturnPreviewV1? LogisticsCustomerReturn = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ApprovalSupported = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkBankAccountIbanChangePreviewV1? BankAccountIbanChange = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkProductPackageStandardPreviewV1? ProductPackageStandard = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkProductPriceListPreviewV1? ProductPriceList = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkPartyCreditLimitPreviewV1? PartyCreditLimit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceOfficialInvoiceImportPendingBatchDetailV1? OfficialInvoiceImport = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceOfficialSalesInvoiceViewV1? OfficialSalesInvoice = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PaymentReversalDecisionPreviewV1? ManualBankPaymentReversal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReceiptReversalDecisionDetailV1? ManualReceiptReversal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ExpensePaymentDecisionDetailV1? ExpensePayment = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceBankCreditLimitDecisionDetailV1? BankCreditLimit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OpeningBalanceDecisionDetailV1? OpeningBalance = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceCreditMovementDecisionDetailV1? CreditMovement = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CashExchangeBookValueDecisionDetailV1? CashExchangeBookValue = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkNormalJournalDraftPreviewV1? NormalJournalDraft = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkAccountingPeriodOpeningPreviewV1? AccountingPeriodOpening = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkAccountingPeriodReopeningPreviewV1? AccountingPeriodReopening = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkJournalReversalDecisionPreviewV1? AccountingJournalReversal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkApprovedSourceCatalogPreviewV1? ApprovedSourceCatalog = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkPostingAccountMappingPreviewV1? PostingAccountMapping = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkManufacturingCostDifferencePreviewV1? ManufacturingCostDifference = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkInvoiceLineCogsPreviewV1? InvoiceLineCogs { get; init; }
    /// <summary>WRK-03 slice 3: the two General Manager kinds' waiting cycle (amount, source, first approver, CanDecide).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkGeneralManagerJournalDecisionPreviewV1? GeneralManagerJournal { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkInventoryCostPreviewV1? InventoryCost { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkInventoryCostCancellationPreviewV1? InventoryCostCancellation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSourceVoucherPreviewV1? SourceVoucher { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkOrganizationCompanyTaxIdDecisionPreviewV1? OrganizationCompanyTaxId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesRequestDecisionPreviewV1? SalesRequest { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesQuoteConversionDecisionPreviewV1? SalesQuoteConversion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesPriceFloorDecisionPreviewV1? SalesPriceFloor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesDiscountDecisionPreviewV1? SalesDiscount { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesOverDeliveryRequestDecisionPreviewV1? SalesOverDeliveryRequest { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesRiskExceptionDecisionPreviewV1? SalesRiskException { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesContractDiscountDecisionPreviewV1? SalesContractDiscount { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesCustomerReturnDecisionPreviewV1? SalesCustomerReturn { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkSalesRemainderChangeDecisionPreviewV1? SalesRemainderChange { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkIdentityAccessGrantPreviewV1? IdentityAccessGrant { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorkInventoryBaseUnitStockScrapPreviewV1? InventoryBaseUnitStockScrap { get; init; }
}
public sealed record WorkDecisionResultV1(Guid CompanyId, string Kind, Guid ItemId, string State, bool Replayed, string OriginalCorrelationId);
public sealed class WorkDecisionException(int status, string? code = null, bool replayed = false, string? original = null) : Exception(code)
{
    /// <summary>SAT-D553: the decider worked on the record (a 422) — Work's own neutral code, so the screen can say why.</summary>
    public const string SameActor = "work_decision_same_actor";

    public int Status { get; } = status;
    public string? Code { get; } = code;
    public bool Replayed { get; } = replayed;
    public string? OriginalCorrelationId { get; } = original;
    /// <summary>Inventory's own answer to a stock-count shortage it could not value; Work never fills it.</summary>
    public InventoryStockCountUnpricedLabelsV1? UnpricedLabels { get; init; }
}

/// <summary>Request-local additional fence, never a grant. Re-entrant Identity reads still use the real authority.
/// AsyncLocal confines the recursion guard to the current verification flow, not unrelated concurrent callers.</summary>
public sealed class WorkDecisionExecutionFenceV1
{
    private sealed record Entry(Func<CancellationToken, Task<bool>> Verify, Action<CancellationToken>? RequireCurrent);
    private Entry? check;
    private readonly AsyncLocal<int> depth = new();
    public IDisposable Enter(Func<CancellationToken, Task<bool>> verify, Action<CancellationToken>? requireCurrent = null)
    {
        if (Interlocked.CompareExchange(ref check, new Entry(verify, requireCurrent), null) is not null) throw new WorkDecisionException(503);
        return new Lease(() => Interlocked.Exchange(ref check, null));
    }
    public void RequireCurrent(CancellationToken token) => check?.RequireCurrent?.Invoke(token);
    public async Task<bool> VerifyAsync(CancellationToken token)
    {
        if (check is not { } entry || depth.Value != 0) return true;
        depth.Value++;
        try { return await entry.Verify(token); }
        finally { depth.Value--; }
    }
    private sealed class Lease(Action release) : IDisposable
    {
        private Action? pending = release;
        public void Dispose() => Interlocked.Exchange(ref pending, null)?.Invoke();
    }
}

public sealed class WorkDecisionAuthorityV1(IErpAuthorityRevalidationService inner, WorkDecisionExecutionFenceV1 fence)
    : IErpAuthorityRevalidationService
{
    public async Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
    {
        var scope = await inner.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        var allowed = !scope.IsGranted || await fence.VerifyAsync(cancellationToken);
        fence.RequireCurrent(cancellationToken);
        return allowed ? scope : PermissionScope.Denied;
    }
    public async Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions,
        Guid companyId, CancellationToken cancellationToken = default)
    {
        if (!await fence.VerifyAsync(cancellationToken)) return AuthorityRevalidationBatch.Denied(companyId);
        // Delegation may read owners/re-enter authority; measure the native pair after that await.
        var answer = await inner.RevalidatePermissionScopesAsync(permissions, companyId, cancellationToken);
        // A native lock-bound lease has no further owner await: expiry/context are checked synchronously.
        fence.RequireCurrent(cancellationToken);
        return answer;
    }
}

public static class WorkDecisionRegistrationV1
{
    public static IServiceCollection AddWorkDecisionHostV1(this IServiceCollection services)
    {
        // Decorate the existing lifecycle-aware authority factory; no second authorization engine or cache.
        var original = services.Last(item => item.ServiceType == typeof(IErpAuthorityRevalidationService));
        if (original.Lifetime != ServiceLifetime.Scoped || original.ImplementationFactory is null)
            throw new InvalidOperationException("The lifecycle-aware scoped authority factory is required.");
        services.Remove(original);
        services.AddScoped<WorkDecisionExecutionFenceV1>();
        services.AddScoped<IErpAuthorityRevalidationService>(provider => new WorkDecisionAuthorityV1(
            (IErpAuthorityRevalidationService)original.ImplementationFactory(provider), provider.GetRequiredService<WorkDecisionExecutionFenceV1>()));
        services.AddScoped<IWorkDecisionDelegationLeaseFactoryV1>(WorkDecisionDelegationLeaseFactoryV1.Deferred);
        services.AddScoped<WorkDecisionHostV1>();
        return services;
    }
}

/// <summary>WP8 host composition only. Owner commands retain all writes, receipts, versions, maker checks and audit.
/// Four YOL-D41 screenless kinds first; an unregistered kind never becomes an arbitrary command/route.</summary>
public sealed partial class WorkDecisionHostV1(ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
    IErpAuthorityRevalidationService authority, IEnumerable<IWorkInboxSourceV1> sources,
    IWorkDelegationReaderV1 delegations, WorkDecisionExecutionFenceV1 executionFence,
    IFinanceCashAccountMaster cash, IInventoryOpeningCostCommandV1 openingCost,
    ISalesDraftService? salesOrders = null, ISalesInvoiceService? salesInvoices = null, IPurchasingService? purchasing = null, ISalesSubcontractInvoiceLifecycleServiceV1? subcontractInvoices = null, IFinanceCreditAccountService? credits = null, IPurchaseServiceOrderServiceV1? purchasingServiceOrders = null, IPurchaseIncomingInvoiceWorkflowV1? purchaseInvoiceWorkflow = null, IPurchaseGoodsReceiptBatchServiceV1? goodsReceiptBatches = null, ManufacturingCommandService? manufacturingPlans = null, IInventoryTransferReceiptCommandV1? inventoryTransferReceipts = null, ICounterpartyTaxIdentityService? counterpartyTaxIdentity = null, ICounterpartyLegalNameService? counterpartyLegalName = null, ILogisticsPlanExcessServiceV1? logisticsPlanExcess = null, ILogisticsWeighingDifferenceServiceV1? logisticsWeighingDifferences = null, IPurchaseSupplierReturnServiceV1? supplierReturns = null, IInventoryStockCountCommandV1? stockCounts = null, IFinanceBankAccountMaster? bankAccounts = null, IInventoryStockScrapCommandV1? stockScraps = null, ILogisticsInstructionService? logisticsInstructions = null, ILogisticsCustomerReturnServiceV1? logisticsCustomerReturns = null, IManualBankPaymentService? manualBankPayments = null, GoymenERP.Modules.Organization.Application.Contracts.IOrganizationService? bankAccountCompanies = null, IProductPackageStandardServiceV3? productPackageStandards = null, IProductPriceListServiceV1? productPriceLists = null, IFinancePartyCreditLimitMaster? partyCreditLimits = null, IFinanceOfficialInvoiceImportApprovalServiceV1? officialInvoiceImports = null, IFinanceOfficialInvoiceImportPendingApprovalReadServiceV1? officialInvoiceImportReads = null, IFinanceOfficialSalesInvoiceServiceV1? officialSalesInvoices = null, IPaymentReversalProposalService? manualBankPaymentReversals = null, IReversalProposalService? manualReceiptReversals = null, IExpensePaymentService? expensePayments = null, IFinanceCreditLimitServiceV1? bankCreditLimits = null, IFinanceOpeningBalanceService? openingBalances = null, IFinanceCreditMovementServiceV1? creditMovements = null, ICashExchangeBookValueServiceV1? cashExchangeBookValues = null, NormalJournalDraftServiceV1? normalJournalDrafts = null, AccountingApiService? accountingPeriods = null, AccountingJournalReversalServiceV1? accountingJournalReversals = null, ApprovedAccountingSourceCatalogServiceV1? approvedSourceCatalogs = null, AccountingPostingAccountMappingServiceV1? postingAccountMappings = null, ManufacturingCostDifferenceServiceV1? manufacturingCostDifferences = null, InvoiceLineCogsCorrectionServiceV1? invoiceLineCogs = null, AccountingInventoryCostServiceV1? inventoryCosts = null, AccountingSourceVoucherServiceV1? sourceVouchers = null, IOrganizationCompanyTaxIdService? organizationCompanyTaxIds = null, ISalesRequestService? salesRequests = null, IIdentityAccessGrantDecisionV1? identityAccessDecisions = null, ISalesQuoteConversionDecisionReadV1? salesQuoteConversions = null, ISalesOverDeliveryRequestDecisionReadV1? salesOverDeliveryRequests = null, ISalesRiskExceptionService? salesRiskExceptions = null, ISalesContractService? salesContracts = null, ISalesCustomerReturnService? salesCustomerReturns = null, IWorkDecisionDelegationLeaseFactoryV1? delegationLeases = null, ICashReceiptApprovalService? cashReceipts = null, IExpensePaymentRecordApprovalService? recordedExpensePayments = null, ICashTransferApprovalService? cashTransfers = null, IFinanceExpenseClaimServiceV1? expenseClaims = null, AccountingFinanceRejectionServiceV1? generalManagerJournals = null)
{
    public const string OrganizationCompanyTaxId = OrganizationCompanyTaxIdDecisionBindingV1.KindName;
    public const string SalesRequest = "sales.request.v1";
    public const string SalesCustomerReturn = SalesCustomerReturnDecisionBindingV1.KindName;
    public const string SalesContractDiscount = SalesContractDiscountDecisionBindingV1.KindName;
    public const string SalesRemainderChange = SalesRemainderChangeDecisionBindingV1.KindName;
    public const string SalesRiskException = SalesRiskExceptionDecisionBindingV1.KindName;
    public const string SalesDiscount = SalesDiscountDecisionBindingV1.KindName;
    public const string SalesOverDeliveryRequest = SalesOverDeliveryRequestDecisionBindingV1.KindName;
    public const string SalesPriceFloor = SalesPriceFloorDecisionBindingV1.KindName;
    public const string SalesQuoteConversion = "sales.quote-conversion-request.v1";
    public const string IdentityAccessGrant = "identity.access-grant-request.v1";
    public const string SourceVoucher = AccountingSourceVoucherDecisionBindingV1.KindName;
    public const string InventoryCostCancellation = AccountingInventoryCostCancellationDecisionBindingV1.Kind;
    public const string InvoicedShipmentCost = "accounting.invoiced-shipment-cost.v1";
    public const string PurchaseCostDifference = "accounting.purchase-cost-difference.v1";
    public const string InvoiceLineCogs = AccountingInvoiceLineCogsDecisionBindingV1.KindName;
    public const string ManufacturingCostDifference = AccountingManufacturingCostDifferenceDecisionBindingV1.KindName;
    public const string PostingAccountMapping = AccountingPostingAccountMappingDecisionBindingV1.KindName;
    public const string ApprovedSourceCatalog = AccountingApprovedSourceCatalogDecisionBindingV1.KindName;
    public const string JournalReversal = "accounting.journal-reversal.v1";
    public const string AccountingPeriodOpening = "accounting.period-opening.v1";
    public const string AccountingPeriodReopening = "accounting.period-reopening.v1";
    public const string NormalJournalDraft = "accounting.normal-journal-draft.v1";
    public const string CreditMovement = "finance.credit-movement.v1";
    public const string CashExchangeBookValue = "finance.cash-exchange-book-value.v1";
    public const string BankCreditLimit = "finance.bank-credit-limit.v1";
    public const string OpeningBalance = "finance.opening-balance.v1";
    public const string OpeningBalanceReversal = "finance.opening-balance-reversal.v1";
    public const string ExpensePayment = "finance.expense-payment.v1";
    public const string ManualBankPaymentReversal = "finance.manual-bank-payment-reversal.v1";
    public const string ManualReceiptReversal = "finance.manual-receipt-reversal.v1";
    public const string ManualBankPayment = "finance.manual-bank-payment.v1";
    public const string LogisticsCustomerReturn = "logistics.customer-return.v1";
    public const string LogisticsDispatchNote = "logistics.dispatch-note.v1";
    public const string InventoryStockScrap = "inventory.stock-scrap.v1";
    public const string InventoryStockCount = "inventory.stock-count.v1";
    public const string BankAccount = "finance.bank-account.v1";
    public const string PartyCreditLimit = "finance.party-credit-limit.v1";
    public const string OfficialSalesInvoice = "finance.official-sales-invoice.v1";
    public const string OfficialInvoiceImport = "finance.official-invoice-import.v1";
    public const string ProductPriceList = "product.price-list-version.v1";
    public const string ProductPackageStandard = "product.package-standard-version.v1";
    public const string BankAccountIbanChange = "finance.bank-account-iban-change.v1";
    public const string SupplierReturnCostException = "purchasing.supplier-return-cost-exception.v1";
    public const string LogisticsWeighingDifference = "logistics.weighing-difference.v1";
    public const string LogisticsPlanExcess = "logistics.plan-excess.v1";
    public const string CounterpartyTaxIdentity = "counterparty.tax-identity-change.v1";
    public const string CounterpartyLegalName = "counterparty.legal-name-change.v1";
    public const string ManufacturingPlan = "manufacturing.plan.v1";
    public const string InventoryTransferOverage = "inventory.transfer-overage.v1";
    public const string InventoryTransferLoss = "inventory.transfer-loss.v1";
    public const string OpeningCost = "inventory.opening-cost.v1";
    public const string SalesOrder = "sales.order-draft.v1";
    public const string SalesInvoice = "sales.invoice.v1";
    public const string SalesSubcontractInvoice = "sales.subcontract-invoice.v1";
    public const string CreditAccount = "finance.credit-account.v1";
    public const string PurchaseGoodsReceiptBatch = "purchasing.goods-receipt-batch.v1";
    public const string PurchaseRequest = "purchasing.request.v1";
    public const string PurchaseInvoiceVariance = "purchasing.incoming-invoice-variance.v1";
    public const string PurchaseServiceOrder = "purchasing.service-order.v1";
    public const string PurchaseOrder = "purchasing.order.v1";
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>([SalesCustomerReturn, SalesContractDiscount, SalesRemainderChange, SalesRiskException, SalesDiscount, SalesOverDeliveryRequest, SalesPriceFloor, IdentityAccessGrant, SalesQuoteConversion, SalesRequest, OrganizationCompanyTaxId, SourceVoucher, InventoryCostCancellation, InvoicedShipmentCost, PurchaseCostDifference, InvoiceLineCogs, ManufacturingCostDifference, PostingAccountMapping, ApprovedSourceCatalog, JournalReversal, JournalReversalGeneralManager, AccountingPeriodOpening, AccountingPeriodReopening, NormalJournalDraft, NormalJournalDraftGeneralManager, CreditMovement, CashExchangeBookValue, BankCreditLimit, OpeningBalance, OpeningBalanceReversal, ExpensePayment, ManualBankPaymentReversal, ManualReceiptReversal, CashReceipt, ExpenseClaim, RecordedExpensePayment, CashTransfer, OfficialSalesInvoice, OfficialInvoiceImport, PartyCreditLimit, ProductPriceList, ProductPackageStandard, BankAccountIbanChange, ManualBankPayment, LogisticsCustomerReturn, LogisticsDispatchNote, InventoryStockScrap, InventoryStockCount, BankAccount, SupplierReturnCostException, LogisticsWeighingDifference, InventoryTransferOverage, LogisticsPlanExcess, CounterpartyTaxIdentity, CounterpartyLegalName, InventoryTransferLoss, OpeningCost, "finance.cash-account.v1",
        "finance.cash-account-passivation.v1", "finance.cash-account-reactivation.v1", SalesOrder, SalesInvoice, SalesSubcontractInvoice, PurchaseRequest, PurchaseOrder, PurchaseServiceOrder, PurchaseInvoiceVariance, PurchaseGoodsReceiptBatch, ManufacturingPlan, CreditAccount, .. PurchaseOrderLineKinds], StringComparer.Ordinal);

    private async Task RequireDecisionAuthorityAsync(string kind,string permission,Guid companyId,string actor,CancellationToken token)
    {
        var permissions = kind is CounterpartyTaxIdentity or CounterpartyLegalName ? new[]{kind == CounterpartyTaxIdentity ? CounterpartyTaxIdentityPermissionsV1.Approve : CounterpartyLegalNamePermissionsV1.Approve, ErpPermissions.CounterpartyPartiesRead}
            : kind == ProductPriceList ? new[]{ProductPriceListPermissionsV1.Read,ProductPriceListPermissionsV1.Publish}
            : kind == PurchaseInvoiceVariance ? new[]{PurchasingPermissionManifestV1.OrdersPriceRead,permission}
            : (kind is SalesCustomerReturn or SalesInvoice or SalesSubcontractInvoice)?new[]{permission,SalesPermissionManifestV1.OrdersPriceRead}:new[]{permission};
        if (permissions.Length > 1)
        {
            var image = await ReadDecisionAuthorityImageAsync(permissions, companyId, actor, token);
            // Same native company-wide requirement as each original single-scope measurement.
            if (permissions.Any(required => image.PermissionScopes[required] is not { IsGranted: true, IsCompanyWide: true })) throw new WorkDecisionException(403);
            return;
        }
        foreach(var required in permissions)
        {
            var scope=await authority.RevalidatePermissionScopeAsync(required,companyId,token);
            if(!scope.IsGranted||!scope.IsCompanyWide||!user.IsAuthenticated||user.UserId!=actor
                ||!company.IsResolved||company.CompanyId!=companyId||!user.CanAccessCompany(companyId))throw new WorkDecisionException(403);
        }
    }

    // Work remains independent of AI. Decorators finish their owner/delegation awaits before the native batch.
    private async Task<AuthorizationSnapshot> ReadDecisionAuthorityImageAsync(IReadOnlyCollection<string> permissions,
        Guid companyId, string actor, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Current()) throw new WorkDecisionException(403);
        AuthorityRevalidationBatch? image;
        try { image = await authority.RevalidatePermissionScopesAsync(permissions, companyId, token); }
        // A decision refusal raised by a borrowed-authority lease (e.g. 403 expiry) keeps its status, exactly as on
        // the single-scope path; only an unexplained authority failure becomes 503.
        catch (Exception error) when (error is not OperationCanceledException and not WorkDecisionException)
        { if (!Current()) throw new WorkDecisionException(403); throw new WorkDecisionException(503); }
        token.ThrowIfCancellationRequested();
        if (!Current() || image is { IsDenied: true }) throw new WorkDecisionException(403);
        if (image is null || image.CompanyId != companyId || image.ActorId != actor || image.Snapshot is not { } snapshot
            || snapshot.PermissionScopes.Count != permissions.Count || permissions.Any(permission => !snapshot.PermissionScopes.ContainsKey(permission)))
            throw new WorkDecisionException(503);
        if (!snapshot.AllowedCompanyIds.Contains(companyId)) throw new WorkDecisionException(403);
        return snapshot;
        bool Current() => company.IsResolved && company.CompanyId == companyId && user.IsAuthenticated
            && user.UserId == actor && user.CanAccessCompany(companyId);
    }

    private async Task<bool> ReadPricedDecisionDisclosureAsync(string approvePermission, string pricePermission,
        Guid companyId, string actor, CancellationToken token)
    {
        var image = await ReadDecisionAuthorityImageAsync([approvePermission, pricePermission], companyId, actor, token);
        if (image.PermissionScopes[approvePermission] is not { IsGranted: true, IsCompanyWide: true }) throw new WorkDecisionException(403);
        return image.PermissionScopes[pricePermission] is { IsGranted: true, IsCompanyWide: true };
    }

    private async Task<WorkApprovalDecisionSnapshotV1> SnapshotAsync(string kind, Guid id, CancellationToken token, int? selectedLossRequestNumber = null, int? selectedOverageRequestNumber = null, string? selectedOwnerVersion = null)
    {
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId)) throw new WorkDecisionException(401);
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId)) throw new WorkDecisionException(403);
        if (!correlation.IsResolved) throw new WorkDecisionException(503);
        if (!Kinds.Contains(kind) || id == Guid.Empty) throw new WorkDecisionException(404);
        var matches = sources.Where(source => source.Kind == kind).ToArray();
        if (matches.Length != 1 || matches[0] is not IWorkApprovalDecisionSourceV1 source
            || !ErpPermissions.IsKnown(source.ApproverPermission)) throw new WorkDecisionException(503);
        var companyId = company.CompanyId; var actor = user.UserId;
        async Task Fence()
        {
            await RequireDecisionAuthorityAsync(kind,source.ApproverPermission,companyId,actor,token);
        }
        await Fence();
        var context = new WorkInboxSourceContextV1(companyId, actor, correlation.CorrelationId, correlation.CausationId);
        WorkApprovalDecisionSnapshotV1? snapshot;
        try
        {
            snapshot = (kind is SalesCustomerReturn or SalesContractDiscount or SalesRemainderChange or SalesRiskException or SalesDiscount or SalesOverDeliveryRequest or SalesPriceFloor or BankAccountIbanChange or ProductPriceList or InventoryCostCancellation) && selectedOwnerVersion is not null
                ? source is IWorkApprovalDecisionVersionSourceV1 versionSource
                    ? await versionSource.ReadDecisionVersionAsync(context, id, selectedOwnerVersion, token)
                    : throw new InvalidOperationException("The owner cannot select an original native version.")
                : await source.ReadDecisionAsync(context, id, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (UnauthorizedAccessException) when (kind is SalesCustomerReturn or SalesContractDiscount or SalesRemainderChange or SalesRiskException or SalesDiscount or SalesOverDeliveryRequest or SalesPriceFloor or IdentityAccessGrant or SalesQuoteConversion or SalesRequest or OrganizationCompanyTaxId or SourceVoucher or InventoryCostCancellation or InvoicedShipmentCost or PurchaseCostDifference or InvoiceLineCogs or ManufacturingCostDifference or PostingAccountMapping or ApprovedSourceCatalog or JournalReversal or JournalReversalGeneralManager or AccountingPeriodOpening or AccountingPeriodReopening or NormalJournalDraft or NormalJournalDraftGeneralManager or CreditMovement or CashExchangeBookValue or BankCreditLimit or OpeningBalance or OpeningBalanceReversal or OfficialInvoiceImport or OfficialSalesInvoice or ManualBankPaymentReversal or ManualReceiptReversal or ExpensePayment) { await Fence(); throw new WorkDecisionException(403); }
        catch { await Fence(); throw new WorkDecisionException(503); }
        await Fence();
        if (snapshot is null) throw new WorkDecisionException(404);
        if (IsInventoryCostKind(kind) && (source.Module != "accounting" || source.ApproverPermission != InventoryCostPermission(kind))
            || kind == InvoiceLineCogs && (source.Module != "accounting" || source.ApproverPermission != AccountingJournalReversalPermissionNamesV1.Approve)
            || kind == ManufacturingCostDifference && (source.Module != "accounting" || source.ApproverPermission != AccountingJournalReversalPermissionNamesV1.Approve)
            || kind == SourceVoucher && (source.Module != "accounting" || source.ApproverPermission != NormalJournalPermissionNamesV1.DraftApprove)
            || kind == InventoryCostCancellation && (source.Module != "accounting" || source.ApproverPermission != AccountingJournalReversalPermissionNamesV1.Approve)
            || kind == PostingAccountMapping && (source.Module != AccountingPostingAccountMappingDecisionBindingV1.ModuleName || source.ApproverPermission != AccountingPostingAccountMappingPermissionNamesV1.Activate)
            || kind == ApprovedSourceCatalog && (source.Module != AccountingApprovedSourceCatalogDecisionBindingV1.ModuleName || source.ApproverPermission != ApprovedAccountingSourceCatalogPermissionNamesV1.Activate)
            || kind == OrganizationCompanyTaxId && (source.Module != "organization" || source.ApproverPermission != OrganizationCompanyTaxIdPermissionsV1.Approve)
            || kind == IdentityAccessGrant && (source.Module != "identity" || source.ApproverPermission != IdentityPermissionManifestV1.AccessApprove)
            || kind == SalesQuoteConversion && (source.Module != "sales" || source.ApproverPermission != SalesPermissionManifestV1.QuotesExpiredConversionApprove)
            || kind == SalesCustomerReturn && (source.Module != "sales" || source.ApproverPermission != SalesPermissionManifestV1.ReturnsApprove)
            || kind == SalesContractDiscount && (source.Module != "sales" || source.ApproverPermission != SalesPermissionManifestV1.ContractsDiscountApprove)
            || kind == SalesRemainderChange && (source.Module != "sales" || source.ApproverPermission != SalesPermissionManifestV1.OrdersApprove)
            || kind == SalesRiskException && (source.Module != "sales" || source.ApproverPermission != SalesPermissionManifestV1.OrdersRiskExceptionApprove)
            || kind == SalesDiscount && (source.Module != "sales" || source.ApproverPermission != SalesPermissionManifestV1.OrdersDiscountExceptionApprove)
            || kind == SalesOverDeliveryRequest && (source.Module != "sales" || source.ApproverPermission != SalesPermissionManifestV1.OrdersOverDeliveryApprove)
            || kind == SalesPriceFloor && (source.Module != "sales" || source.ApproverPermission != SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove)
            || kind == SalesRequest && (source.Module != "sales" || source.ApproverPermission != SalesPermissionManifestV1.RequestsApprove)
            || kind == JournalReversal && (source.Module != "accounting" || source.ApproverPermission != AccountingJournalReversalPermissionNamesV1.Approve)
            || kind == AccountingPeriodOpening && (source.Module != "accounting" || source.ApproverPermission != AccountingPermissionManifestV1.PeriodsApprove)
            || kind == AccountingPeriodReopening && (source.Module != "accounting" || source.ApproverPermission != AccountingPermissionManifestV1.PeriodsReopen)
            || kind == NormalJournalDraft && (source.Module != "accounting" || source.ApproverPermission != NormalJournalPermissionNamesV1.DraftApprove)
            || IsGeneralManagerJournalKind(kind) && (source.Module != AccountingGeneralManagerDecisionBindingV1.ModuleName
                || source.ApproverPermission != AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove)
            || kind == CreditMovement && (source.Module != "finance" || source.ApproverPermission != ErpPermissions.FinanceCreditsApprove)
            || kind == CashExchangeBookValue && (source.Module != "finance" || source.ApproverPermission != CashExchangeBookValuePermissionsV1.Approve)
            || kind == BankCreditLimit && (source.Module != "finance" || source.ApproverPermission != ErpPermissions.FinanceCreditsApprove)
            || kind is (OpeningBalance or OpeningBalanceReversal) && (source.Module != "finance" || source.ApproverPermission != ErpPermissions.FinanceOpeningBalancesApprove)
            || kind == ExpensePayment && (source.Module != "finance" || source.ApproverPermission != FinancePermissionNames.ExpensePaymentApprove)
            || kind == ManualBankPaymentReversal && (source.Module != "finance" || source.ApproverPermission != FinancePermissionNames.PaymentReverseApprove)
            || kind == ManualReceiptReversal && (source.Module != "finance" || source.ApproverPermission != FinancePermissionNames.ReverseApprove)
            || kind == CashReceipt && (source.Module != "finance" || source.ApproverPermission != FinancePermissionNames.ReceiptApprove)
            || kind == ExpenseClaim && (source.Module != "finance" || source.ApproverPermission != FinanceExpenseClaimPermissionsV1.Approve)
            || kind == RecordedExpensePayment && (source.Module != "finance" || source.ApproverPermission != FinancePermissionNames.ExpensePaymentApprove)
            || kind == CashTransfer && (source.Module != "finance" || source.ApproverPermission != FinancePermissionNames.CashTransferApprove)
            || kind == OfficialSalesInvoice && (source.Module != "finance" || source.ApproverPermission != FinanceOfficialSalesInvoicePermissionNamesV1.Approve)
            || kind == OfficialInvoiceImport && (source.Module != "finance" || source.ApproverPermission != FinanceOfficialInvoiceImportPermissionNamesV1.Approve)
            || kind == PartyCreditLimit && (source.Module != "finance" || source.ApproverPermission != ErpPermissions.FinanceCreditLimitsApprove)
            || kind == ManualBankPayment && (source.Module != "finance" || source.ApproverPermission != FinancePermissionNames.ManualBankPaymentApprove)
            || kind == LogisticsCustomerReturn && (source.Module != "logistics" || source.ApproverPermission != LogisticsPermissionManifestV1.CustomerReturnsDecision)
            || kind == LogisticsDispatchNote && (source.Module != "logistics" || source.ApproverPermission != LogisticsPermissionManifestV1.DispatchNotesApprove)
            || kind == InventoryStockScrap && (source.Module != "inventory" || source.ApproverPermission != InventoryPermissionManifestV1.StockScrapApprove)
            || kind == InventoryStockCount && (source.Module != "inventory" || source.ApproverPermission != InventoryPermissionManifestV1.StockCountApprove)
            || kind == BankAccount && (source.Module != "finance" || source.ApproverPermission != ErpPermissions.FinanceBankAccountApprove)
            || kind == ProductPriceList && (source.Module != "product" || source.ApproverPermission != ProductPriceListPermissionsV1.Publish)
            || kind == ProductPackageStandard && (source.Module != "product" || source.ApproverPermission != ProductPackageStandardPermissionsV3.Approve)
            || kind == BankAccountIbanChange && (source.Module != "finance" || source.ApproverPermission != ErpPermissions.FinanceBankAccountApprove)
            || kind == SupplierReturnCostException && (source.Module != "purchasing" || source.ApproverPermission != PurchasingPermissionManifestV1.OrdersApprove)
            || kind is (CounterpartyTaxIdentity or CounterpartyLegalName) && source.Module != "counterparty"
            || kind == InventoryTransferOverage && (source.Module != "inventory" || source.ApproverPermission != InventoryPermissionManifestV1.StockTransferOverageApprove)
            || kind == LogisticsWeighingDifference && (source.Module != "logistics" || source.ApproverPermission != LogisticsPermissionManifestV1.WeighingDifferencesApprove)
            || kind == LogisticsPlanExcess && (source.Module != "logistics" || source.ApproverPermission != LogisticsPlanExcessV1.ApprovePermission)
            || kind == CounterpartyTaxIdentity && source.ApproverPermission != CounterpartyTaxIdentityPermissionsV1.Approve
            || kind == CounterpartyLegalName && source.ApproverPermission != CounterpartyLegalNamePermissionsV1.Approve)
            throw new WorkDecisionException(503);
        if (snapshot.Item is null || snapshot.CompanyId != companyId || snapshot.Item.ItemId != id || snapshot.Item.Kind != kind
            || snapshot.Item.Module != source.Module || string.IsNullOrWhiteSpace(snapshot.SourceVersion)
            || (string.IsNullOrWhiteSpace(snapshot.Item.PreparedBy)
                && !(kind == ManufacturingPlan && snapshot.Item.Module == "manufacturing"
                    && source.ApproverPermission == ManufacturingPermissionManifestV1.PlansApprove && snapshot.Item.PreparedBy is null)
                && !(kind == SalesRequest && snapshot.Item.Module == "sales"
                    && source.ApproverPermission == SalesPermissionManifestV1.RequestsApprove && snapshot.Item.PreparedBy is null
                    && ValidSalesRequestProof(kind, snapshot))
                && !(kind == SalesQuoteConversion && snapshot.Item.Module == "sales"
                    && source.ApproverPermission == SalesPermissionManifestV1.QuotesExpiredConversionApprove && snapshot.Item.PreparedBy is null
                    && ValidSalesQuoteConversionProof(kind, snapshot))
                && !(kind == SalesDiscount && snapshot.Item.Module == "sales"
                    && source.ApproverPermission == SalesPermissionManifestV1.OrdersDiscountExceptionApprove && snapshot.Item.PreparedBy is null
                    && ValidSalesDiscountProof(kind, snapshot)
                    && snapshot.SalesDiscountProof!.Lines.All(line => line.PriceListId is null))
                && !(kind == IdentityAccessGrant && snapshot.Item.Module == "identity"
                    && source.ApproverPermission == IdentityPermissionManifestV1.AccessApprove && snapshot.Item.PreparedBy is null
                    && snapshot.IdentityAccessGrantProof is { RequiresSecondApproval: false } && ValidIdentityAccessGrantProof(kind, snapshot)))
            || string.IsNullOrWhiteSpace(snapshot.Item.DocumentLabel)
            || snapshot.Item.References is null || snapshot.Item.References.Count > WorkInboxRulesV1.MaxReferencesPerItem
            || snapshot.Item.References.Any(item => !WorkInboxRulesV1.IsValidReference(item))
            || snapshot.Item.Rules is null || snapshot.Item.Rules.Count > WorkInboxRulesV1.MaxRulesPerItem
            || snapshot.Item.Rules.Any(rule => !WorkInboxRulesV1.IsValidRule(source.Module, rule, source.Kind))
            || !ValidSalesCustomerReturnProof(kind, snapshot)
            || !ValidSalesContractDiscountProof(kind, snapshot)
            || !ValidSalesRemainderChangeProof(kind, snapshot)
            || !ValidSalesRiskExceptionProof(kind, snapshot)
            || !ValidSalesOverDeliveryRequestProof(kind, snapshot)
            || !ValidSalesPriceFloorProof(kind, snapshot)
            || !ValidSalesDiscountProof(kind, snapshot)
            || !ValidSalesQuoteConversionProof(kind, snapshot)
            || !ValidSalesRequestProof(kind, snapshot)
            || !ValidIdentityAccessGrantProof(kind, snapshot)
            || !ValidCompanyTaxIdProof(kind, snapshot)
            || !ValidInventoryStockScrapProof(kind, snapshot)
            || !ValidInventoryStockCountProof(kind, snapshot)
            || !ValidBankAccountProof(kind, snapshot)
            || !ValidBankIbanProof(kind, snapshot)
            || kind == ManualBankPayment && !ValidManualBankPaymentSnapshot(snapshot)
            || !ValidCashReceiptSnapshot(kind, snapshot)
            || !ValidExpenseClaimSnapshot(kind, snapshot)
            || !ValidRecordedExpensePaymentSnapshot(kind, snapshot)
            || !ValidCashTransferSnapshot(kind, snapshot)
            || !ValidPartyCreditLimitProof(kind, snapshot)
            || !ValidOfficialImportProof(kind, snapshot)
            || !ValidOfficialSalesProof(kind, snapshot)
            || !ValidManualBankPaymentReversalProof(kind, snapshot)
            || !ValidManualReceiptReversalProof(kind, snapshot)
            || !ValidExpensePaymentProof(kind, snapshot)
            || !ValidBankCreditLimitProof(kind, snapshot)
            || !ValidOpeningBalanceProof(kind, snapshot)
            || !ValidSourceVoucherProof(kind, snapshot)
            || !ValidInventoryCostCancellationProof(kind, snapshot)
            || !ValidInventoryCostProof(kind, snapshot)
            || !ValidInvoiceLineCogsProof(kind, snapshot)
            || !ValidManufacturingCostDifferenceProof(kind, snapshot)
            || !ValidPostingAccountMappingProof(kind, snapshot)
            || !ValidApprovedSourceCatalogProof(kind, snapshot)
            || !ValidJournalReversalProof(kind, snapshot)
            || !ValidAccountingPeriodProof(kind, snapshot)
            || !ValidNormalJournalDraftProof(kind, snapshot)
            || !ValidGeneralManagerJournalProof(kind, snapshot)
            || !ValidCreditMovementProof(kind, snapshot)
            || !ValidCashExchangeBookValueProof(kind, snapshot)
            || !ValidProductPriceListProof(kind, snapshot)
            || !ValidProductPackageProof(kind, snapshot)
            || !ValidSupplierReturnProof(kind, snapshot)
            || !ValidCounterpartyIdentityProof(kind, snapshot)
            || !ValidLogisticsPlanExcessProof(kind, snapshot)
            || !ValidLogisticsWeighingProof(kind, snapshot)
            || !ValidLogisticsDispatchNoteProof(kind, snapshot)
            || !ValidLogisticsCustomerReturnProof(kind, snapshot)
            || (kind == InventoryTransferOverage ? !ValidInventoryTransferOverageProof(snapshot) : snapshot.InventoryTransferOverageProof is not null)
            || (kind == InventoryTransferLoss ? !ValidInventoryTransferLossProof(snapshot)
                : snapshot.InventoryTransferLoss is not null || snapshot.InventoryTransferLossProof is not null)
            || kind == ManufacturingPlan && snapshot.Pending
                && snapshot.Item.Rules.Any(rule => rule.RuleCode == "manufacturing.plan-reapproval-after-order-cancel")
                && snapshot.ManufacturingPlanReapproval is null
            || snapshot.ManufacturingPlanReapproval is { } options && (kind != ManufacturingPlan || !snapshot.Pending
                || !snapshot.Item.Rules.Any(rule => rule.RuleCode == "manufacturing.plan-reapproval-after-order-cancel")
                || options.ParentRollIds is not { Count: > 0 } || options.ParentRollIds.Contains(Guid.Empty)
                || options.ParentRollIds.Distinct().Count() != options.ParentRollIds.Count))
            throw new WorkDecisionException(503);
        // WRK-03 slice 3: the General Manager sources refuse an uncoded exclusion themselves; a coded one reads CanDecide false
        // and the owner's command refuses it (422).
        if (snapshot.Item.Excludes(actor) && !IsGeneralManagerJournalKind(kind)
            && !(kind == InventoryTransferLoss && MayReachHistoricalLossReceipt(snapshot, selectedLossRequestNumber, actor))
            && !(kind == InventoryTransferOverage && MayReachHistoricalOverageReceipt(snapshot, selectedOverageRequestNumber, actor)))
            throw new WorkDecisionException(403);
        return snapshot;
    }

    public async Task<WorkDecisionPreviewV1> PreviewAsync(string kind, Guid id, CancellationToken token)
    {
        var actor = user.UserId;
        var snapshot = await SnapshotAsync(kind, id, token);
        var rules = snapshot.Item.Rules;
        await RequireDecisionAuthorityAsync(kind,sources.Single(source => source.Kind == kind).ApproverPermission,snapshot.CompanyId,actor!,token);
        // SnapshotAsync validated the immutable binding; only this authorized human GET exposes the proposal.
        var logisticsPreview = snapshot.LogisticsPlanExcessProof is { } proposal && snapshot.LogisticsPlanExcess is { } logisticsOptions
            ? new WorkLogisticsPlanExcessPreviewV1(logisticsOptions.InstructionVersion, proposal.InstructionId, proposal.LineId,
                proposal.Quantity, proposal.Reason, proposal.ProposedBy, proposal.ProposedAtUtc)
            : null;
        var priceListPreview = kind == ProductPriceList ? await ProductPriceListHumanPreviewAsync(snapshot, actor!, token) : null;
        var ibanPreview = kind == BankAccountIbanChange ? await BankIbanHumanPreviewAsync(snapshot, actor!, token) : null;
        var officialSalesPreview = kind == OfficialSalesInvoice ? await OfficialSalesHumanPreviewAsync(snapshot, actor!, token) : null;
        var importPreview = kind == OfficialInvoiceImport ? await OfficialImportHumanPreviewAsync(snapshot, actor!, token) : null;
        var paymentReversalPreview = kind == ManualBankPaymentReversal ? await ManualBankPaymentReversalHumanPreviewAsync(snapshot, actor!, token) : null;
        var receiptReversalPreview = kind == ManualReceiptReversal ? await ManualReceiptReversalHumanPreviewAsync(snapshot, actor!, token) : null;
        var expensePreview = kind == ExpensePayment ? await ExpensePaymentHumanPreviewAsync(snapshot, actor!, token) : null;
        var identityPreview = kind == IdentityAccessGrant ? await IdentityAccessGrantHumanPreviewAsync(snapshot, actor!, token) : null;
        var salesQuoteConversionPreview = kind == SalesQuoteConversion ? await SalesQuoteConversionHumanPreviewAsync(snapshot, actor!, token) : null;
        var riskExceptionPreview = kind == SalesRiskException ? await SalesRiskExceptionHumanPreviewAsync(snapshot, actor!, token) : null;
        var overDeliveryPreview = kind == SalesOverDeliveryRequest ? await SalesOverDeliveryRequestHumanPreviewAsync(snapshot, actor!, token) : null;
        var salesRequestPreview = kind == SalesRequest ? await SalesRequestHumanPreviewAsync(snapshot, actor!, token) : null;
        var companyTaxIdPreview = kind == OrganizationCompanyTaxId ? await CompanyTaxIdHumanPreviewAsync(snapshot, actor!, token) : null;
        var sourceVoucherPreview = kind == SourceVoucher ? await SourceVoucherHumanPreviewAsync(snapshot, actor!, token) : null;
        var inventoryCostCancellationPreview = kind == InventoryCostCancellation ? await InventoryCostCancellationHumanPreviewAsync(snapshot, actor!, token) : null;
        var inventoryCostPreview = IsInventoryCostKind(kind) ? await InventoryCostHumanPreviewAsync(snapshot, actor!, token) : null;
        var invoiceLineCogsPreview = kind == InvoiceLineCogs ? await InvoiceLineCogsHumanPreviewAsync(snapshot, actor!, token) : null;
        var manufacturingCostDifferencePreview = kind == ManufacturingCostDifference ? await ManufacturingCostDifferenceHumanPreviewAsync(snapshot, actor!, token) : null;
        var postingAccountMappingPreview = kind == PostingAccountMapping ? await PostingAccountMappingHumanPreviewAsync(snapshot, actor!, token) : null;
        var approvedSourceCatalogPreview = kind == ApprovedSourceCatalog ? await ApprovedSourceCatalogHumanPreviewAsync(snapshot, actor!, token) : null;
        var journalReversalPreview = kind == JournalReversal ? await JournalReversalHumanPreviewAsync(snapshot, actor!, token) : null;
        var accountingPeriodOpeningPreview = kind == AccountingPeriodOpening ? await AccountingPeriodOpeningHumanPreviewAsync(snapshot, actor!, token) : null;
        var accountingPeriodReopeningPreview = kind == AccountingPeriodReopening ? await AccountingPeriodReopeningHumanPreviewAsync(snapshot, actor!, token) : null;
        var normalJournalDraftPreview = kind == NormalJournalDraft ? await NormalJournalDraftHumanPreviewAsync(snapshot, actor!, token) : null;
        var generalManagerJournalPreview = IsGeneralManagerJournalKind(kind) ? await GeneralManagerJournalHumanPreviewAsync(kind, snapshot, actor!, token) : null;
        var creditMovementPreview = kind == CreditMovement ? await CreditMovementHumanPreviewAsync(snapshot, actor!, token) : null;
        var cashExchangeBookValuePreview = kind == CashExchangeBookValue ? await CashExchangeBookValueHumanPreviewAsync(snapshot, actor!, token) : null;
        var bankCreditLimitPreview = kind == BankCreditLimit ? await BankCreditLimitHumanPreviewAsync(snapshot, actor!, token) : null;
        var openingPreview = kind is OpeningBalance or OpeningBalanceReversal ? await OpeningBalanceHumanPreviewAsync(snapshot, actor!, token) : null;
        // These exact-kind optional price disclosures are the final awaited read; no later await can re-expose revoked prices.
        var floorPreview = kind == SalesPriceFloor ? await SalesPriceFloorHumanPreviewAsync(snapshot, actor!, token) : null;
        var discountPreview = kind == SalesDiscount ? await SalesDiscountHumanPreviewAsync(snapshot, actor!, token) : null;
        // Preserve the native final persona fence: no authority await follows this exact-kind human read.
        var customerReturnPreview = kind == SalesCustomerReturn ? await SalesCustomerReturnHumanPreviewAsync(snapshot, actor!, token) : null;
        var contractDiscountPreview = kind == SalesContractDiscount ? await SalesContractDiscountHumanPreviewAsync(snapshot, actor!, token) : null;
        var remainderPreview = kind == SalesRemainderChange ? await SalesRemainderChangeHumanPreviewAsync(snapshot, actor!, token) : null;
        if (kind == OpeningCost && rules.Any(rule => rule.RuleCode == "inventory.opening-cost-unit-cost"))
        {
            // This exact-kind native image is the final await before releasing the optional cost row.
            if (!await ReadPricedDecisionDisclosureAsync(sources.Single(source => source.Kind == kind).ApproverPermission,
                ErpPermissions.InventoryAverageCostRead, snapshot.CompanyId, actor!, token))
                rules = rules.Where(rule => rule.RuleCode != "inventory.opening-cost-unit-cost").ToArray();
        }
        if (kind == SupplierReturnCostException)
        {
            var disclosed = await ReadPricedDecisionDisclosureAsync(sources.Single(source => source.Kind == kind).ApproverPermission,
                PurchasingPermissionManifestV1.OrdersPriceRead, snapshot.CompanyId, actor!, token);
            if (!disclosed)
                rules = rules.Select(rule => rule.RuleCode == "purchasing.supplier-return-manual-cost" ? rule with { Actual = null, Unit = null } : rule).ToArray();
            snapshot = snapshot with { Item = snapshot.Item with { Rules = rules } };
        }
        return new(snapshot.CompanyId, kind, id, snapshot.Item.DocumentLabel, snapshot.SourceVersion, snapshot.Pending,
            kind is ProductPackageStandard or InventoryStockScrap or InventoryStockCount or OpeningCost or PurchaseServiceOrder or PurchaseInvoiceVariance or InventoryTransferLoss or InventoryTransferOverage, snapshot.Item.References, rules, kind == SalesCustomerReturn ? customerReturnPreview!.RejectionSupported : kind == SalesContractDiscount ? contractDiscountPreview!.RejectionSupported : kind == SalesRemainderChange ? remainderPreview!.RejectionSupported : kind == SalesRiskException ? riskExceptionPreview!.RejectionSupported : kind == SalesOverDeliveryRequest ? overDeliveryPreview!.RejectionSupported && snapshot.SalesOverDeliveryRequestProof!.RequestVersion < long.MaxValue : kind == IdentityAccessGrant ? snapshot.Pending : kind == SalesQuoteConversion ? salesQuoteConversionPreview!.RejectionSupported && SalesQuoteConversionDecisionBindingV1.TryVersion(snapshot.SalesQuoteConversionProof!.RequestVersion, out var quoteRejectVersion) && quoteRejectVersion < long.MaxValue : kind == SalesRequest ? salesRequestPreview!.RejectionSupported : kind == JournalReversal ? snapshot.Pending : IsGeneralManagerJournalKind(kind) ? snapshot.Pending : kind is not (SalesDiscount or SalesPriceFloor or SourceVoucher or InventoryCostCancellation or InvoicedShipmentCost or PurchaseCostDifference or InvoiceLineCogs or ManufacturingCostDifference or PostingAccountMapping or ApprovedSourceCatalog or AccountingPeriodOpening or AccountingPeriodReopening or NormalJournalDraft or ExpensePayment or OfficialInvoiceImport or PurchaseServiceOrder or PurchaseInvoiceVariance or LogisticsPlanExcess or LogisticsWeighingDifference or LogisticsDispatchNote or BankAccount or BankAccountIbanChange or ManualBankPayment or ProductPriceList)
                && !(kind == ManufacturingPlan && rules.Any(rule => rule.RuleCode == "manufacturing.plan-reapproval-after-order-cancel")),
            snapshot.ManufacturingPlanReapproval, snapshot.InventoryTransferLoss,
            snapshot.CounterpartyTaxIdentityChange, snapshot.CounterpartyLegalNameChange, logisticsPreview,
            kind == InventoryTransferOverage ? OveragePreview(snapshot) : null,
            kind == LogisticsWeighingDifference ? WeighingHumanPreview(snapshot.LogisticsWeighingDifferenceProof!) : null,
            kind == SupplierReturnCostException ? SupplierReturnHumanPreview(snapshot) : null,
            kind == InventoryStockCount ? snapshot.InventoryStockCountProof!.Count : null,
            kind == BankAccount ? BankAccountHumanPreview(snapshot) : null,
            kind == InventoryStockScrap ? snapshot.InventoryStockScrapProof?.Scrap : null,
            kind == LogisticsDispatchNote ? snapshot.LogisticsDispatchNoteProof!.Note : null,
            kind == LogisticsCustomerReturn ? snapshot.LogisticsCustomerReturnProof!.Return : null,
            kind == SalesCustomerReturn ? customerReturnPreview!.ApprovalSupported : kind == SalesContractDiscount ? contractDiscountPreview!.ApprovalSupported : kind == SalesRemainderChange ? remainderPreview!.ApprovalSupported : kind == SalesRiskException ? riskExceptionPreview!.ApprovalSupported
                : kind == SalesDiscount ? discountPreview!.ApprovalSupported
                : kind == SalesOverDeliveryRequest ? overDeliveryPreview!.ApprovalSupported && snapshot.SalesOverDeliveryRequestProof!.RequestVersion < long.MaxValue
                : kind == SalesPriceFloor ? floorPreview!.ApprovalSupported
                : kind == IdentityAccessGrant ? snapshot.Pending && identityPreview!.TargetActive && identityPreview.RoleActive
                && IdentityAccessGrantDecisionBindingV1.TryVersion(snapshot.SourceVersion, out var identityVersion) && identityVersion < long.MaxValue
                : kind == SalesQuoteConversion ? salesQuoteConversionPreview!.ApprovalSupported && SalesQuoteConversionDecisionBindingV1.TryVersion(snapshot.SourceVersion, out var quoteApproveVersion) && quoteApproveVersion < long.MaxValue
                : kind == SalesRequest ? salesRequestPreview!.ApprovalSupported
                : kind == LogisticsCustomerReturn ? snapshot.LogisticsCustomerReturnProof!.Return.QuantityUnit == "Kilogram" || snapshot.LogisticsCustomerReturnProof.Return.Weighing is not null
                : kind == CashExchangeBookValue ? cashExchangeBookValuePreview!.Proposal.TargetFunctionalValueTl is not null
                : kind == AccountingPeriodReopening ? !accountingPeriodReopeningPreview!.LaterPeriodClosed
                : IsGeneralManagerJournalKind(kind) ? snapshot.Pending
                : kind == OrganizationCompanyTaxId ? companyTaxIdPreview!.IsCurrent && companyTaxIdPreview.CompanyVersion != long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            ibanPreview, kind == ProductPackageStandard ? snapshot.ProductPackageStandardProof!.Table : null, priceListPreview,
            kind == PartyCreditLimit ? snapshot.PartyCreditLimitProof!.Proposal : null, importPreview, officialSalesPreview, paymentReversalPreview, receiptReversalPreview, expensePreview, bankCreditLimitPreview, openingPreview, creditMovementPreview, cashExchangeBookValuePreview, normalJournalDraftPreview, accountingPeriodOpeningPreview, accountingPeriodReopeningPreview, journalReversalPreview, approvedSourceCatalogPreview, postingAccountMappingPreview, manufacturingCostDifferencePreview) { GeneralManagerJournal = generalManagerJournalPreview, InvoiceLineCogs = invoiceLineCogsPreview, InventoryCost = inventoryCostPreview, InventoryCostCancellation = inventoryCostCancellationPreview, SourceVoucher = sourceVoucherPreview, OrganizationCompanyTaxId = companyTaxIdPreview, SalesRequest = salesRequestPreview, SalesQuoteConversion = salesQuoteConversionPreview, IdentityAccessGrant = identityPreview, SalesPriceFloor = floorPreview, SalesDiscount = discountPreview, SalesOverDeliveryRequest = overDeliveryPreview, SalesRiskException = riskExceptionPreview, SalesRemainderChange = remainderPreview, SalesContractDiscount = contractDiscountPreview, SalesCustomerReturn = customerReturnPreview, InventoryBaseUnitStockScrap = kind == InventoryStockScrap ? snapshot.InventoryBaseUnitStockScrapProof?.Scrap : null };
    }

    public async Task<WorkDecisionResultV1> DecideAsync(string kind, Guid id, WorkDecisionRequestV1 request, string key, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(delegations); // Retain the existing constructor contract; execution uses a lifetime participant.
        if (!ValidSalesCustomerReturnRequest(kind, request)
            || !ValidSalesContractDiscountRequest(kind, request)
            || !ValidSalesRemainderChangeRequest(kind, request)
            || !ValidSalesRiskExceptionRequest(kind, request)
            || !ValidSalesDiscountRequest(kind, request)
            || !ValidSalesOverDeliveryRequestRequest(kind, request)
            || !ValidSalesPriceFloorRequest(kind, request)
            || !ValidSalesQuoteConversionRequest(kind, request)
            || !ValidIdentityAccessGrantRequest(kind, request)
            || !ValidSalesRequestRequest(kind, request)
            || !ValidCompanyTaxIdRequest(kind, request)
            || !ValidSourceVoucherRequest(kind, request)
            || !ValidInventoryCostCancellationRequest(kind, request)
            || !ValidInventoryCostRequest(kind, request)
            || !ValidInvoiceLineCogsRequest(kind, request)
            || !ValidManufacturingCostDifferenceRequest(kind, request)
            || !ValidPostingAccountMappingRequest(kind, request)
            || !ValidApprovedSourceCatalogRequest(kind, request)
            || kind == JournalReversal && !ValidJournalReversalRequest(request)
            || !ValidAccountingPeriodRequest(kind, request)
            || kind == NormalJournalDraft && !ValidNormalJournalDraftRequest(request)
            || IsGeneralManagerJournalKind(kind) && !ValidGeneralManagerJournalRequest(kind, request)
            || request.NormalJournalDraft is not null && kind != NormalJournalDraft
            || kind == CreditMovement && !ValidCreditMovementRequest(request)
            || kind == CashExchangeBookValue && !ValidCashExchangeBookValueRequest(request)
            || kind == BankCreditLimit && !ValidBankCreditLimitRequest(request)
            || kind is (OpeningBalance or OpeningBalanceReversal) && !ValidOpeningBalanceRequest(kind, request))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind == ExpensePayment && (!request.Approve || request.Reason is not null || !ExpensePaymentVersion(request.ExpectedVersion, out _, increment: true)))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind is ManualBankPaymentReversal or ManualReceiptReversal && !ValidNativeReversalRequest(request))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind == CashReceipt && !ValidCashReceiptRequest(request))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind == ExpenseClaim && !ValidExpenseClaimRequest(request))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind == RecordedExpensePayment && !ValidRecordedExpensePaymentRequest(request))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind == CashTransfer && !ValidCashTransferRequest(request))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind == OfficialSalesInvoice && !ValidOfficialSalesRequest(request))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind == OfficialInvoiceImport && (!request.Approve || request.Reason is not null || request.ExpectedVersion != "1"))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind == ProductPriceList && (!request.Approve || request.Reason is not null || !PriceListHeaderVersion(request.ExpectedVersion, out _)))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind == BankAccountIbanChange && (!request.Approve || request.Reason is not null || !BankAccountVersion(request.ExpectedVersion)))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind == SalesDiscount)
            request = request with { SalesDiscount = new(Array.AsReadOnly(request.SalesDiscount!.Lines.ToArray())) };
        if (kind == SalesPriceFloor)
            request = request with { SalesPriceFloor = new(Array.AsReadOnly(request.SalesPriceFloor!.Lines.ToArray())) };
        var actor = user.UserId;
        var snapshot = await SnapshotAsync(kind, id, token, request.InventoryTransferLoss?.RequestNumber, request.InventoryTransferOverage?.RequestNumber,
            kind is SalesCustomerReturn or SalesContractDiscount or SalesRemainderChange or SalesRiskException or SalesDiscount or SalesOverDeliveryRequest or SalesPriceFloor or BankAccountIbanChange or ProductPriceList or InventoryCostCancellation ? request.ExpectedVersion : null);
        if (user.UserId != actor) throw new WorkDecisionException(403);
        if (kind == PartyCreditLimit && !ValidPartyCreditLimitRequest(request)
            || request.ProductPackageStandard is not null && kind != ProductPackageStandard
            || kind == ProductPackageStandard && !ValidProductPackageRequest(request)
            || request.LogisticsCustomerReturn is not null && kind != LogisticsCustomerReturn
            || kind == LogisticsCustomerReturn && !ValidLogisticsCustomerReturnRequest(request)
            || kind == LogisticsDispatchNote && (!request.Approve || request.Reason is not null || !DispatchVersion(request.ExpectedVersion, increment: true))
            || kind == ManualBankPayment && (!request.Approve || request.Reason is not null || !BankAccountVersion(request.ExpectedVersion))
            || kind == BankAccount && (!request.Approve || request.Reason is not null || !BankAccountVersion(request.ExpectedVersion))
            || request.SupplierReturnCostException is not null && kind != SupplierReturnCostException
            || kind == SupplierReturnCostException && !ValidSupplierReturnRequest(snapshot, request)
            || kind == LogisticsWeighingDifference && (!request.Approve || request.Reason is not null || !PositiveWeighingVersion(request.ExpectedVersion))
            || request.InventoryTransferOverage is not null && kind != InventoryTransferOverage
            || kind == InventoryTransferOverage && request.InventoryTransferOverage is null
            || request.LogisticsPlanExcess is not null && kind != LogisticsPlanExcess
            || kind == LogisticsPlanExcess && (request.LogisticsPlanExcess is null || !request.Approve || request.Reason is not null
                || !PositiveLogisticsPlanVersion(request.ExpectedVersion) || !PositiveLogisticsPlanVersion(request.LogisticsPlanExcess.ExpectedInstructionVersion))
            || kind == InventoryTransferOverage && InventoryTransferReceiptApiV1.NormalizeText(request.Reason) is null
            || request.InventoryTransferLoss is not null && kind != InventoryTransferLoss
            || kind == InventoryTransferLoss && (request.InventoryTransferLoss is null || request.ManufacturingPlanReapproval is not null)
            || request.ManufacturingPlanReapproval is not null && (kind != ManufacturingPlan || !request.Approve)
            || kind is (PurchaseServiceOrder or PurchaseInvoiceVariance) && !request.Approve
            // KLN-D130: a purchase order rejection carries a non-blank reason; its 4000-character bound is the owner's.
            || kind == PurchaseOrder && !request.Approve && string.IsNullOrWhiteSpace(request.Reason)
            || string.IsNullOrWhiteSpace(request.ExpectedVersion) || request.ExpectedVersion.Length > 128
            || (kind == OpeningCost && request.ExpectedVersion != snapshot.SourceVersion)
            || ((kind is OpeningCost or InventoryTransferLoss || !request.Approve && kind is not (SalesCustomerReturn or SalesContractDiscount or SalesRemainderChange or SalesRiskException or SalesOverDeliveryRequest or SalesQuoteConversion or SalesRequest or OrganizationCompanyTaxId or CreditMovement or CashExchangeBookValue or BankCreditLimit or ManualBankPaymentReversal or ManualReceiptReversal or CashReceipt or ExpenseClaim or RecordedExpensePayment or CashTransfer or OfficialSalesInvoice or SalesOrder or SalesInvoice or SalesSubcontractInvoice or PurchaseRequest or PurchaseOrder or PurchaseGoodsReceiptBatch or ManufacturingPlan or ProductPackageStandard or LogisticsCustomerReturn or CounterpartyTaxIdentity or CounterpartyLegalName or InventoryTransferOverage or InventoryStockCount or InventoryStockScrap)) && (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 500))
            || (kind is not (OrganizationCompanyTaxId or ProductPackageStandard or InventoryStockScrap or InventoryStockCount or OpeningCost or SupplierReturnCostException or PurchaseServiceOrder or PurchaseInvoiceVariance or PurchaseGoodsReceiptBatch or InventoryTransferLoss or InventoryTransferOverage or LogisticsCustomerReturn or CounterpartyTaxIdentity or CounterpartyLegalName) && request.Approve && request.Reason is not null)) throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind is InventoryStockCount or InventoryStockScrap && (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000))
            throw new WorkDecisionException(400, "work_decision_invalid");
        if (kind is InventoryStockCount or InventoryStockScrap && request.ExpectedVersion != "1")
            throw new WorkDecisionException(409, "work_decision_version_conflict");
        if (kind is CounterpartyTaxIdentity or CounterpartyLegalName && request.Reason?.Trim().Length > 1000)
            throw new WorkDecisionException(400, "work_decision_invalid");
        // A retained receipt targets the old request's maker, not the maker of a later request
        // on the same hashed inbox item. All other item scope/exclusions and live delegation checks remain unchanged.
        var verificationItem = kind == InventoryTransferLoss && MayReachHistoricalLossReceipt(snapshot, request.InventoryTransferLoss?.RequestNumber, actor!)
            ? snapshot.Item with { PreparedBy = snapshot.InventoryTransferLossProof!.Requests.Single(row => row.RequestNumber == request.InventoryTransferLoss!.RequestNumber).PreparedBy }
            : kind == InventoryTransferOverage && MayReachHistoricalOverageReceipt(snapshot, request.InventoryTransferOverage?.RequestNumber, actor!)
                ? snapshot.Item with { PreparedBy = snapshot.InventoryTransferOverageProof!.Requests.Single(row => row.RequestNumber == request.InventoryTransferOverage!.RequestNumber).PreparedBy }
                : snapshot.Item;
        IWorkDecisionDelegationLeaseV1? borrowed = null;
        if (request.DelegationId is { } delegationId)
        {
            if (delegationLeases is null) throw new WorkDecisionException(503);
            var owners = sources.Where(source => source.Kind == kind).ToArray();
            if (owners.Length != 1) throw new WorkDecisionException(503);
            borrowed = await delegationLeases.OpenAsync(delegationId, owners[0], verificationItem, token);
        }
        using var borrowedLifetime = borrowed;
        var releasedResult = await ExecuteNativeAsync();
        // The native owner has completed its own commit/rollback AND async cleanup. Read locks remain
        // held here; the last release check performs no await and never rolls back a committed receipt.
        borrowed?.RequireOwnerCompleted(token);
        return releasedResult;

        async Task<WorkDecisionResultV1> ExecuteNativeAsync()
        {
        async Task<bool> Verify(CancellationToken ct)
        {
            // Preserve this purpose's existing human Read+Publish boundary at the native owned commit fences too.
            // The existing AsyncLocal execution-fence guard permits these real authority reads without recursion.
            if (kind == ProductPriceList)
            {
                try { await RequireDecisionAuthorityAsync(kind, ProductPriceListPermissionsV1.Publish, snapshot.CompanyId, actor!, ct); }
                catch (WorkDecisionException error) when (error.Status is 401 or 403) { return false; }
            }
            borrowed?.RequireCurrent(ct);
            return request.DelegationId is null || borrowed is not null;
        }
        if (!await Verify(token)) throw new WorkDecisionException(403);
        using var lease = executionFence.Enter(Verify, borrowed is null ? null : borrowed.RequireCurrent);
        if (PurchaseOrderLineKinds.Contains(kind)) return await DecidePurchaseOrderLineAsync(kind, id, request, key, snapshot, token);
        if (kind == SalesCustomerReturn)
            return await DecideSalesCustomerReturnAsync(id, request, key, snapshot, actor!, token);
        if (kind == SalesContractDiscount)
            return await DecideSalesContractDiscountAsync(id, request, key, snapshot, actor!, token);
        if (kind == SalesRemainderChange)
            return await DecideSalesRemainderChangeAsync(id, request, key, snapshot, actor!, token);
        if (kind == SalesRiskException)
            return await DecideSalesRiskExceptionAsync(id, request, key, snapshot, actor!, token);
        if (kind == SalesDiscount)
            return await DecideSalesDiscountAsync(id, request, key, snapshot, actor!, token);
        if (kind == SalesOverDeliveryRequest)
            return await DecideSalesOverDeliveryRequestAsync(id, request, key, snapshot, actor!, token);
        if (kind == SalesPriceFloor)
            return await DecideSalesPriceFloorAsync(id, request, key, snapshot, actor!, token);
        if (kind == IdentityAccessGrant)
            return await DecideIdentityAccessGrantAsync(id, request, key, snapshot, actor!, token);
        if (kind == SalesQuoteConversion)
            return await DecideSalesQuoteConversionAsync(id, request, key, snapshot, actor!, token);
        if (kind == SalesRequest)
            return await DecideSalesRequestAsync(id, request, key, snapshot, actor!, token);
        if (kind == OrganizationCompanyTaxId)
            return await DecideCompanyTaxIdAsync(id, request, key, snapshot, actor!, token);
        if (kind == SourceVoucher)
            return await DecideSourceVoucherAsync(id, request, key, snapshot, actor!, token);
        if (kind == InventoryCostCancellation)
            return await DecideInventoryCostCancellationAsync(id, request, key, snapshot, actor!, token);
        if (IsInventoryCostKind(kind))
            return await DecideInventoryCostAsync(id, request, key, snapshot, actor!, token);
        if (kind == InvoiceLineCogs)
            return await DecideInvoiceLineCogsAsync(id, request, key, snapshot, actor!, token);
        if (kind == ManufacturingCostDifference)
            return await DecideManufacturingCostDifferenceAsync(id, request, key, snapshot, actor!, token);
        if (kind == PostingAccountMapping)
            return await DecidePostingAccountMappingAsync(id, request, key, snapshot, actor!, token);
        if (kind == ApprovedSourceCatalog)
            return await DecideApprovedSourceCatalogAsync(id, request, key, snapshot, actor!, token);
        if (kind == JournalReversal)
            return await DecideJournalReversalAsync(id, request, key, snapshot, actor!, token);
        if (kind is AccountingPeriodOpening or AccountingPeriodReopening)
            return await DecideAccountingPeriodAsync(kind, id, request, key, snapshot, actor!, token);
        if (kind == NormalJournalDraft)
            return await DecideNormalJournalDraftAsync(id, request, key, snapshot, actor!, token);
        if (IsGeneralManagerJournalKind(kind))
            return await DecideGeneralManagerJournalAsync(kind, id, request, key, snapshot, actor!, token);
        if (kind == CreditMovement)
            return await DecideCreditMovementAsync(id, request, key, snapshot, actor!, token);
        if (kind == CashExchangeBookValue)
            return await DecideCashExchangeBookValueAsync(id, request, key, snapshot, actor!, token);
        if (kind == BankCreditLimit)
            return await DecideBankCreditLimitAsync(id, request, key, snapshot, actor!, token);
        if (kind is OpeningBalance or OpeningBalanceReversal)
            return await DecideOpeningBalanceAsync(kind, id, request, key, snapshot, actor!, token);
        if (kind == ExpensePayment)
            return await DecideExpensePaymentAsync(id, request, key, snapshot, actor!, token);
        if (kind == ManualBankPaymentReversal)
            return await DecideManualBankPaymentReversalAsync(id, request, key, snapshot, actor!, token);
        if (kind == ManualReceiptReversal)
            return await DecideManualReceiptReversalAsync(id, request, key, snapshot, actor!, token);
        if (kind == CashReceipt)
            return await DecideCashReceiptAsync(id, request, key, snapshot, actor!, token);
        if (kind == ExpenseClaim)
            return await DecideExpenseClaimAsync(id, request, key, snapshot, actor!, token);
        if (kind == RecordedExpensePayment)
            return await DecideRecordedExpensePaymentAsync(id, request, key, snapshot, actor!, token);
        if (kind == CashTransfer)
            return await DecideCashTransferAsync(id, request, key, snapshot, actor!, token);
        if (kind == OfficialSalesInvoice)
            return await DecideOfficialSalesAsync(id, request, key, snapshot, actor!, token);
        if (kind == OfficialInvoiceImport)
            return await DecideOfficialImportAsync(id, request, key, snapshot, actor!, token);
        if (kind == PartyCreditLimit)
            return await DecidePartyCreditLimitAsync(id, request, key, snapshot, actor!, token);
        if (kind == ProductPriceList)
            return await DecideProductPriceListAsync(id, request, key, snapshot, actor!, token);
        if (kind == ProductPackageStandard)
            return await DecideProductPackageStandardAsync(id, request, key, snapshot, actor!, token);
        if (kind == LogisticsCustomerReturn)
            return await DecideLogisticsCustomerReturnAsync(id, request, key, snapshot, actor!, token);
        if (kind == LogisticsDispatchNote)
            return await DecideLogisticsDispatchNoteAsync(id, request, key, snapshot, actor!, token);
        if (kind == InventoryStockScrap)
            return await DecideInventoryStockScrapAsync(id, request, key, snapshot, actor!, token);
        if (kind == InventoryStockCount)
            return await DecideInventoryStockCountAsync(id, request, key, snapshot, actor!, token);
        if (kind == ManualBankPayment)
            return await DecideManualBankPaymentAsync(id, request, key, snapshot, actor!, token);
        if (kind == BankAccount)
            return await DecideBankAccountAsync(id, request, key, snapshot, actor!, token);
        if (kind == BankAccountIbanChange)
            return await DecideBankIbanAsync(id, request, key, snapshot, actor!, token);
        if (kind == SupplierReturnCostException)
            return await DecideSupplierReturnAsync(id, request, key, snapshot, actor!, token);
        if (kind == LogisticsWeighingDifference)
            return await DecideLogisticsWeighingDifferenceAsync(id, request, key, snapshot, actor!, token);
        if (kind == LogisticsPlanExcess)
            return await DecideLogisticsPlanExcessAsync(id, request, key, snapshot, actor!, token);
        if (kind is CounterpartyTaxIdentity or CounterpartyLegalName)
            return await DecideCounterpartyIdentityAsync(kind, id, request, key, snapshot, actor!, token);
        if (kind == InventoryTransferOverage)
            return await DecideInventoryTransferOverageAsync(id, request, key, snapshot, actor!, token);
        if (kind == InventoryTransferLoss)
            return await DecideInventoryTransferLossAsync(id, request, key, snapshot, actor, token);
        if (kind == ManufacturingPlan)
            return await DecideManufacturingPlanAsync(id, request, key, snapshot, actor, token);
        if (kind == PurchaseGoodsReceiptBatch)
        {
            if (goodsReceiptBatches is null) throw new WorkDecisionException(503);
            // The native batch command owns both identities. Never accept an order supplied by the caller
            // or infer it from a URL: only the company-bound owner's snapshot supplies this reference.
            var orders = snapshot.Item.References.Where(reference => reference.Role == "purchase-order").ToArray();
            if (orders.Length != 1 || orders[0].RecordId is not { } orderId || orderId == Guid.Empty)
                throw new WorkDecisionException(503);
            try
            {
                var body = new DecidePurchaseGoodsReceiptBatchV1(request.ExpectedVersion, request.Reason);
                var batchMetadata = new PurchasingCommandMetadata(key, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow);
                var answer = request.Approve
                    ? await goodsReceiptBatches.ApproveGoodsReceiptBatchAsync(orderId, id, body, batchMetadata, token)
                    : await goodsReceiptBatches.RejectGoodsReceiptBatchAsync(orderId, id, body, batchMetadata, token);
                // Posted/Rejected decisions are immutable native outcomes, including a success replay.
                // A pending, foreign, contradictory or malformed owner answer is never Work success.
                if (answer?.Batch is not { } batch || batch.CompanyId != snapshot.CompanyId || batch.BatchId != id
                    || batch.PurchaseOrderId != orderId || batch.Status != (request.Approve ? "Posted" : "Rejected")
                    || !long.TryParse(batch.Version, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var version)
                    || version < 2 || version.ToString(System.Globalization.CultureInfo.InvariantCulture) != batch.Version
                    || !long.TryParse(request.ExpectedVersion, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var expected)
                    || expected < 1 || expected == long.MaxValue || version != expected + 1
                    || batch.DecidedBy != actor || batch.DecidedAtUtc is null || batch.DecidedAtUtc == default(DateTimeOffset)
                    || batch.DecidedAtUtc.Value.Offset != TimeSpan.Zero || batch.PreparedBy == actor
                    || string.IsNullOrWhiteSpace(batch.PreparedBy) || string.IsNullOrWhiteSpace(answer.OriginalCorrelationId)
                    || (request.Approve ? batch.DecisionReason is not null : string.IsNullOrWhiteSpace(batch.DecisionReason)
                        || !string.Equals(batch.DecisionReason, request.Reason?.Trim(), StringComparison.Ordinal)))
                    throw new WorkDecisionException(503);
                return new(snapshot.CompanyId, kind, id, batch.Status, answer.IsReplay, answer.OriginalCorrelationId);
            }
            catch (PurchasingServiceException error)
            { throw new WorkDecisionException(error.Status, error.Code, error.IsReplay, error.OriginalCorrelationId); }
        }
        if (kind == PurchaseInvoiceVariance)
        {
            if (purchaseInvoiceWorkflow is null) throw new WorkDecisionException(503);
            try
            {
                var answer = await purchaseInvoiceWorkflow.ApproveVarianceAsync(id, new(request.ExpectedVersion, request.Reason!),
                    new(key, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow), token);
                if (answer.Invoice.Id != id || answer.Invoice.CompanyId != snapshot.CompanyId
                    || answer.Invoice.Status != GoymenERP.Modules.Purchasing.Domain.Invoices.PurchaseIncomingInvoiceStatus.Matched
                    || answer.Invoice.VarianceDecision is null) throw new WorkDecisionException(503);
                return new(snapshot.CompanyId, kind, id, answer.Invoice.Status.ToString(), answer.IsReplay, answer.OriginalCorrelationId);
            }
            catch (PurchasingServiceException error)
            { throw new WorkDecisionException(error.Status, error.Code, error.IsReplay, error.OriginalCorrelationId); }
        }
        if (kind == PurchaseServiceOrder)
        {
            if (purchasingServiceOrders is null) throw new WorkDecisionException(503);
            try
            {
                var answer = await purchasingServiceOrders.ApproveAsync(id,
                    new(request.ExpectedVersion, request.Reason!),
                    new(key, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow), token);
                if (answer.Order.OrderId != id || answer.Order.CompanyId != snapshot.CompanyId) throw new WorkDecisionException(503);
                return new(snapshot.CompanyId, kind, id, answer.Order.Status, answer.IsReplay, answer.OriginalCorrelationId);
            }
            catch (PurchasingServiceException error)
            { throw new WorkDecisionException(error.Status, error.Code, error.IsReplay, error.OriginalCorrelationId); }
        }
        if (kind is PurchaseRequest or PurchaseOrder)
        {
            if (purchasing is null) throw new WorkDecisionException(503);
            var purchasingMetadata = new PurchasingCommandMetadata(key, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow);
            try
            {
                if (kind == PurchaseOrder)
                {
                    // KLN-D130: the owner's rejection returns the Draft to its preparer (native reason bound, maker exclusion, terminal
                    // refusals and receipt). Cancellation remains a separate native workflow, never a rejection.
                    var order = request.Approve
                        ? await purchasing.ApproveOrderAsync(id, new(request.ExpectedVersion), purchasingMetadata, token)
                        : await purchasing.RejectOrderAsync(id, new(request.ExpectedVersion, request.Reason!), purchasingMetadata, token);
                    if (order.Detail.Order.Id != id || order.Detail.Order.CompanyId != snapshot.CompanyId) throw new WorkDecisionException(503);
                    return new(snapshot.CompanyId, kind, id, order.Detail.Order.Status, order.IsReplay, order.OriginalCorrelationId);
                }
                // Native validation retains its 4000-character reason limit, terminal state/version refusals,
                // maker/submitter exclusion and original receipt. Never reinterpret cancellation as rejection.
                var answer = request.Approve
                    ? await purchasing.ApproveRequestAsync(id, new(request.ExpectedVersion), purchasingMetadata, token)
                    : await purchasing.RejectRequestAsync(id, new(request.ExpectedVersion, request.Reason!), purchasingMetadata, token);
                if (answer.Detail.Request.Id != id || answer.Detail.Request.CompanyId != snapshot.CompanyId) throw new WorkDecisionException(503);
                return new(snapshot.CompanyId, kind, id, answer.Detail.Request.Status, answer.IsReplay, answer.OriginalCorrelationId);
            }
            catch (PurchasingServiceException error)
            { throw new WorkDecisionException(error.Status, error.Code, error.IsReplay, error.OriginalCorrelationId); }
        }
        if(kind is SalesOrder or SalesInvoice or SalesSubcontractInvoice)
        {
            var salesMetadata=new SalesCommandMetadata(key,correlation.CorrelationId,correlation.CausationId,DateTimeOffset.UtcNow);
            var body=new SalesDraftStateCommandRequest(request.ExpectedVersion,request.Reason);
            try
            {
                if(kind==SalesOrder)
                {
                    if(salesOrders is null)throw new WorkDecisionException(503);
                    var answer=request.Approve?await salesOrders.ApproveDraftAsync(id,body,salesMetadata,token):await salesOrders.RejectDraftAsync(id,body,salesMetadata,token);
                    if(answer.Detail.Draft.Id!=id||answer.Detail.Draft.CompanyId!=snapshot.CompanyId)throw new WorkDecisionException(503);
                    return new(snapshot.CompanyId,kind,id,answer.Detail.Draft.ApprovalState,answer.IsReplay,answer.OriginalCorrelationId);
                }
                if(kind==SalesSubcontractInvoice)
                {
                    if(subcontractInvoices is null)throw new WorkDecisionException(503);
                    var answer=request.Approve?await subcontractInvoices.ApproveSubcontractInvoiceAsync(id,body,salesMetadata,token)
                        :await subcontractInvoices.RejectSubcontractInvoiceAsync(id,body,salesMetadata,token);
                    if(answer.Invoice.Id!=id)throw new WorkDecisionException(503);
                    return new(snapshot.CompanyId,kind,id,answer.Invoice.State,answer.IsReplay,answer.OriginalCorrelationId);
                }
                if(salesInvoices is null)throw new WorkDecisionException(503);
                var invoice=request.Approve?await salesInvoices.ApproveInvoiceAsync(id,body,salesMetadata,token):await salesInvoices.RejectInvoiceAsync(id,body,salesMetadata,token);
                if(invoice.Invoice.Id!=id)throw new WorkDecisionException(503);
                return new(snapshot.CompanyId,kind,id,invoice.Invoice.State,invoice.IsReplay,invoice.OriginalCorrelationId);
            }
            catch(SalesDraftServiceException error){throw new WorkDecisionException(error.Status,error.Code,error.IsReplay,error.OriginalCorrelationId);}
        }
        if (kind == OpeningCost)
        {
            var value = await openingCost.DecideAsync(id,
                new(request.Approve ? InventoryOpeningCostDecisionKindV1.Approve : InventoryOpeningCostDecisionKindV1.Reject, request.Reason!),
                new(actor!, "", [], correlation.CorrelationId, correlation.CausationId, key, correlation.SourceChannel,
                    correlation.ClientIpAddress, correlation.UserAgent), token);
            if (value.OpeningCost.CompanyId != snapshot.CompanyId || value.OpeningCost.OpeningCostId != id) throw new WorkDecisionException(503);
            return new(snapshot.CompanyId, kind, id, value.OpeningCost.Status, value.IsReplay, value.OriginalCorrelationId);
        }
        var context = new FinanceContext(snapshot.CompanyId, actor!, correlation.CorrelationId, correlation.CausationId);
        var metadata = new CommandMetadata(key);
        if (kind == CreditAccount)
        {
            if (credits is null) throw new WorkDecisionException(503);
            var answer = request.Approve
                ? await credits.ApproveAsync(context, metadata, new(id, request.ExpectedVersion), token)
                : await credits.RejectAsync(context, metadata, new(id, request.ExpectedVersion, request.Reason!), token);
            if (answer.Outcome != CommandOutcome.Succeeded)
                throw new WorkDecisionException(answer.Outcome switch { CommandOutcome.Denied => 403, CommandOutcome.Unavailable => 503,
                    CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => 409, _ => 422 },
                    answer.Issues.FirstOrDefault()?.Code, answer.IsReplay, answer.OriginalCorrelationId);
            if (answer.Resource is not { } credit || credit.CompanyId != snapshot.CompanyId || credit.Id != id) throw new WorkDecisionException(503);
            return new(snapshot.CompanyId, kind, id, credit.Status.ToString(), answer.IsReplay, answer.OriginalCorrelationId);
        }
        CashAccountCommandResult result;
        if (kind == "finance.cash-account.v1")
            result = request.Approve ? await cash.ApproveAsync(context, metadata, new(id, request.ExpectedVersion), token)
                : await cash.RejectAsync(context, metadata, new(id, request.ExpectedVersion, request.Reason!), token);
        else
        {
            var change = kind == "finance.cash-account-passivation.v1" ? CashAccountStateChange.Passivation : CashAccountStateChange.Reactivation;
            result = request.Approve ? await cash.ApproveStateChangeAsync(context, metadata, change, new(id, request.ExpectedVersion), token)
                : await cash.RejectStateChangeAsync(context, metadata, change, new(id, request.ExpectedVersion, request.Reason!), token);
        }
        if (result.Outcome != CommandOutcome.Succeeded)
            throw new WorkDecisionException(result.Outcome switch { CommandOutcome.Denied => 403, CommandOutcome.Unavailable => 503,
                CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => 409, _ => 422 },
                result.Issues.FirstOrDefault()?.Code, result.IsReplay, result.OriginalCorrelationId);
        if (result.Resource is not { } account || account.CompanyId != snapshot.CompanyId || account.Id != id) throw new WorkDecisionException(503);
        return new(snapshot.CompanyId, kind, id, account.Status.ToString(), result.IsReplay, result.OriginalCorrelationId);
        }
    }
}
