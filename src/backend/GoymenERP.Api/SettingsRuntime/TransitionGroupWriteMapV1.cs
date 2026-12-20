using GoymenERP.Api.WorkRuntime;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.SettingsRuntime;

/// <summary>
/// İP-08 / M3 (YOL-D64; SINAN-CEVAP #1189 7884088731): the ONE table of which write commands belong to which reconciliation
/// group, and of every other write that a stop never refuses. A stop covers only its group: e.g. a stopped Bank closes the
/// bank movement commands below and nothing else; the other groups, the ledger (accounting) and the commercial documents
/// (orders, invoice drafts and approvals) stay open. NEEDS-SINAN #1189 7885736810 items M1–M3 (option-card decision,
/// 20 December 2026 ~15.15 UTC; M4 applied by the option-card decision of ~17.40 UTC "İkisi birlikte", the #1189 record
/// open) added the invoice finalisations that admit the party open item, the value and cost
/// writers, each verified in its owner's code; the coordinator's follow-up made every endpoint that writes no balance or
/// value <see cref="NoBalance"/> (the 15.15 decision: such an endpoint stays open), so no <see cref="Pending"/> write is
/// left.
/// <list type="bullet">
/// <item><see cref="Commands"/>: endpoint name → groups. A command that moves two groups' balances is listed under both and
/// is refused while EITHER is stopped (a bank collection from a customer is Bank and Party). Where the account kind (bank or
/// cash) is chosen in the request or in the draft, the command is listed under every kind it can move (NEEDS-SINAN #1189
/// 7885736810 M4: "İkisi birlikte", option-card decision of 20 December 2026 ~17.40 UTC — today's behaviour stays).</item>
/// <item><see cref="WorkDecisionKinds"/>: the "Onaylarım" decision endpoint (<c>DecideWorkApprovalV1</c>, <c>{kind}</c>
/// route value) runs the owner's own command. Its approve follows these groups; its reject follows
/// <see cref="WorkDecisionRejectEndpoints"/>: the groups of the owner's own direct reject endpoint (review 3(A)). A reject
/// that writes no reconciled balance (a reversal proposal, an opening balance, a goods receipt batch, a customer return) is
/// therefore as open as its direct endpoint, while a cash receipt or recorded expense payment rejection (it writes its own
/// reversal on the decision day) stays grouped. The direction comes from the request body's <c>approve</c>; an unreadable,
/// ambiguous or missing direction takes the approve groups (fail closed).</item>
/// <item><see cref="NotStopped"/>, <see cref="NotStoppedWorkDecisionKinds"/> and <see cref="NotStoppedModules"/>: every
/// other write, with its reason. A test fails for any write endpoint or decision kind of the host found in none of these
/// lists, so a new writer cannot stay open silently.</item>
/// </list>
/// </summary>
public static class TransitionGroupWriteMapV1
{
    private const string P = TransitionGroupsV1.Party;
    private const string B = TransitionGroupsV1.Bank;
    private const string C = TransitionGroupsV1.Cash;
    private const string S = TransitionGroupsV1.Stock;

    /// <summary>The decision endpoint whose groups come from its <c>{kind}</c> route value.</summary>
    public const string WorkDecisionOperation = "DecideWorkApprovalV1";

    public const string Ledger = "Muhasebe defteri ve fişleri: kararla açık (#1189 7884088731).";
    public const string Commercial = "Ticari belge veya plan (sipariş, teklif, talep, sözleşme, fatura, yükleme talimatı, üretim planı): kararla açık; mutabakat bakiyesini kendisi yazmaz.";
    public const string NoBalance = "Mutabakat bakiyesi yazmaz: taslak, öneri, ret, önizleme, ana veri, limit, teminat, ayırma, eşleme hazırlığı, belge, tartım, yükleme.";
    /// <summary>
    /// NEEDS-SINAN #1189 7885736810: every pending write was classified by the option-card decision of 20 December 2026
    /// (M1–M3 at ~15.15 UTC; M4 "İkisi birlikte" at ~17.40 UTC, applied with today's behaviour; the #1189 record stays open);
    /// none is listed with this reason now. A future undecided write takes it.
    /// </summary>
    public const string Pending = "Karar bekliyor (NEEDS-SINAN #1189 7885736810; M1–M4 seçenek kartı kararıyla uygulandı, kayıt açık, kalan yok): durdurulmaz.";

    /// <summary>endpoint name → the groups whose stop refuses it.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Commands { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["RecordFinanceManualBankPaymentV1"] = [B, C, P],
            ["ApproveFinanceManualBankPaymentV1"] = [B, C, P],
            ["ApproveFinanceManualBankPaymentReversalV1"] = [B, C, P],
            ["RecordFinanceManualReceiptV1"] = [P, B, C],
            ["ApproveFinanceManualReceiptReversalV1"] = [P, B, C],
            ["ApproveFinanceCashReceiptV1"] = [P, C],
            ["RejectFinanceCashReceiptV1"] = [P, C],
            ["CommitFinanceCashTransferV1"] = [B, C],
            ["DecideFinanceCreditMovementV1"] = [B],
            ["ApproveFinanceExpensePaymentV1"] = [B, C],
            ["RecordFinanceExpensePaymentV1"] = [B, C],
            ["ApproveFinanceRecordedExpensePaymentV1"] = [B, C],
            ["RejectFinanceRecordedExpensePaymentV1"] = [B, C],
            ["CollectFinanceCustomerInstrumentV1"] = [B],
            ["PayFinanceGivenInstrumentV1"] = [B],
            ["ApproveFinanceOpeningBalanceV1"] = [P, B, C],
            ["ApproveFinanceOpeningBalanceReversalV1"] = [P, B, C],
            ["DecideFinanceOpenItemOpeningBatchV1"] = [P],
            ["DecideFinanceInstrumentOpeningBatchV1"] = [P],
            ["ReverseFinanceInstrumentOpeningLinesV1"] = [P],
            ["ApproveFinancePartyOffsetV1"] = [P],
            ["ApproveFinancePartyOffsetReversalV1"] = [P],
            ["RecordFinancePartyBalanceTransferV1"] = [P],
            ["ReceiveFinanceCustomerInstrumentV1"] = [P],
            ["EndorseFinanceCustomerInstrumentV1"] = [P],
            ["ChangeFinanceCustomerInstrumentStatusV1"] = [P],
            ["SettleFinanceCustomerInstrumentEndorsementsV1"] = [P],
            ["IssueFinanceGivenInstrumentV1"] = [P],
            ["ChangeFinanceGivenInstrumentStatusV1"] = [P],
            ["ResendSalesInvoiceFinanceAdmissionV1"] = [P],
            ["RetrySalesOfficialInvoiceCancellationFinanceV1"] = [P],
            ["ResendFinanceSalesSubcontractServiceInvoiceV1"] = [P],
            ["RetryPurchaseIncomingInvoiceFinanceAdmissionV1"] = [P],
            // Seçenek kartı kararı (NEEDS-SINAN #1189 7885736810, 20 Aralık 2026 ~15.15 UTC), M1 "Cari kapalıyken dursun": the
            // invoice commands that admit the party open item in the same request (M2: the realized exchange difference of party
            // open items).
            ["FinalizeSalesInvoiceV1"] = [P],
            // Also Stock (not a new decision; the 15.15 M3 decision "Stok değerini değiştirenler Stok durdurulunca durur" applied):
            // the finalisation writes the outbox event purchasing.invoice.finalized.v1 (PurchasingStore.IncomingInvoices.cs:183-190),
            // whose only Inventory consumer (InventoryPurchaseInvoiceCostInboxConsumerV1) writes the average cost pool
            // (InventoryPurchaseInvoiceCostStoreV1.cs:166-169). The consumer itself is not refused (HTTP only), so the stop holds
            // the source command.
            ["FinalizePurchaseIncomingInvoiceV1"] = [S, P],
            ["FinalizeSalesSubcontractServiceInvoiceV1"] = [P],
            ["ApplyFinanceOfficialInvoiceImportV1"] = [P],
            ["CompleteFinanceRealizedExchangeDifferencesV1"] = [P],
            // M2 "Değer yazan dursun": the approved TL book value of a currency exchange. A leg may be a bank or a cash account,
            // so it is listed under both (the account-kind rule above; M4 "ikisi birlikte").
            ["DecideFinanceCashExchangeBookValueV1"] = [B, C],
            ["RecordInventoryLabelTransformationV1"] = [S],
            ["DecideInventoryOpeningBatchV1"] = [S],
            ["DecideInventoryOpeningCostV1"] = [S],
            ["RecordInventoryOpeningCountV1"] = [S],
            ["DecideInventoryStockCountV1"] = [S],
            ["DecideInventoryStockScrapV1"] = [S],
            ["DispatchInventoryTransferV1"] = [S],
            ["CancelInventoryTransferDispatchV1"] = [S],
            ["ReceiveInventoryTransferLineV1"] = [S],
            ["DecideInventoryTransferLossV1"] = [S],
            ["DecideInventoryTransferOverageV1"] = [S],
            ["ReverseInventoryTransferV1"] = [S],
            ["RecordPurchaseGoodsReceiptV1"] = [S],
            ["ApprovePurchaseGoodsReceiptBatchV1"] = [S],
            ["ReversePurchaseGoodsReceiptV1"] = [S],
            ["ReversePurchaseGoodsReceiptsV1"] = [S],
            ["RecordPurchaseUnorderedPhysicalReceiptV1"] = [S],
            ["CreatePurchaseSupplierReturnV1"] = [S],
            ["RecordLoadingInstructionShipmentV1"] = [S],
            ["RecordLoadingInstructionDeliveryV1"] = [S],
            ["ShipLogisticsSubcontractDeliveryV1"] = [S],
            ["ApproveLogisticsCustomerReturnV1"] = [S],
            ["IssueManufacturingInputV1"] = [S],
            ["ReturnManufacturingInputV1"] = [S],
            ["DeclareManufacturingOutputV1"] = [S],
            ["CorrectManufacturingOutputV1"] = [S],
            ["DispatchInventoryTransferV2"] = [S],
            ["CancelInventoryTransferDispatchV2"] = [S],
            ["AcceptInventoryTransferLineV2"] = [S],
            ["ReverseInventoryTransferV2"] = [S],
            ["DecideInventoryStockScrapV2"] = [S],
            // M3 "Değer değiştiren dursun" (option a): the stock exit of an approved supplier return cost exception and the
            // production cost (declared process loss, close, cost recognition, reopening's reversal).
            ["ApprovePurchaseSupplierReturnCostExceptionV1"] = [S],
            ["RecognizeManufacturingOrderCostV1"] = [S],
            ["DeclareManufacturingProcessLossV1"] = [S],
            ["CloseManufacturingOrderV1"] = [S],
            ["ReopenManufacturingOrderV1"] = [S],
            // The decision text: "Stok ya da Cari kapalıyken durur". The command admits the receivable reversal (Party); it
            // writes no stock today, so Stock is a restriction in the closed (safe) direction kept as decided.
            ["FinalizeSalesCustomerReturnV1"] = [S, P],
        };

    /// <summary>
    /// <c>DecideWorkApprovalV1</c> <c>{kind}</c> → the groups of its APPROVE (and of a request whose direction cannot be read).
    /// The same owner commands as the listed endpoints. The reject direction: <see cref="WorkDecisionRejectEndpoints"/>.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> WorkDecisionKinds { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [WorkDecisionHostV1.ManualBankPayment] = [B, C, P],
            [WorkDecisionHostV1.ManualBankPaymentReversal] = [B, C, P],
            [WorkDecisionHostV1.ManualReceiptReversal] = [P, B, C],
            [WorkDecisionHostV1.CashReceipt] = [P, C],
            [WorkDecisionHostV1.CreditMovement] = [B],
            [WorkDecisionHostV1.ExpensePayment] = [B, C],
            [WorkDecisionHostV1.RecordedExpensePayment] = [B, C],
            [WorkDecisionHostV1.OpeningBalance] = [P, B, C],
            [WorkDecisionHostV1.OpeningBalanceReversal] = [P, B, C],
            [WorkDecisionHostV1.InventoryStockCount] = [S],
            [WorkDecisionHostV1.InventoryStockScrap] = [S],
            [WorkDecisionHostV1.InventoryTransferLoss] = [S],
            [WorkDecisionHostV1.InventoryTransferOverage] = [S],
            [WorkDecisionHostV1.OpeningCost] = [S],
            [WorkDecisionHostV1.LogisticsCustomerReturn] = [S],
            [WorkDecisionHostV1.PurchaseGoodsReceiptBatch] = [S],
            [WorkDecisionHostV1.CashExchangeBookValue] = [B, C],
            [WorkDecisionHostV1.SupplierReturnCostException] = [S],
        };

    /// <summary>
    /// Review 3(A): the direct endpoint whose reject the Onaylarım reject of a grouped kind runs (the same owner command), so
    /// that both reject paths share one group set: the reject of a kind is refused exactly when its direct reject endpoint is.
    /// A <see langword="null"/> value: the owner has no rejection for that kind (the Work host refuses a reject with 400 before
    /// any write), so the approve groups stay. A <c>Decide…</c> endpoint carries approve and reject in one body; its groups are
    /// the endpoint's (the guard does not read that endpoint's body), so the Onaylarım reject keeps them too.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> WorkDecisionRejectEndpoints { get; } =
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [WorkDecisionHostV1.ManualBankPayment] = null,
            [WorkDecisionHostV1.ManualBankPaymentReversal] = "RejectFinanceManualBankPaymentReversalV1",
            [WorkDecisionHostV1.ManualReceiptReversal] = "RejectFinanceManualReceiptReversalV1",
            [WorkDecisionHostV1.CashReceipt] = "RejectFinanceCashReceiptV1",
            [WorkDecisionHostV1.CreditMovement] = "DecideFinanceCreditMovementV1",
            [WorkDecisionHostV1.ExpensePayment] = null,
            [WorkDecisionHostV1.RecordedExpensePayment] = "RejectFinanceRecordedExpensePaymentV1",
            [WorkDecisionHostV1.OpeningBalance] = "RejectFinanceOpeningBalanceV1",
            [WorkDecisionHostV1.OpeningBalanceReversal] = "RejectFinanceOpeningBalanceReversalV1",
            [WorkDecisionHostV1.InventoryStockCount] = "DecideInventoryStockCountV1",
            [WorkDecisionHostV1.InventoryStockScrap] = "DecideInventoryStockScrapV1",
            [WorkDecisionHostV1.InventoryTransferLoss] = "DecideInventoryTransferLossV1",
            [WorkDecisionHostV1.InventoryTransferOverage] = "DecideInventoryTransferOverageV1",
            [WorkDecisionHostV1.OpeningCost] = "DecideInventoryOpeningCostV1",
            [WorkDecisionHostV1.LogisticsCustomerReturn] = "RejectLogisticsCustomerReturnV1",
            [WorkDecisionHostV1.PurchaseGoodsReceiptBatch] = "RejectPurchaseGoodsReceiptBatchV1",
            [WorkDecisionHostV1.CashExchangeBookValue] = "DecideFinanceCashExchangeBookValueV1",
            [WorkDecisionHostV1.SupplierReturnCostException] = "RejectPurchaseSupplierReturnCostExceptionV1",
        };

    /// <summary>Decision kinds a stop never refuses, with the reason.</summary>
    public static IReadOnlyDictionary<string, string> NotStoppedWorkDecisionKinds { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [WorkDecisionHostV1.OfficialSalesInvoice] = NoBalance,
            [WorkDecisionHostV1.OfficialInvoiceImport] = NoBalance,
            [WorkDecisionHostV1.LogisticsDispatchNote] = NoBalance,
            [WorkDecisionHostV1.LogisticsWeighingDifference] = NoBalance,
            [WorkDecisionHostV1.BankCreditLimit] = NoBalance,
            [WorkDecisionHostV1.PartyCreditLimit] = NoBalance,
            [WorkDecisionHostV1.BankAccount] = NoBalance,
            [WorkDecisionHostV1.BankAccountIbanChange] = NoBalance,
            ["finance.cash-account.v1"] = NoBalance,
            ["finance.cash-account-passivation.v1"] = NoBalance,
            ["finance.cash-account-reactivation.v1"] = NoBalance,
            [WorkDecisionHostV1.CreditAccount] = NoBalance,
            [WorkDecisionHostV1.ProductPriceList] = NoBalance,
            [WorkDecisionHostV1.ProductPackageStandard] = NoBalance,
            [WorkDecisionHostV1.CounterpartyTaxIdentity] = NoBalance,
            [WorkDecisionHostV1.CounterpartyLegalName] = NoBalance,
            [WorkDecisionHostV1.OrganizationCompanyTaxId] = NoBalance,
            [WorkDecisionHostV1.IdentityAccessGrant] = NoBalance,
            [WorkDecisionHostV1.LogisticsPlanExcess] = Commercial,
            [WorkDecisionHostV1.SalesCustomerReturn] = Commercial,
            [WorkDecisionHostV1.SalesContractDiscount] = Commercial,
            [WorkDecisionHostV1.SalesRemainderChange] = Commercial,
            [WorkDecisionHostV1.SalesRiskException] = Commercial,
            [WorkDecisionHostV1.SalesDiscount] = Commercial,
            [WorkDecisionHostV1.SalesOverDeliveryRequest] = Commercial,
            [WorkDecisionHostV1.SalesPriceFloor] = Commercial,
            [WorkDecisionHostV1.SalesQuoteConversion] = Commercial,
            [WorkDecisionHostV1.SalesRequest] = Commercial,
            [WorkDecisionHostV1.SalesOrder] = Commercial,
            [WorkDecisionHostV1.SalesInvoice] = Commercial,
            [WorkDecisionHostV1.SalesSubcontractInvoice] = Commercial,
            [WorkDecisionHostV1.PurchaseRequest] = Commercial,
            [WorkDecisionHostV1.PurchaseOrder] = Commercial,
            [WorkDecisionHostV1.PurchaseServiceOrder] = Commercial,
            [WorkDecisionHostV1.PurchaseInvoiceVariance] = Commercial,
            [WorkDecisionHostV1.ManufacturingPlan] = Commercial,
            [WorkDecisionHostV1.SourceVoucher] = Ledger,
            [WorkDecisionHostV1.InventoryCostCancellation] = Ledger,
            [WorkDecisionHostV1.InvoicedShipmentCost] = Ledger,
            [WorkDecisionHostV1.PurchaseCostDifference] = Ledger,
            [WorkDecisionHostV1.InvoiceLineCogs] = Ledger,
            [WorkDecisionHostV1.ManufacturingCostDifference] = Ledger,
            [WorkDecisionHostV1.PostingAccountMapping] = Ledger,
            [WorkDecisionHostV1.ApprovedSourceCatalog] = Ledger,
            [WorkDecisionHostV1.JournalReversal] = Ledger,
            [WorkDecisionHostV1.AccountingPeriodOpening] = Ledger,
            [WorkDecisionHostV1.AccountingPeriodReopening] = Ledger,
            [WorkDecisionHostV1.NormalJournalDraft] = Ledger,
        };

    /// <summary>Writes of the modules that hold reconciled balances which a stop never refuses, with the reason.</summary>
    public static IReadOnlyDictionary<string, string> NotStopped { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ActivateAccountingApprovedSourceCatalogV1"] = Ledger,
            ["ActivateAccountingPostingAccountMappingV1"] = Ledger,
            ["ApproveAccountingInventoryCostComponentCancellationV1"] = Ledger,
            ["ApproveAccountingInventoryCostProposalV1"] = Ledger,
            ["ApproveAccountingInvoiceLineCogsCorrectionV1"] = Ledger,
            ["ApproveAccountingJournalReversalV1"] = Ledger,
            ["ApproveAccountingManufacturingCostDifferenceV1"] = Ledger,
            ["ApproveAccountingNormalJournalDraftV1"] = Ledger,
            ["ApproveAccountingPeriodReopeningV1"] = Ledger,
            ["ApproveAccountingPeriodV1"] = Ledger,
            ["ApproveAccountingSourceVoucherV1"] = Ledger,
            ["ApproveAccountingSubledgerControlAccountV1"] = Ledger,
            ["CloseAccountingPeriodV1"] = Ledger,
            ["CreateAccountingNormalJournalDraftV1"] = Ledger,
            ["CreateAccountingSubledgerControlAccountV1"] = Ledger,
            ["DecideAccountingFiscalCorrectionV1"] = Ledger,
            ["PrepareAccountingApprovedSourceCatalogV1"] = Ledger,
            ["PrepareAccountingInventoryCostProposalV1"] = Ledger,
            ["PrepareAccountingInvoiceLineCogsCorrectionV1"] = Ledger,
            ["PrepareAccountingManufacturingCostDifferenceV1"] = Ledger,
            ["PrepareAccountingPostingAccountMappingV1"] = Ledger,
            ["PreviewAccountingFiscalClassificationV1"] = Ledger,
            ["PreviewAccountingFiscalCorrectionV1"] = Ledger,
            ["ProposeAccountingFiscalCorrectionV1"] = Ledger,
            ["ProposeAccountingInventoryCostCancellationReversalV1"] = Ledger,
            ["ProposeAccountingJournalReversalV1"] = Ledger,
            ["ProposeAccountingPeriodReopeningV1"] = Ledger,
            ["ProposeAccountingPeriodV1"] = Ledger,
            ["ProposeAccountingSourceVoucherCancellationReversalV1"] = Ledger,
            ["RecordAccountingFiscalClassificationSharesV1"] = Ledger,
            ["SetAccountingSubledgerControlAccountStateV1"] = Ledger,
            ["AdmitPurchaseSupplierConfirmationDraftSourceV1"] = Commercial,
            ["ApproveExpiredSalesQuoteConversionV1"] = Commercial,
            ["ApproveLogisticsPlanExcessV1"] = Commercial,
            ["ApproveManufacturingPlanV1"] = Commercial,
            ["ApprovePurchaseIncomingInvoiceVarianceV1"] = Commercial,
            ["ApprovePurchaseOrderV1"] = Commercial,
            ["ApprovePurchaseRequestV1"] = Commercial,
            ["ApprovePurchaseServiceOrderV1"] = Commercial,
            ["ApproveSalesContractDiscountV1"] = Commercial,
            ["ApproveSalesCustomerReturnV1"] = Commercial,
            ["ApproveSalesInvoiceV1"] = Commercial,
            ["ApproveSalesOrderDraftDiscountExceptionsV1"] = Commercial,
            ["ApproveSalesOrderDraftOverDeliveryV1"] = Commercial,
            ["ApproveSalesOrderDraftPriceFloorExceptionsV1"] = Commercial,
            ["ApproveSalesOrderDraftRemainderChangeV1"] = Commercial,
            ["ApproveSalesOrderDraftV1"] = Commercial,
            ["ApproveSalesOrderOverDeliveryRequestV1"] = Commercial,
            ["ApproveSalesOrderRiskExceptionV1"] = Commercial,
            ["ApproveSalesRequestV1"] = Commercial,
            ["ApproveSalesSubcontractServiceInvoiceV1"] = Commercial,
            ["BindPurchaseOrderServicesV1"] = Commercial,
            ["CancelLoadingInstructionDispatchNoteV1"] = Commercial,
            ["CancelLoadingInstructionV1"] = Commercial,
            ["CancelLogisticsTransferOutgoingDocumentV1"] = Commercial,
            ["CancelManufacturingOrderV1"] = Commercial,
            ["CancelManufacturingPlanV1"] = Commercial,
            ["CancelPurchaseOrderV1"] = Commercial,
            ["CancelPurchaseOrderWithAllocationReleaseV1"] = Commercial,
            ["CancelSalesCustomerReturnV1"] = Commercial,
            ["CancelSalesInvoiceV1"] = Commercial,
            ["CancelSalesOrderDraftV1"] = Commercial,
            ["CancelSalesSubcontractServiceInvoiceV1"] = Commercial,
            ["ChangeManufacturingOrderDueDateV1"] = Commercial,
            ["ChangeManufacturingPlanDueDateV1"] = Commercial,
            ["ChangeManufacturingPlanPriorityV1"] = Commercial,
            ["ChangeManufacturingPlanSalesOrderLinkV1"] = Commercial,
            ["ChangePurchaseOrderExchangeRateV1"] = Commercial,
            ["ClosePurchaseOrderLineV1"] = Commercial,
            ["ClosePurchaseOrderLineWithAllocationReleaseV1"] = Commercial,
            ["CloseSalesOrderDraftLineV1"] = Commercial,
            ["CloseSalesOrderDraftV1"] = Commercial,
            ["ConvertSalesQuoteV1"] = Commercial,
            ["CorrectManufacturingMonthlyScrapPriceV1"] = Commercial,
            ["CreateLoadingInstructionDispatchNoteV1"] = Commercial,
            ["CreateLoadingInstructionV1"] = Commercial,
            ["CreateLogisticsSubcontractDeliveryV1"] = Commercial,
            ["CreateLogisticsTransferOutgoingDocumentV1"] = Commercial,
            ["CreateManufacturingOrderV1"] = Commercial,
            ["CreatePurchaseOrderV1"] = Commercial,
            ["CreatePurchaseRequestV1"] = Commercial,
            ["CreatePurchaseServiceOrderV1"] = Commercial,
            ["CreateSalesContractV1"] = Commercial,
            ["CreateSalesCustomerReturnV1"] = Commercial,
            ["CreateSalesInvoiceV1"] = Commercial,
            ["CreateSalesOrderDraftV1"] = Commercial,
            ["CreateSalesQuoteV1"] = Commercial,
            ["CreateSalesRequestV1"] = Commercial,
            ["CreateSalesSubcontractServiceInvoiceV1"] = Commercial,
            ["DeactivateSalesOrderSignedApprovalV1"] = Commercial,
            ["ForceCloseSalesOrderDraftV1"] = Commercial,
            ["GetPurchaseInvoiceImportMappingReferencesV1"] = Commercial,
            ["GetPurchaseInvoiceImportProductCandidatesV1"] = Commercial,
            ["GetPurchaseUnorderedCommercialCandidatesV1"] = Commercial,
            ["IssueLoadingInstructionV1"] = Commercial,
            ["MatchPurchaseIncomingInvoiceUnorderedMixedV1"] = Commercial,
            ["MatchPurchaseIncomingInvoiceUnorderedServicesV1"] = Commercial,
            ["MatchPurchaseIncomingInvoiceUnorderedV1"] = Commercial,
            ["MatchPurchaseIncomingInvoiceV1"] = Commercial,
            ["MatchSalesInvoiceV1"] = Commercial,
            ["MatchSalesSubcontractServiceInvoiceV1"] = Commercial,
            ["MoveManufacturingWorkCenterQueuePlanV1"] = Commercial,
            ["PreviewManufacturingPlanV1"] = Commercial,
            ["PreviewPurchaseInvoiceImportV1"] = Commercial,
            ["PreviewPurchaseSupplierConfirmationV1"] = Commercial,
            ["PreviewPurchaseUnorderedCommercialReviewV1"] = Commercial,
            ["PreviewPurchaseUnorderedServiceControlV1"] = Commercial,
            ["ProposeLogisticsPlanExcessV1"] = Commercial,
            ["ReapproveManufacturingPlanV1"] = Commercial,
            ["RecordManufacturingMonthlyScrapPriceV1"] = Commercial,
            ["RecordPurchaseInvoiceImportV1"] = Commercial,
            ["RecordPurchaseSupplierConfirmationV1"] = Commercial,
            ["RecordPurchaseUnorderedCommercialReviewV1"] = Commercial,
            ["RecordPurchaseUnorderedServiceControlV1"] = Commercial,
            ["RecordSalesOrderDraftCustomerAcceptanceV1"] = Commercial,
            ["RecordSalesOrderDraftCustomerRejectionV1"] = Commercial,
            ["RecordSalesOrderDraftSourcePlanV1"] = Commercial,
            ["RecordSalesOrderSignedApprovalV1"] = Commercial,
            ["RecordSalesQuoteLossV2"] = Commercial,
            ["RejectLogisticsCustomerReturnV1"] = Commercial,
            ["RejectManufacturingPlanV1"] = Commercial,
            ["RejectPurchaseGoodsReceiptBatchV1"] = Commercial,
            ["RejectPurchaseOrderV1"] = Commercial,
            ["RejectPurchaseRequestV1"] = Commercial,
            ["RejectPurchaseSupplierReturnCostExceptionV1"] = Commercial,
            ["RejectSalesContractDiscountV1"] = Commercial,
            ["RejectSalesCustomerReturnV1"] = Commercial,
            ["RejectSalesInvoiceV1"] = Commercial,
            ["RejectSalesOrderDraftRemainderChangeV1"] = Commercial,
            ["RejectSalesOrderDraftV1"] = Commercial,
            ["RejectSalesOrderOverDeliveryRequestV1"] = Commercial,
            ["RejectSalesOrderRiskExceptionV1"] = Commercial,
            ["RejectSalesQuoteConversionRequestV1"] = Commercial,
            ["RejectSalesRequestV1"] = Commercial,
            ["RejectSalesSubcontractServiceInvoiceV1"] = Commercial,
            ["ReleasePurchaseOrderFutureAllocationV1"] = Commercial,
            ["ReopenPurchaseOrderLineV1"] = Commercial,
            ["RequestLogisticsCustomerReturnV1"] = Commercial,
            ["RequestSalesOrderDraftRemainderChangeV1"] = Commercial,
            ["RequestSalesOrderRiskExceptionV1"] = Commercial,
            ["RequestSalesQuoteConversionV1"] = Commercial,
            ["RescheduleSalesOrderDraftDeliveryV1"] = Commercial,
            ["ReserveLogisticsSubcontractPlanExcessV1"] = Commercial,
            ["ReservePurchaseInvoiceImportV1"] = Commercial,
            ["ResolvePurchaseInvoiceImportSupplierV1"] = Commercial,
            ["ResubmitPurchaseOrderV1"] = Commercial,
            ["ReviseManufacturingPlanV1"] = Commercial,
            ["RevisePurchaseMixedServicePricesV1"] = Commercial,
            ["RevisePurchaseOrderSupplierV1"] = Commercial,
            ["RevisePurchaseServiceOrderPricesV1"] = Commercial,
            ["RevisePurchaseServiceOrderTaxV1"] = Commercial,
            ["ReviseSalesOrderDraftCommercialV1"] = Commercial,
            ["ReviseSalesOrderDraftHeaderV1"] = Commercial,
            ["ReviseSalesOrderDraftLinesV1"] = Commercial,
            ["ReviseSalesOrderDraftQuantityV1"] = Commercial,
            ["ReviseSalesQuoteV1"] = Commercial,
            ["ReviseSalesSubcontractTaxV1"] = Commercial,
            ["SaveManufacturingPlanV1"] = Commercial,
            ["SetLoadingInstructionDispatchNoteEDispatchNumberV1"] = Commercial,
            ["SetPurchaseOrderLineScheduleV1"] = Commercial,
            ["SetPurchaseOrderSupplierRevisionPriceV1"] = Commercial,
            ["SetPurchaseServiceSupplierRevisionPricesV1"] = Commercial,
            ["SubmitPurchaseGoodsReceiptBatchV1"] = Commercial,
            ["SubmitPurchaseRequestV1"] = Commercial,
            ["SubmitSalesCustomerReturnV1"] = Commercial,
            ["SubmitSalesInvoiceV1"] = Commercial,
            ["SubmitSalesOrderDraftV1"] = Commercial,
            ["SubmitSalesSubcontractServiceInvoiceV1"] = Commercial,
            ["WithdrawPurchaseRequestV1"] = Commercial,
            ["WithdrawSalesOrderDraftV1"] = Commercial,
            ["WithdrawSalesOrderRiskExceptionV1"] = Commercial,
            ["AcceptPurchaseServiceV1"] = NoBalance,
            ["ApproveFinanceBankAccountIbanChangeV1"] = NoBalance,
            ["ApproveFinanceBankAccountV1"] = NoBalance,
            ["ApproveFinanceCashAccountPassivationV1"] = NoBalance,
            ["ApproveFinanceCashAccountReactivationV1"] = NoBalance,
            ["ApproveFinanceCashAccountV1"] = NoBalance,
            ["ApproveFinanceCreditAccountV1"] = NoBalance,
            ["ApproveFinanceOfficialInvoiceImportBatchV1"] = NoBalance,
            ["ApproveFinanceOfficialSalesInvoiceV1"] = NoBalance,
            ["ApproveFinancePartyCreditLimitV1"] = NoBalance,
            ["ApproveLoadingInstructionDispatchNoteV1"] = NoBalance,
            ["ApproveLogisticsWeighingDifferenceV1"] = NoBalance,
            ["ChangeFinancePartyCollateralV1"] = NoBalance,
            ["ChangeInventoryPhysicalAllocationV1"] = NoBalance,
            ["ChangeInventoryPhysicalAllocationV2"] = NoBalance,
            ["ClassifyInventoryLabelV1"] = NoBalance,
            ["ConfirmFinanceBankStatementMatchV1"] = NoBalance,
            ["CorrectLogisticsSubcontractWeighingV1"] = NoBalance,
            ["CreateFinanceAllocationV1"] = NoBalance,
            ["CreateFinanceCustomerInstrumentAllocationV1"] = NoBalance,
            ["CreateFinancePaymentAllocationV1"] = NoBalance,
            ["CreateInventoryFutureAllocationV1"] = NoBalance,
            ["CreateInventoryPhysicalAllocationV1"] = NoBalance,
            ["CreateInventoryPhysicalAllocationV2"] = NoBalance,
            ["CreateInventoryTransferReceiptDocumentV1"] = NoBalance,
            ["CreateInventoryTransferReceiptDocumentV2"] = NoBalance,
            ["DecideFinanceBankCreditLimitV1"] = NoBalance,
            ["DecideFinanceCreditLimitOpeningBatchV1"] = NoBalance,
            ["ExcludeFinanceCreditLimitOpeningBatchLinesV1"] = NoBalance,
            ["ExcludeFinanceInstrumentOpeningLinesV1"] = NoBalance,
            ["ExcludeFinanceOpenItemOpeningLinesV1"] = NoBalance,
            ["ExcludeInventoryOpeningBatchLinesV1"] = NoBalance,
            ["FinalizeInventoryTransferReceiptDocumentV1"] = NoBalance,
            ["FinalizeInventoryTransferReceiptDocumentV2"] = NoBalance,
            ["FinalizeLogisticsTransferOutgoingDocumentV1"] = NoBalance,
            ["GenerateInventoryLabelPdfV1"] = NoBalance,
            ["LoadLogisticsSubcontractDeliveryV1"] = NoBalance,
            ["ParseFinanceBankStatementImportV1"] = NoBalance,
            ["PlanInventoryTransferV1"] = NoBalance,
            ["PlanInventoryTransferV2"] = NoBalance,
            ["PreviewFinanceCashTransferV1"] = NoBalance,
            ["PreviewFinanceCreditLimitOpeningBatchV1"] = NoBalance,
            ["PreviewFinanceInstrumentOpeningBatchV1"] = NoBalance,
            ["PreviewFinanceOfficialInvoiceImportV1"] = NoBalance,
            ["PreviewFinanceOpenItemOpeningBatchV1"] = NoBalance,
            ["PreviewInventoryOpeningBatchV1"] = NoBalance,
            ["ProposeFinanceBankAccountIbanChangeV1"] = NoBalance,
            ["ProposeFinanceBankAccountV1"] = NoBalance,
            ["ProposeFinanceBankCreditLimitV1"] = NoBalance,
            ["ProposeFinanceCashAccountPassivationV1"] = NoBalance,
            ["ProposeFinanceCashAccountReactivationV1"] = NoBalance,
            ["ProposeFinanceCashAccountV1"] = NoBalance,
            ["ProposeFinanceCashExchangeBookValueV1"] = NoBalance,
            ["ProposeFinanceCreditAccountV1"] = NoBalance,
            ["ProposeFinanceCreditMovementV1"] = NoBalance,
            ["ProposeFinanceManualBankPaymentReversalV1"] = NoBalance,
            ["ProposeFinanceManualReceiptReversalV1"] = NoBalance,
            ["ProposeFinanceOpeningBalanceReversalV1"] = NoBalance,
            ["ProposeFinanceOpeningBalanceV1"] = NoBalance,
            ["ProposeFinancePartyCreditLimitV1"] = NoBalance,
            ["ProposeFinancePartyOffsetReversalV1"] = NoBalance,
            ["ProposeFinancePartyOffsetV1"] = NoBalance,
            ["RecordFinanceOfficialSalesInvoiceV1"] = NoBalance,
            ["RecordFinancePartyCollateralV1"] = NoBalance,
            ["RecordInventoryStockCountV1"] = NoBalance,
            ["RecordInventoryStockScrapV1"] = NoBalance,
            ["RecordInventoryStockScrapV2"] = NoBalance,
            ["RecordLoadingInstructionLoadV1"] = NoBalance,
            ["RecordLoadingInstructionUnloadWeighingV1"] = NoBalance,
            ["RecordLoadingInstructionWeighingV1"] = NoBalance,
            ["RecordLogisticsCustomerReturnWeighingV1"] = NoBalance,
            ["RecordLogisticsTransferDepartureV1"] = NoBalance,
            ["RecordLogisticsWeighingDifferenceV1"] = NoBalance,
            ["RecordManufacturingOrderNonKgInputV1"] = NoBalance,
            ["RecordManufacturingWorkInProgressV1"] = NoBalance,
            ["RecordPurchaseAdditionalCostV1"] = NoBalance,
            ["RecordPurchaseUnorderedAcceptanceV2"] = NoBalance,
            ["RecordSalesInvoiceOfficialCancellationV1"] = NoBalance,
            ["RecordSalesSubcontractInvoiceOfficialCancellationV1"] = NoBalance,
            ["RejectFinanceCashAccountPassivationV1"] = NoBalance,
            ["RejectFinanceCashAccountReactivationV1"] = NoBalance,
            ["RejectFinanceCashAccountV1"] = NoBalance,
            ["RejectFinanceCreditAccountV1"] = NoBalance,
            ["RejectFinanceManualBankPaymentReversalV1"] = NoBalance,
            ["RejectFinanceManualReceiptReversalV1"] = NoBalance,
            ["RejectFinanceOfficialSalesInvoiceV1"] = NoBalance,
            ["RejectFinanceOpeningBalanceReversalV1"] = NoBalance,
            ["RejectFinanceOpeningBalanceV1"] = NoBalance,
            ["RejectFinancePartyCreditLimitV1"] = NoBalance,
            ["RejectFinancePartyOffsetReversalV1"] = NoBalance,
            ["RejectFinancePartyOffsetV1"] = NoBalance,
            ["ReleaseFinanceAllocationV1"] = NoBalance,
            ["ReleaseFinanceCustomerInstrumentAllocationV1"] = NoBalance,
            ["ReleaseFinancePartyCollateralV1"] = NoBalance,
            ["ReleaseFinancePaymentAllocationV1"] = NoBalance,
            ["ReleaseInventoryFutureAllocationV1"] = NoBalance,
            ["ReleaseInventoryPhysicalAllocationV1"] = NoBalance,
            ["ReleaseInventoryPhysicalAllocationV2"] = NoBalance,
            ["ReleaseUnusedInventorySubcontractAllocationV1"] = NoBalance,
            ["RemoveFinancePartyCreditLimitV1"] = NoBalance,
            ["RenewInventoryTransferOverageV1"] = NoBalance,
            ["RequestInventoryTransferLossV1"] = NoBalance,
            ["ReserveFinanceBankStatementImportV1"] = NoBalance,
            ["ReserveFinanceOfficialSalesInvoiceV1"] = NoBalance,
            ["ReverseFinanceBankStatementMatchV1"] = NoBalance,
            ["SaveFinanceExpensePaymentDraftV1"] = NoBalance,
            ["SaveFinanceManualBankPaymentDraftV1"] = NoBalance,
            ["SaveFinanceManualReceiptDraftV1"] = NoBalance,
            ["SetFinanceBankAccountCodeV1"] = NoBalance,
            ["SetFinancePartyCreditLimitV1"] = NoBalance,
            ["SubmitFinanceCreditLimitOpeningBatchV1"] = NoBalance,
            ["SubmitFinanceInstrumentOpeningBatchV1"] = NoBalance,
            ["SubmitFinanceOpenItemOpeningBatchV1"] = NoBalance,
            ["SubmitInventoryOpeningBatchV1"] = NoBalance,
            ["SubmitInventoryOpeningCostV1"] = NoBalance,
            ["UploadFinanceOfficialInvoiceImportBatchV1"] = NoBalance,
            ["ValidateFinanceCreditPlanV1"] = NoBalance,
            ["WithdrawFinanceOfficialSalesInvoiceV1"] = NoBalance,
            ["WithdrawInventoryTransferLossV1"] = NoBalance,
        };

    /// <summary>
    /// <c>/api/v1/{segment}</c> modules that hold no reconciled balance: every write there stays open (Settings — the switches
    /// themselves —, identity, organization, master data, AI, Work except <see cref="WorkDecisionOperation"/>, reporting,
    /// documents).
    /// </summary>
    public static IReadOnlyDictionary<string, string> NotStoppedModules { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["settings"] = "Ayarlar (gruplar burada yeniden başlatılır): durdurulmaz.",
            ["identity"] = NoBalance,
            ["organization"] = NoBalance,
            ["counterparties"] = "Cari kartı ana verisi; cari bakiyesini yazmaz: " + NoBalance,
            ["products"] = NoBalance,
            ["price-lists"] = NoBalance,
            ["product-package-standards"] = NoBalance,
            ["product-paint-memberships"] = NoBalance,
            ["product-item-types"] = NoBalance,
            ["product-dimensions"] = NoBalance,
            ["product-profile-weight-tables"] = NoBalance,
            ["product-cogs-classifications"] = NoBalance,
            ["ai"] = NoBalance,
            ["work"] = "İş kutusu, not ve görevler; Onaylarım kararı (DecideWorkApprovalV1) kind tablosundan sınıflanır.",
            ["reporting"] = NoBalance,
            ["documents"] = NoBalance,
            ["document-branding"] = NoBalance,
            ["shell"] = NoBalance,
            ["audit"] = NoBalance,
        };

    /// <summary>
    /// The groups of a write: the decision endpoint's kind (its reject direction per <see cref="WorkDecisionRejectEndpoints"/>;
    /// <see cref="TransitionDecisionDirectionV1.Unknown"/> takes the approve groups), or the endpoint name; an empty list when
    /// a stop never refuses it.
    /// </summary>
    public static IReadOnlyList<string> GroupsOf(string? operationId, string? workDecisionKind = null,
        TransitionDecisionDirectionV1 direction = TransitionDecisionDirectionV1.Unknown)
    {
        if (operationId == WorkDecisionOperation)
        {
            if (workDecisionKind is null || !WorkDecisionKinds.TryGetValue(workDecisionKind, out var kindGroups)) return [];
            return direction == TransitionDecisionDirectionV1.Reject
                && WorkDecisionRejectEndpoints.TryGetValue(workDecisionKind, out var rejectEndpoint) && rejectEndpoint is not null
                    ? GroupsOf(rejectEndpoint)
                    : kindGroups;
        }

        return operationId is not null && Commands.TryGetValue(operationId, out var groups) ? groups : [];
    }

    /// <summary>
    /// True when the decision kind's reject is refused by fewer groups than its approve, i.e. the guard must read the request's
    /// direction (it reads the body only then).
    /// </summary>
    public static bool RejectDiffers(string? operationId, string? workDecisionKind) =>
        operationId == WorkDecisionOperation && workDecisionKind is not null
        && WorkDecisionKinds.TryGetValue(workDecisionKind, out var approve)
        && !GroupsOf(operationId, workDecisionKind, TransitionDecisionDirectionV1.Reject).SequenceEqual(approve, StringComparer.Ordinal);

    /// <summary>The permission-name prefix of the module that owns the command (for the 403-before-423 fence).</summary>
    public static string? OwnerPermissionPrefix(string? operationId, string? workDecisionKind, string? path)
    {
        if (operationId == WorkDecisionOperation)
            return workDecisionKind is { } kind && kind.IndexOf('.') is > 0 and var dot ? kind[..(dot + 1)] : null;
        var segments = (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 3 && segments[0] == "api" ? segments[2] switch
        {
            "finance" => "finance.",
            "inventory" => "inventory.",
            "purchasing" => "purchasing.",
            "logistics" => "logistics.",
            "manufacturing" => "manufacturing.",
            "sales" => "sales.",
            _ => null,
        } : null;
    }
}

/// <summary>The direction of an "Onaylarım" decision as the guard read it from the request body.</summary>
public enum TransitionDecisionDirectionV1
{
    /// <summary>Not read, unreadable, ambiguous or absent: the approve groups apply (fail closed).</summary>
    Unknown = 0,
    Approve = 1,
    Reject = 2,
}
