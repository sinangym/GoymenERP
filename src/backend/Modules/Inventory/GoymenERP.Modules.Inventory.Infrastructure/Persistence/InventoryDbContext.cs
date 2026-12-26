using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Domain.Labels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// Inventory's own tables in the <c>inventory</c> schema (ADR-INV-001 option A, ADR-002).
/// <list type="bullet">
/// <item>Every row is a tenant row of the company holding the stock: a global query filter on the
/// server-resolved company, and a write guard that refuses any row of another company, any
/// company change and any write without a resolved company.</item>
/// <item>A label belongs to a lot of its own company (DEC-PRD-003): (company, lot) references the
/// lot's (company, id) alternate key, so a label can never name another company's lot and never
/// exist without its lot.</item>
/// <item>A label is unique by (company, code) only; there is no group-wide code index, so no
/// code can reveal another company's stock.</item>
/// <item>A location is referenced by (company, location) against Organization's alternate key, so
/// a row can never point at another company's location; a company by its id.</item>
/// <item>Lots, movements, their lines, prints and document attachments are append-only; a balance
/// changes its quantity only; a label its version only. Nothing is ever deleted.</item>
/// <item>One source (or source line) causes at most one movement of each kind: two filtered
/// unique indexes (ORG #281 P3-1). A source is answered whole or line by line per kind, never
/// both: every movement references its source's one grain row (#293 ORG P3-1).</item>
/// <item>Label codes and source kinds compare under the columns' database collation (SQL Server's
/// default, case-insensitive today); no collation is chosen here (README, INV-3).</item>
/// </list>
/// The audit sidecar is Audit's table, written in the same save and filtered the same way.
/// </summary>
public sealed partial class InventoryDbContext(DbContextOptions<InventoryDbContext> options, ICompanyContext companyContext)
    : DbContext(options)
{
    public const string Schema = "inventory";

    /// <summary>
    /// STK-S9 (BS-5): a label's production status is null or one of the LabelProductionStatus values (1 =
    /// UsableRemnant). Compared by the persistence-model test.
    /// </summary>
    internal const string LabelProductionStatusCheck = "[ProductionStatus] IS NULL OR [ProductionStatus] IN (1)";

    /// <summary>B-22a: a proved dispatch stores a positive Logistics document version; legacy rows stay null.</summary>
    internal const string TransferDispatchDocumentVersionCheck = "[DocumentVersion] IS NULL OR [DocumentVersion] >= 1";

    /// <summary>KLN-D97: loss requests are numbered per transfer line from 1. Compared by the persistence-model test.</summary>
    internal const string TransferLossRequestNumberCheck = "[RequestNumber] >= 1";

    /// <summary>KLN-D23 (c), KLN-D97: a line is written off at most once, whatever number its approved request has.</summary>
    internal const string TransferLossApprovalFilter = "[Decision] = 1";

    /// <summary>KLN-D107: receipt-excess requests are numbered per line from 1 (1 is the receipt's own declared excess).</summary>
    internal const string TransferOverageRequestNumberCheck = "[RequestNumber] >= 1";

    /// <summary>KLN-D107: a corrected re-request always follows the receipt's own request, so it is numbered from 2.</summary>
    internal const string TransferOverageRenewalNumberCheck = "[RequestNumber] >= 2";

    /// <summary>KLN-D24, KLN-D107: a line's excess is approved at most once, whatever number its approved request has.</summary>
    internal const string TransferOverageApprovalFilter = "[Decision] = 1";

    /// <summary>KLN-D25 (7)(f): Off, On or Unreadable (<see cref="Domain.Transfers.InventoryTransferSourceScaleSetting"/>).</summary>
    internal const string TransferDispatchSourceScaleSettingCheck = "[SourceScaleSettingAtDispatch] IN (1, 2, 3)";

    /// <summary>URT-D17: the subcontract order a dispatch left on, when it has one.</summary>
    internal const string TransferDispatchSubcontractOrderCheck =
        "[SubcontractOrderId] IS NULL OR [SubcontractOrderId] <> '00000000-0000-0000-0000-000000000000'";

    /// <summary>kural: the excess is what was sent beyond the order, and the order stays short without this coil.</summary>
    internal const string TransferCoilExcessCheck =
        "[SubcontractOrderId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CoilNumber]) > 0 AND LEN([Reason]) > 0 AND [CoilKg] > 0 "
        + "AND [OrderedKg] >= 0 AND [PreviouslySentKg] >= 0 AND [SendingKg] >= [CoilKg] AND [ExcessKg] > 0 "
        + "AND [ExcessKg] = [PreviouslySentKg] + [SendingKg] - [OrderedKg] AND [ExcessKg] < [CoilKg]";

    /// <summary>
    /// KLN-D39 (STK-S30): only a sales order line allocation may hold a substitute ("muadil") label. The explicit
    /// IS NOT NULL keeps a null demand from passing the check as UNKNOWN.
    /// </summary>
    internal const string AllocationSubstituteCheck =
        "[IsSubstitute] = 0 OR ([DemandKind] IS NOT NULL AND [DemandKind] = 'sales.order-line')";

    /// <summary>
    /// SAT-D262: a known row holds both numbers (kg >= 0, average >= 0) and no reason; an unreadable row holds a reason
    /// (1..9, the AverageCostUnreadableReason values) and neither number. Compared by the persistence-model test.
    /// </summary>
    internal const string AverageCostLedgerStateCheck =
        "[Version] >= 1 AND (([Status] = 1 AND [UnreadableReason] IS NULL AND [QuantityKg] IS NOT NULL AND [QuantityKg] >= 0 "
        + "AND [AverageCostPerKg] IS NOT NULL AND [AverageCostPerKg] >= 0) "
        + "OR ([Status] = 2 AND [UnreadableReason] IS NOT NULL AND [UnreadableReason] BETWEEN 1 AND 9 AND [QuantityKg] IS NULL AND [AverageCostPerKg] IS NULL))";

    /// <summary>
    /// ST-05 / SAT-D330 (STK-S22): a counted label's stored position and kilograms. The book may be zero: a label the
    /// system shows at 0 but that physically stands may be counted, and only an approved surplus adds it back to stock.
    /// The counted kilograms may be zero (the piece is gone). Compared by the persistence-model test.
    /// </summary>
    internal const string StockCountStateCheck =
        "[OwnerKind] IN (1, 2) AND [CustodianKind] IN (1, 2) AND [Block] IN (1, 2) AND [LabelVersion] >= 1 "
        + "AND [BookKg] >= 0 AND [CountedKg] >= 0";

    /// <summary>
    /// B-03: Split (1), Merge (2) and Manufacturing (3, an output label's descent from its order's net-issued input
    /// labels). Compared by the persistence-model test.
    /// </summary>
    internal const string LabelTransformationKindCheck = "[Kind] IN (1, 2, 3)";

    /// <summary>
    /// KLN-D119 / SAT-D434 (AK-4b): an allocation holds pieces from its creation or never; it reserved at least one piece
    /// and never holds more than it reserved. Compared by the persistence-model test.
    /// </summary>
    internal const string AllocationPiecesCheck =
        "([AllocatedPieces] IS NULL AND [RemainingPieces] IS NULL) OR ([AllocatedPieces] IS NOT NULL "
        + "AND [RemainingPieces] IS NOT NULL AND [AllocatedPieces] > 0 AND [RemainingPieces] >= 0 "
        + "AND [RemainingPieces] <= [AllocatedPieces])";

    /// <summary>
    /// KLN-D119 (AK-2): a bucket's piece count is null (no piece tracking); pieces always have kilograms. Kilograms without a
    /// piece are the weight residue of a definite shipment (SAT-D320 (3)); the ledger refuses them for every other movement.
    /// </summary>
    internal const string BalancePieceCountCheck =
        "[PieceCount] IS NULL OR ([PieceCount] = 0 AND [QuantityKg] >= 0) OR ([PieceCount] > 0 AND [QuantityKg] > 0)";

    /// <summary>KLN-D119: a movement line moves zero or more pieces (zero for a kg-only count adjustment).</summary>
    internal const string MovementLinePieceCountCheck = "[PieceCount] IS NULL OR [PieceCount] >= 0";

    /// <summary>KLN-D119: a split/merge source or output label carries at least one piece when it tracks pieces.</summary>
    internal const string LabelTransformationPieceCountCheck = "[PieceCount] IS NULL OR [PieceCount] > 0";
    internal const string LabelTransformationPhysicalPieceCountCheck = "([QuantityKind]=1 AND (" + LabelTransformationPieceCountCheck + ")) OR ([QuantityKind]=2 AND [PieceCount] IS NULL)";

    /// <summary>
    /// KLN-D119: a count of a piece-tracking label carries both piece counts, a kg-only count neither; each is zero exactly
    /// when its kilograms are.
    /// </summary>
    internal const string StockCountPieceCountCheck =
        "([BookPieceCount] IS NULL AND [CountedPieceCount] IS NULL) OR ([BookPieceCount] IS NOT NULL AND [CountedPieceCount] IS NOT NULL "
        + "AND (([BookPieceCount] = 0 AND [BookKg] = 0) OR ([BookPieceCount] > 0 AND [BookKg] > 0) "
        + "OR ([BookPieceCount] = 0 AND [BookKg] > 0 AND [CountedPieceCount] = 0 AND [CountedKg] = 0)) "
        + "AND (([CountedPieceCount] = 0 AND [CountedKg] = 0) OR ([CountedPieceCount] > 0 AND [CountedKg] > 0)))";

    /// <summary>KLN-D119 (AK-2b): a dispatched transfer bucket of a piece-tracking label carries at least one piece.</summary>
    internal const string TransferBucketPieceCountCheck = "[PieceCount] IS NULL OR [PieceCount] > 0";

    /// <summary>
    /// KLN-D119 (AK-2b): a receipt of a piece-tracking line carries all four piece counts, a kg-only receipt none. Dispatched
    /// and received pieces are positive; the shortage and excess pieces are exactly the dispatched/received difference, and
    /// a piece difference goes with a kilogram difference in the same direction.
    /// </summary>
    internal const string TransferReceiptPieceCountCheck =
        "([DispatchedPieceCount] IS NULL AND [ReceivedPieceCount] IS NULL AND [ShortagePieceCount] IS NULL "
        + "AND [OveragePieceCount] IS NULL) OR ([DispatchedPieceCount] IS NOT NULL AND [ReceivedPieceCount] IS NOT NULL AND [ShortagePieceCount] IS NOT NULL AND [OveragePieceCount] IS NOT NULL AND [DispatchedPieceCount] > 0 AND [ReceivedPieceCount] > 0 "
        + "AND [ShortagePieceCount] >= 0 AND [OveragePieceCount] >= 0 "
        + "AND ([ShortagePieceCount] = 0 OR [OveragePieceCount] = 0) "
        + "AND [ReceivedPieceCount] + [ShortagePieceCount] - [OveragePieceCount] = [DispatchedPieceCount] "
        + "AND ([ShortagePieceCount] = 0 OR [ShortageKg] > 0) AND ([OveragePieceCount] = 0 OR [OverageKg] > 0))";

    /// <summary>KLN-D119 (AK-2b): a re-requested excess of a piece-tracking line names zero or more pieces.</summary>
    internal const string TransferOverageRenewalPieceCountCheck = "[OveragePieceCount] IS NULL OR [OveragePieceCount] >= 0";

    /// <summary>
    /// KLN-D119 (AK-2b): a scrap of a piece-tracking label carries both piece counts, a kg-only scrap neither. The book
    /// pieces are positive; the scrapped pieces never exceed them, and the whole kilograms take every piece while a partial
    /// scrap leaves at least one.
    /// </summary>
    internal const string StockScrapPieceCountCheck =
        "([BookPieceCount] IS NULL AND [ScrapPieceCount] IS NULL) OR ([BookPieceCount] IS NOT NULL AND [ScrapPieceCount] IS NOT NULL AND [BookPieceCount] > 0 AND [ScrapPieceCount] >= 0 "
        + "AND (([ScrapPieceCount] = [BookPieceCount] AND [ScrapKg] = [BookKg]) "
        + "OR ([ScrapPieceCount] < [BookPieceCount] AND [ScrapKg] < [BookKg])))";

    /// <summary>F-017 STOK §3.2 (F017-b): no empty identity on a future supply allocation.</summary>
    internal const string FutureSupplyAllocationIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [PurchaseOrderId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [PurchaseOrderLineId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [PurchaseUnitId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [ProductId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [DemandId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [DemandLineId] <> '00000000-0000-0000-0000-000000000000'";

    /// <summary>F017-b: the only source is a purchase line and the only demand a Sales order line; versions are positive.</summary>
    internal const string FutureSupplyAllocationKindsCheck =
        "[SourceKind] = 'purchasing.order-line' AND [DemandKind] = 'sales.order-line' "
        + "AND LEN([ProductVersion]) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 "
        + "AND [Version] >= 1 AND [ObservedPurchaseOrderVersion] >= 0 "
        + "AND ([ManualSequence] IS NULL OR [ManualSequence] >= 1)";

    /// <summary>
    /// F-017 STOK §3.3: remaining + released never exceed allocated; Active (1) holds a positive remainder, Consumed (2) none with
    /// something consumed, Released (3) none with everything released.
    /// </summary>
    internal const string FutureSupplyAllocationQuantityCheck =
        "[AllocatedQuantity] > 0 AND [RemainingQuantity] >= 0 AND [ReleasedQuantity] >= 0 "
        + "AND [RemainingQuantity] + [ReleasedQuantity] <= [AllocatedQuantity] "
        + "AND (([Status] = 1 AND [RemainingQuantity] > 0) "
        + "OR ([Status] = 2 AND [RemainingQuantity] = 0 AND [ReleasedQuantity] < [AllocatedQuantity]) "
        + "OR ([Status] = 3 AND [RemainingQuantity] = 0 AND [ReleasedQuantity] = [AllocatedQuantity]))";

    /// <summary>F-017 STOK §3.3: a release names its code, origin, reason and time; nothing released names none of them.</summary>
    internal const string FutureSupplyAllocationReleaseCheck =
        "([ReleasedQuantity] = 0 AND [ReleaseReasonCode] IS NULL AND [ReleaseOrigin] IS NULL AND [ReleaseReason] IS NULL "
        + "AND [ReleasedAtUtc] IS NULL) "
        + "OR ([ReleasedQuantity] > 0 AND [ReleaseReasonCode] IS NOT NULL AND LEN([ReleaseReasonCode]) > 0 "
        + "AND [ReleaseOrigin] IS NOT NULL AND [ReleaseOrigin] IN ('inventory', 'purchasing', 'sales') "
        + "AND [ReleaseReason] IS NOT NULL AND LEN(LTRIM(RTRIM([ReleaseReason]))) > 0 AND [ReleasedAtUtc] IS NOT NULL)";

    /// <summary>F-017 STOK §3.2 step 4: the ledger never holds more than the allocatable snapshot it was checked against.</summary>
    internal const string FutureSupplyLineLedgerCheck =
        "[AllocatableSnapshot] >= 0 AND [ActiveAllocated] >= 0 AND [ActiveAllocated] <= [AllocatableSnapshot] "
        + "AND [Version] >= 1 AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [PurchaseOrderId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [PurchaseOrderLineId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [PurchaseUnitId] <> '00000000-0000-0000-0000-000000000000'";

    /// <summary>F-017 STOK §3.5 (F017-c): no empty identity on a receipt conversion link.</summary>
    internal const string FutureSupplyConversionIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [AcceptanceId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [FutureAllocationId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [LabelId] <> '00000000-0000-0000-0000-000000000000'";

    /// <summary>KLN-D22: a reverse transfer names a real original transfer that is not itself.</summary>
    internal const string TransferReversalIdentityCheck =
        "[OriginalTransferId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalTransferId] <> [TransferId]";

    /// <summary>KLN-D22 (3): the reason of a reverse transfer is mandatory; the recorded envelope is complete.</summary>
    internal const string TransferReversalTextCheck =
        "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 "
        + "AND LEN([CorrelationId]) > 0";

    /// <summary>KLN-D22: a reverse transfer line names a real original line of another transfer.</summary>
    internal const string TransferReversalLineIdentityCheck =
        "[OriginalLineId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalTransferId] <> [TransferId]";

    /// <summary>
    /// F017-c: Converted (1) names its physical allocation and positive kilograms and no failure; LinkFailed (2) names a failure
    /// and no physical allocation. The quantity is always positive.
    /// </summary>
    internal const string FutureSupplyConversionOutcomeCheck =
        "[Quantity] > 0 AND (([Outcome] = 1 AND [PhysicalAllocationId] IS NOT NULL "
        + "AND [PhysicalAllocationId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [PhysicalQuantityKg] IS NOT NULL AND [PhysicalQuantityKg] > 0 AND [FailureReason] IS NULL) "
        + "OR ([Outcome] = 2 AND [PhysicalAllocationId] IS NULL AND [PhysicalQuantityKg] IS NULL "
        + "AND [FailureReason] IS NOT NULL AND LEN([FailureReason]) > 0))";

    internal const string GoodsReceiptReversalIdentityCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [MovementId] <> [OriginalMovementId] AND [Kind] IN (1, 2)";
    internal const string GoodsReceiptReversalTextCheck =
        "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0";
    internal const string FutureSupplyConversionReversalQuantityCheck =
        "[UndoneQuantity] > 0 AND [UndoneKg] > 0 AND [ReopenedQuantity] >= 0 "
        + "AND [OverflowReleasedQuantity] >= 0 AND [UnheldQuantity] >= 0 "
        + "AND [ReopenedQuantity] + [OverflowReleasedQuantity] + [UnheldQuantity] = [UndoneQuantity]";

    internal DbSet<LotRow> Lots => Set<LotRow>();

    internal DbSet<LabelRow> Labels => Set<LabelRow>();

    internal DbSet<LabelPrintRow> LabelPrints => Set<LabelPrintRow>();

    internal DbSet<LabelDocumentRow> LabelDocuments => Set<LabelDocumentRow>();

    internal DbSet<LabelTransformationRow> LabelTransformations => Set<LabelTransformationRow>();

    internal DbSet<LabelTransformationInputRow> LabelTransformationInputs => Set<LabelTransformationInputRow>();

    internal DbSet<LabelTransformationOutputRow> LabelTransformationOutputs => Set<LabelTransformationOutputRow>();

    internal DbSet<MovementRow> Movements => Set<MovementRow>();

    internal DbSet<SourceGrainRow> SourceGrains => Set<SourceGrainRow>();

    internal DbSet<MovementLineRow> MovementLines => Set<MovementLineRow>();

    internal DbSet<BalanceRow> Balances => Set<BalanceRow>();
    internal DbSet<BalanceStorageRow> PhysicalBalances => Set<BalanceStorageRow>();
    internal DbSet<MovementLineStorageRow> PhysicalMovementLines => Set<MovementLineStorageRow>();

    internal DbSet<AllocationStorageRow> PhysicalAllocations => Set<AllocationStorageRow>();
    internal DbSet<BaseUnitAllocationRow> BaseUnitAllocations => Set<BaseUnitAllocationRow>();
    internal DbSet<AllocationRow> Allocations => Set<AllocationRow>();

    internal DbSet<AllocationChangeStorageRow> PhysicalAllocationChanges => Set<AllocationChangeStorageRow>();
    internal DbSet<AllocationChangeRow> AllocationChanges => Set<AllocationChangeRow>();

    internal DbSet<AverageCostLedgerRow> AverageCostLedger => Set<AverageCostLedgerRow>();

    internal DbSet<InventoryOutboxRow> OutboxMessages => Set<InventoryOutboxRow>();

    internal DbSet<OpeningCountRow> OpeningCounts => Set<OpeningCountRow>();

    internal DbSet<OpeningCountLineRow> OpeningCountLines => Set<OpeningCountLineRow>();

    internal DbSet<InventoryCommandRow> Commands => Set<InventoryCommandRow>();

    internal DbSet<StockCountRow> StockCounts => Set<StockCountRow>();

    internal DbSet<StockCountDecisionRow> StockCountDecisions => Set<StockCountDecisionRow>();

    internal DbSet<CustomerGoodsArrivalRow> CustomerGoodsArrivals => Set<CustomerGoodsArrivalRow>();
    internal DbSet<CustomerGoodsReceiptRow> CustomerGoodsReceipts => Set<CustomerGoodsReceiptRow>();
    internal DbSet<CustomerGoodsReceiptLineRow> CustomerGoodsReceiptLines => Set<CustomerGoodsReceiptLineRow>();
    internal DbSet<CustomerGoodsReceiptReversalRow> CustomerGoodsReceiptReversals => Set<CustomerGoodsReceiptReversalRow>();
    internal DbSet<StockScrapRow> StockScraps => Set<StockScrapRow>();

    internal DbSet<StockScrapDecisionRow> StockScrapDecisions => Set<StockScrapDecisionRow>();

    internal DbSet<OpeningCostRow> OpeningCosts => Set<OpeningCostRow>();

    internal DbSet<OpeningCostDecisionRow> OpeningCostDecisions => Set<OpeningCostDecisionRow>();

    internal DbSet<InventoryTransferRow> Transfers => Set<InventoryTransferRow>();

    internal DbSet<InventoryTransferLineRow> TransferLines => Set<InventoryTransferLineRow>();

    internal DbSet<InventoryTransferDispatchRow> TransferDispatches => Set<InventoryTransferDispatchRow>();

    internal DbSet<InventoryTransferDispatchLineRow> TransferDispatchLines => Set<InventoryTransferDispatchLineRow>();

    internal DbSet<InventoryTransferCoilExcessRow> TransferCoilExcesses => Set<InventoryTransferCoilExcessRow>();

    internal DbSet<InventoryTransferBucketRow> TransferBuckets => Set<InventoryTransferBucketRow>();

    internal DbSet<InventoryTransferAcceptanceRow> TransferAcceptances => Set<InventoryTransferAcceptanceRow>();

    internal DbSet<InventoryTransferDispatchCancelClosureRow> TransferDispatchCancelClosures =>
        Set<InventoryTransferDispatchCancelClosureRow>();

    internal DbSet<InventoryTransferDispatchCancellationRow> TransferDispatchCancellations =>
        Set<InventoryTransferDispatchCancellationRow>();

    internal DbSet<InventoryTransferReceiptRow> TransferReceipts => Set<InventoryTransferReceiptRow>();

    internal DbSet<InventoryTransferOverageDecisionRow> TransferOverageDecisions =>
        Set<InventoryTransferOverageDecisionRow>();

    internal DbSet<InventoryTransferOverageRenewalRow> TransferOverageRenewals => Set<InventoryTransferOverageRenewalRow>();

    internal DbSet<InventoryTransferLossRequestRow> TransferLossRequests => Set<InventoryTransferLossRequestRow>();

    internal DbSet<InventoryTransferLossWithdrawalRow> TransferLossWithdrawals => Set<InventoryTransferLossWithdrawalRow>();

    internal DbSet<InventoryTransferLossDecisionRow> TransferLossDecisions => Set<InventoryTransferLossDecisionRow>();

    internal DbSet<InventoryTransferReversalRow> TransferReversals => Set<InventoryTransferReversalRow>();

    internal DbSet<InventoryTransferReversalLineRow> TransferReversalLines => Set<InventoryTransferReversalLineRow>();

    internal DbSet<FutureSupplyAllocationRow> FutureSupplyAllocations => Set<FutureSupplyAllocationRow>();

    internal DbSet<FutureSupplyLineRow> FutureSupplyLines => Set<FutureSupplyLineRow>();

    internal DbSet<FutureSupplyConversionRow> FutureSupplyConversions => Set<FutureSupplyConversionRow>();

    internal DbSet<GoodsReceiptReversalRow> GoodsReceiptReversals => Set<GoodsReceiptReversalRow>();
    internal DbSet<FutureSupplyConversionReversalRow> FutureSupplyConversionReversals => Set<FutureSupplyConversionReversalRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        ConfigureOrganizationReferences(modelBuilder);
        ConfigureLots(modelBuilder);
        ConfigureLabels(modelBuilder);
        ConfigureLabelPrints(modelBuilder);
        ConfigureLabelDocuments(modelBuilder);
        ConfigureLabelTransformations(modelBuilder);
        ConfigureSourceGrains(modelBuilder);
        ConfigureMovements(modelBuilder);
        ConfigureMovementLines(modelBuilder);
        ConfigureBalances(modelBuilder);
        ConfigureAllocations(modelBuilder);
        ConfigureAllocationChanges(modelBuilder);
        ConfigureAverageCostLedger(modelBuilder);
        ConfigureMovementCosting(modelBuilder);
        ConfigurePurchaseInvoiceCosts(modelBuilder);
        ConfigureShipmentCostBases(modelBuilder);
        ConfigureShipmentCostCorrections(modelBuilder);
        ConfigureShipmentCostCompletions(modelBuilder);
        ConfigureShipmentShortfalls(modelBuilder);
        ConfigureCustomerReturnStocks(modelBuilder);
        ConfigureSubcontractReturnReviews(modelBuilder);
        ConfigureSubcontractProcessings(modelBuilder);
        ConfigureSubcontractOwnerPermissions(modelBuilder);
        ConfigureOutsideInvoiceShares(modelBuilder);
        ConfigureLateDifferenceEntries(modelBuilder);
        ConfigureLotTraces(modelBuilder);
        ConfigureOutputAccountClasses(modelBuilder);
        ConfigureStockCostClassChanges(modelBuilder);
        ConfigureCustomerReturnSendBacks(modelBuilder);
        ConfigureOutboxMessages(modelBuilder);
        ConfigureOpeningCounts(modelBuilder);
        ConfigureCommands(modelBuilder);
        ConfigureStockCounts(modelBuilder);
        ConfigureNegativeStockAttempts(modelBuilder);
        ConfigureStockScraps(modelBuilder);
        ConfigureCustomerGoodsReceipts(modelBuilder);
        ConfigureOpeningCosts(modelBuilder);
        ConfigureOpeningBatches(modelBuilder);
        ConfigureInventoryTransfers(modelBuilder);
        ConfigureTransferReceiptDocuments(modelBuilder);
        ConfigureSubcontractDelivery(modelBuilder);
        ConfigureFutureSupply(modelBuilder);
        ConfigureGoodsReceiptReversals(modelBuilder);
        modelBuilder.ConfigureAuditEvent(excludeFromMigrations: true);
        modelBuilder.Entity<AuditEvent>()
            .HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyWriteGuards();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ApplyWriteGuards();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private static void ConfigureOrganizationReferences(ModelBuilder modelBuilder)
    {
        var company = modelBuilder.Entity<OrganizationCompanyReference>();
        company.ToTable("Companies", "organization", table => table.ExcludeFromMigrations());
        company.HasKey(x => x.Id);

        var location = modelBuilder.Entity<OrganizationLocationReference>();
        location.ToTable("Locations", "organization", table => table.ExcludeFromMigrations());
        location.HasKey(x => new { x.CompanyId, x.Id });
    }

    private void ConfigureLots(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<LotRow>();
        entity.ToTable("Lots", Schema, table =>
        {
            table.HasCheckConstraint("CK_Lots_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProductId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Lots_Trace",
                "([HeatNumber] IS NULL OR LEN([HeatNumber]) > 0) AND ([CoilNumber] IS NULL OR LEN([CoilNumber]) > 0)");
            table.HasCheckConstraint("CK_Lots_CreatedBy", "LEN([CreatedBy]) > 0");
            table.HasCheckConstraint("CK_Lots_Version", "[Version] >= 1");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.HeatNumber).HasMaxLength(64);
        entity.Property(x => x.CoilNumber).HasMaxLength(64);
        entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => new { x.CompanyId, x.ProductId });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureLabels(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<LabelRow>();
        entity.ToTable("Labels", Schema, table =>
        {
            table.HasCheckConstraint("CK_Labels_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProductId] <> '00000000-0000-0000-0000-000000000000' AND [LotId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Labels_StockUnit", LabelStockUnitCheck);
            table.HasCheckConstraint("CK_Labels_ProductVersion",
                "[ProductVersion] IS NULL OR LEN([ProductVersion]) > 0");
            table.HasCheckConstraint("CK_Labels_Classification",
                "[Classification] IS NULL OR [Classification] IN (1, 2, 3)");
            table.HasCheckConstraint("CK_Labels_ProductionStatus", LabelProductionStatusCheck);
            table.HasCheckConstraint("CK_Labels_Code", "LEN([Code]) > 0");
            // Goods kept in another unit have no kilogram pool.
            table.HasCheckConstraint("CK_Labels_CostClass", InventoryCostClasses.Check + " AND ([CostClass] = 0 OR [StockQuantityKind] = 1)");
            table.HasCheckConstraint("CK_Labels_RequiredDocumentsJson", "ISJSON([RequiredDocumentsJson]) = 1");
            table.HasCheckConstraint("CK_Labels_Version", "[Version] >= 1");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id, x.StockQuantityKind });
        entity.Property(x => x.StockQuantityKind).HasDefaultValue(1);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.CostClass).HasDefaultValue(InventoryCostClasses.NotChosen).ValueGeneratedNever();
        entity.Property(x => x.Code).HasMaxLength(64).IsRequired();
        entity.Property(x => x.HeatNumber).HasMaxLength(64);
        entity.Property(x => x.CoilNumber).HasMaxLength(64);
        entity.Property(x => x.RequiredDocumentsJson).HasColumnType("nvarchar(max)").IsRequired();
        entity.Property(x => x.ProductVersion).HasMaxLength(MaterialLabel.MaximumProductVersionLength);
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.ProductId });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        // DEC-PRD-003: the label's lot, of the same company (the lot's alternate key).
        entity.HasOne<LotRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.LotId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .HasConstraintName("FK_Labels_Lots_CompanyId_LotId")
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureLabelPrints(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<LabelPrintRow>();
        entity.ToTable("LabelPrints", Schema, table =>
        {
            table.HasCheckConstraint("CK_LabelPrints_Sequence", "[Sequence] >= 1");
            table.HasCheckConstraint("CK_LabelPrints_Reason",
                "([Sequence] = 1 AND [Reason] IS NULL) OR ([Sequence] > 1 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0)");
            table.HasCheckConstraint("CK_LabelPrints_PrintedBy", "LEN([PrintedBy]) > 0");
        });
        entity.HasKey(x => new { x.CompanyId, x.LabelId, x.Sequence });
        entity.Property(x => x.PrintedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.Reason).HasMaxLength(1000);
        LabelOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureLabelDocuments(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<LabelDocumentRow>();
        entity.ToTable("LabelDocuments", Schema, table =>
        {
            table.HasCheckConstraint("CK_LabelDocuments_Sequence", "[Sequence] >= 1");
            table.HasCheckConstraint("CK_LabelDocuments_Text", "LEN([Kind]) > 0 AND LEN([AttachedBy]) > 0");
        });
        entity.HasKey(x => new { x.CompanyId, x.LabelId, x.Sequence });
        entity.Property(x => x.Kind).HasMaxLength(64).IsRequired();
        entity.Property(x => x.AttachedBy).HasMaxLength(128).IsRequired();
        LabelOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureLabelTransformations(ModelBuilder modelBuilder)
    {
        var transformation = modelBuilder.Entity<LabelTransformationRow>();
        transformation.ToTable("LabelTransformations", Schema, table =>
        {
            table.HasCheckConstraint("CK_LabelTransformations_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_LabelTransformations_Kind", LabelTransformationKindCheck);
            table.HasCheckConstraint("CK_LabelTransformations_Text",
                "LEN([Reason]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([PayloadHash]) = 64");
        });
        transformation.HasKey(x => x.Id);
        transformation.HasAlternateKey(x => new { x.CompanyId, x.Id });
        transformation.Property(x => x.Id).ValueGeneratedNever();
        transformation.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        transformation.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        transformation.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        transformation.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        transformation.HasIndex(x => new { x.CompanyId, x.OccurredAtUtc, x.Id });
        transformation.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        transformation.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        ConfigureLabelTransformationInput(modelBuilder.Entity<LabelTransformationInputRow>());
        ConfigureLabelTransformationOutput(modelBuilder.Entity<LabelTransformationOutputRow>());
    }

    private void ConfigureLabelTransformationInput(EntityTypeBuilder<LabelTransformationInputRow> entity)
    {
        entity.ToTable("LabelTransformationInputs", Schema, table =>
        {
            table.HasCheckConstraint("CK_LabelTransformationInputs_Sequence", "[Sequence] >= 1");
            table.HasCheckConstraint("CK_LabelTransformationInputs_State", "[LabelVersion] >= 1 AND (" + TransferPhysicalQuantityCheck("QuantityKg", "BaseQuantity") + ")");
            table.HasCheckConstraint("CK_LabelTransformationInputs_PieceCount", LabelTransformationPhysicalPieceCountCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.TransformationId, x.Sequence });
        entity.Property(x => x.StoredQuantityKg).HasColumnName("QuantityKg").HasPrecision(18, 3);
        entity.Property(x => x.QuantityKind).HasDefaultValue(1);
        entity.Property(x => x.BaseQuantity).HasPrecision(38, 18);
        entity.HasIndex(x => new { x.CompanyId, x.TransformationId, x.LabelId }).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.LabelId, x.TransformationId });
        TransformationOf(entity);
        LabelOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureLabelTransformationOutput(EntityTypeBuilder<LabelTransformationOutputRow> entity)
    {
        entity.ToTable("LabelTransformationOutputs", Schema, table =>
        {
            table.HasCheckConstraint("CK_LabelTransformationOutputs_Sequence", "[Sequence] >= 1");
            table.HasCheckConstraint("CK_LabelTransformationOutputs_State", "[LabelVersion] >= 1 AND (" + TransferPhysicalQuantityCheck("QuantityKg", "BaseQuantity") + ")");
            table.HasCheckConstraint("CK_LabelTransformationOutputs_PieceCount", LabelTransformationPhysicalPieceCountCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.TransformationId, x.Sequence });
        entity.Property(x => x.StoredQuantityKg).HasColumnName("QuantityKg").HasPrecision(18, 3);
        entity.Property(x => x.QuantityKind).HasDefaultValue(1);
        entity.Property(x => x.BaseQuantity).HasPrecision(38, 18);
        entity.HasIndex(x => new { x.CompanyId, x.TransformationId, x.LabelId }).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.LabelId, x.TransformationId });
        TransformationOf(entity);
        LabelOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private static void TransformationOf<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : class, IInventoryTenantRow
    {
        entity.HasOne<LabelTransformationRow>().WithMany()
            .HasForeignKey("CompanyId", "TransformationId")
            .HasPrincipalKey(nameof(LabelTransformationRow.CompanyId), nameof(LabelTransformationRow.Id))
            .OnDelete(DeleteBehavior.Restrict);
    }

    private void ConfigureMovements(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<MovementRow>();
        entity.ToTable("Movements", Schema, table =>
        {
            table.HasCheckConstraint("CK_Movements_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND ([SourceLineId] IS NULL OR [SourceLineId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_Movements_Kind", "[Kind] BETWEEN 1 AND 22");
            table.HasCheckConstraint("CK_Movements_SourceKind", "LEN([SourceKind]) > 0");
            table.HasCheckConstraint("CK_Movements_Cost",
                "([CostStatus] IN (1, 2) AND [CostAmount] IS NULL AND [CostCurrencyId] IS NULL) OR "
                + "([CostStatus] = 3 AND [CostAmount] IS NOT NULL AND [CostAmount] >= 0 AND [CostCurrencyId] IS NOT NULL "
                + "AND [CostCurrencyId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_Movements_PayloadHash", "LEN([PayloadHash]) = 64");
            table.HasCheckConstraint("CK_Movements_SourceGrain",
                "([SourceLineId] IS NULL AND [SourceGrain] = 1) OR ([SourceLineId] IS NOT NULL AND [SourceGrain] = 2)");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.SourceKind).HasMaxLength(64).IsRequired();
        entity.Property(x => x.CostAmount).HasPrecision(38, 18);
        entity.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.Kind, x.SourceKind, x.SourceId })
            .IsUnique()
            .HasFilter("[SourceLineId] IS NULL")
            .HasDatabaseName("UX_Movements_Source");
        entity.HasIndex(x => new { x.CompanyId, x.Kind, x.SourceKind, x.SourceId, x.SourceLineId })
            .IsUnique()
            .HasFilter("[SourceLineId] IS NOT NULL")
            .HasDatabaseName("UX_Movements_SourceLine");
        entity.HasIndex(x => new { x.CompanyId, x.RecordedAtUtc, x.Id });
        entity.HasOne<SourceGrainRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.Kind, x.SourceKind, x.SourceId, x.SourceGrain })
            .HasPrincipalKey(x => new { x.CompanyId, x.Kind, x.SourceKind, x.SourceId, x.Grain })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// One row per (company, kind, source): the grain its first movement fixed. The key holds one
    /// grain per source; the alternate key with the grain is what movements reference.
    /// </summary>
    private void ConfigureSourceGrains(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<SourceGrainRow>();
        entity.ToTable("SourceGrains", Schema, table =>
        {
            table.HasCheckConstraint("CK_SourceGrains_Grain", "[Grain] IN (1, 2)");
            table.HasCheckConstraint("CK_SourceGrains_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([SourceKind]) > 0");
        });
        entity.HasKey(x => new { x.CompanyId, x.Kind, x.SourceKind, x.SourceId });
        entity.HasAlternateKey(x => new { x.CompanyId, x.Kind, x.SourceKind, x.SourceId, x.Grain });
        entity.Property(x => x.SourceKind).HasMaxLength(64).IsRequired();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureMovementLines(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<MovementLineStorageRow>();
        entity.ToTable("MovementLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_MovementLines_LineNumber", "[LineNumber] >= 1");
            table.HasCheckConstraint("CK_MovementLines_Enums", "[Direction] IN (1, 2) AND [OwnerKind] IN (1, 2) AND [CustodianKind] IN (1, 2) AND [Block] IN (1, 2)");
            table.HasCheckConstraint("CK_MovementLines_Quantity", PhysicalQuantityCheck(strictlyPositive: true));
            table.HasCheckConstraint("CK_MovementLines_PieceCount", MovementLinePieceCountCheck);
        });
        entity.HasKey(x => new { x.CompanyId, x.MovementId, x.LineNumber });
        entity.Property(x => x.QuantityKind).HasDefaultValue(1);
        entity.HasDiscriminator(x => x.QuantityKind).HasValue<MovementLineRow>(1).HasValue<BaseUnitMovementLineRow>(2);
        modelBuilder.Entity<MovementLineRow>().Property(x => x.QuantityKg).HasPrecision(18, 3);
        var baseUnit = modelBuilder.Entity<BaseUnitMovementLineRow>();
        baseUnit.Property(x => x.BaseQuantity).HasPrecision(38, 18);
        entity.HasIndex(x => new { x.CompanyId, x.LabelId });
        entity.HasOne<MovementRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.MovementId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LabelRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LabelId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.StockQuantityKind }).OnDelete(DeleteBehavior.Restrict);
        LocationOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureBalances(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<BalanceStorageRow>();
        entity.ToTable("Balances", Schema, table =>
        {
            table.HasCheckConstraint("CK_Balances_Enums", "[OwnerKind] IN (1, 2) AND [CustodianKind] IN (1, 2) AND [Block] IN (1, 2)");
            table.HasCheckConstraint("CK_Balances_Quantity", PhysicalQuantityCheck(strictlyPositive: false));
            table.HasCheckConstraint("CK_Balances_PieceCount", BalancePieceCountCheck);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.QuantityKind).HasDefaultValue(1);
        entity.HasDiscriminator(x => x.QuantityKind).HasValue<BalanceRow>(1).HasValue<BaseUnitBalanceRow>(2);
        modelBuilder.Entity<BalanceRow>().Property(x => x.QuantityKg).HasPrecision(18, 3);
        modelBuilder.Entity<BaseUnitBalanceRow>().Property(x => x.BaseQuantity).HasPrecision(38, 18);
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => new { x.CompanyId, x.LabelId, x.OwnerKind, x.OwnerId, x.CustodianKind, x.CustodianId, x.LocationId, x.ProductId, x.Block })
            .IsUnique().HasDatabaseName("UX_Balances_Position");
        entity.HasOne<LabelRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LabelId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.StockQuantityKind }).OnDelete(DeleteBehavior.Restrict);
        LocationOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    internal const string LabelStockUnitCheck =
        "([StockQuantityKind] = 1 AND [StockUnitId] IS NULL AND [StockUnitProfileId] IS NULL AND [StockUnitProfileVersion] IS NULL AND [StockQuantityScale] IS NULL) OR "
        + "([StockQuantityKind] = 2 AND [ProductVersion] IS NOT NULL AND LEN([ProductVersion]) > 0 AND [StockUnitId] IS NOT NULL AND [StockUnitId] <> '00000000-0000-0000-0000-000000000000' AND [StockUnitProfileId] IS NOT NULL "
        + "AND [StockUnitProfileId] <> '00000000-0000-0000-0000-000000000000' AND [StockUnitProfileVersion] IS NOT NULL AND [StockUnitProfileVersion] > 0 AND [StockQuantityScale] IS NOT NULL AND [StockQuantityScale] BETWEEN 0 AND 28)";
    internal static string PhysicalQuantityCheck(bool strictlyPositive) =>
        "([QuantityKind] = 1 AND [QuantityKg] IS NOT NULL AND [QuantityKg] " + (strictlyPositive ? "> 0" : ">= 0")
        + " AND [BaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR "
        + "([QuantityKind] = 2 AND [QuantityKg] IS NULL AND [PieceCount] IS NULL AND [BaseQuantity] IS NOT NULL AND [BaseQuantity] " + (strictlyPositive ? "> 0" : ">= 0")
        + " AND [UnitId] IS NOT NULL AND [UnitId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL "
        + "AND [UnitProfileId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion] > 0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([BaseQuantity], [QuantityScale]) = [BaseQuantity])";

    /// <summary>
    /// Physical allocations are separate from stock movements (DEC-STK-003). This table stores the
    /// exact free position and optimistic version required by LOG-5. New physical-sales allocations
    /// carry their immutable demand facts; rows predating that command remain readable with null demand.
    /// </summary>
    private void ConfigureAllocations(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AllocationStorageRow>();
        entity.ToTable("Allocations", Schema, table =>
        {
            table.HasCheckConstraint("CK_Allocations_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OwnerId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CustodianId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LocationId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LabelId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Allocations_State",
                "[OwnerKind] IN (1, 2) AND [CustodianKind] IN (1, 2) AND [Block] = 1 "
                + "AND [Status] IN (1, 2, 3) AND [Version] >= 1");
            table.HasCheckConstraint("CK_Allocations_Quantity",
                AllocationPhysicalQuantityCheck);
            table.HasCheckConstraint("CK_Allocations_Demand",
                "([DemandKind] IS NULL AND [DemandId] IS NULL AND [DemandLineId] IS NULL "
                + "AND [DemandProductId] IS NULL AND [DemandProductVersion] IS NULL AND [Reason] IS NULL "
                + "AND [ReservedUntilUtc] IS NULL) "
                + "OR ([DemandKind] IS NOT NULL AND [DemandKind] IN ('sales.order-line','sales.subcontract-service-order-line') "
                + "AND [DemandId] IS NOT NULL AND [DemandId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [DemandLineId] IS NOT NULL AND [DemandLineId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [DemandProductId] IS NOT NULL AND [DemandProductId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [DemandProductVersion] IS NOT NULL AND LEN([DemandProductVersion]) > 0 "
                + "AND [Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0) "
                // B-01 (URT-D21): a Manufacturing plan input. The plan keys its input by the label, so the demand line
                // IS the allocated label; it holds until consumed or released, never until a date.
                + "OR ([DemandKind] IS NOT NULL AND [DemandKind] = 'manufacturing.plan-input' "
                + "AND [DemandId] IS NOT NULL AND [DemandId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [DemandLineId] IS NOT NULL AND [DemandLineId] = [LabelId] "
                + "AND [DemandProductId] IS NOT NULL AND [DemandProductId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [DemandProductVersion] IS NOT NULL AND LEN([DemandProductVersion]) > 0 "
                + "AND [Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND [ReservedUntilUtc] IS NULL)");
            table.HasCheckConstraint("CK_Allocations_Substitute", AllocationSubstituteCheck);
            table.HasCheckConstraint("CK_Allocations_Pieces", AllocationPiecesCheck);
            table.HasCheckConstraint("CK_Allocations_ReleasedKg",
                "[ReleasedKg] IS NULL OR ([Status] = 3 AND [ReleasedKg] > 0 AND [ReleasedKg] <= [AllocatedKg])");
            table.HasCheckConstraint("CK_Allocations_Release",
                "([Status] = 3 AND [ReleasedAtUtc] IS NOT NULL AND [ReleaseReason] IS NOT NULL "
                + "AND LEN(LTRIM(RTRIM([ReleaseReason]))) > 0) "
                + "OR ([Status] <> 3 AND [ReleasedAtUtc] IS NULL AND [ReleaseReason] IS NULL)");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id, x.QuantityKind });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.QuantityKind).HasDefaultValue(1);
        entity.HasDiscriminator(x => x.QuantityKind).HasValue<AllocationRow>(1).HasValue<BaseUnitAllocationRow>(2);
        modelBuilder.Entity<AllocationRow>().Property(x => x.AllocatedKg).HasPrecision(18, 3);
        modelBuilder.Entity<AllocationRow>().Property(x => x.RemainingKg).HasPrecision(18, 3);
        modelBuilder.Entity<AllocationRow>().Property(x => x.ReleasedKg).HasPrecision(18, 3);
        modelBuilder.Entity<BaseUnitAllocationRow>().Property(x => x.AllocatedBaseQuantity).HasPrecision(38, 18);
        modelBuilder.Entity<BaseUnitAllocationRow>().Property(x => x.RemainingBaseQuantity).HasPrecision(38, 18);
        entity.Property(x => x.DemandKind).HasMaxLength(64).IsUnicode(false);
        entity.Property(x => x.DemandProductVersion).HasMaxLength(128).IsUnicode(false);
        entity.Property(x => x.Reason).HasMaxLength(1000);
        entity.Property(x => x.ReleaseReason).HasMaxLength(1000);
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => new
        {
            x.CompanyId, x.LabelId, x.OwnerKind, x.OwnerId, x.CustodianKind, x.CustodianId, x.LocationId, x.Block, x.Status,
        }).HasDatabaseName("IX_Allocations_ActivePosition");
        entity.HasIndex(x => new { x.CompanyId, x.DemandKind, x.DemandId, x.DemandLineId, x.Status })
            .HasDatabaseName("IX_Allocations_Demand");
        // B-01: one active allocation per plan input (plan + label); a released or consumed one does not block a new one.
        entity.HasIndex(x => new { x.CompanyId, x.DemandId, x.DemandLineId })
            .IsUnique()
            .HasFilter("[Status] = 1 AND [DemandKind] = 'manufacturing.plan-input'")
            .HasDatabaseName("UX_Allocations_ActivePlanInput");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LabelRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LabelId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.StockQuantityKind }).OnDelete(DeleteBehavior.Restrict);
        LocationOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// INV-AL-1 change history: append-only (the write guard refuses any update or delete), both allocations and both
    /// labels named by (company, id), one change per source allocation version. Kind 1 = resize (source = target),
    /// 2 = move (source released, target new).
    /// </summary>
    private void ConfigureAllocationChanges(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AllocationChangeStorageRow>();
        entity.ToTable("AllocationChanges", Schema, table =>
        {
            table.HasCheckConstraint("CK_AllocationChanges_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceAllocationId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [TargetAllocationId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceLabelId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [TargetLabelId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_AllocationChanges_Kind",
                "([Kind] = 1 AND [SourceAllocationId] = [TargetAllocationId] AND [SourceLabelId] = [TargetLabelId] "
                + "AND (([QuantityKind] = 1 AND [TargetRemainingKg] <> [SourceRemainingKg]) OR ([QuantityKind] = 2 AND [TargetRemainingBaseQuantity] <> [SourceRemainingBaseQuantity]))) "
                + "OR ([Kind] = 2 AND [SourceAllocationId] <> [TargetAllocationId] AND [SourceLabelId] <> [TargetLabelId])");
            table.HasCheckConstraint("CK_AllocationChanges_State",
                AllocationChangePhysicalQuantityCheck);
            table.HasCheckConstraint("CK_AllocationChanges_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([ChangedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.QuantityKind).HasDefaultValue(1);
        entity.HasDiscriminator(x => x.QuantityKind).HasValue<AllocationChangeRow>(1).HasValue<BaseUnitAllocationChangeRow>(2);
        modelBuilder.Entity<AllocationChangeRow>().Property(x => x.SourceRemainingKg).HasPrecision(18, 3);
        modelBuilder.Entity<AllocationChangeRow>().Property(x => x.TargetRemainingKg).HasPrecision(18, 3);
        modelBuilder.Entity<BaseUnitAllocationChangeRow>().Property(x => x.SourceRemainingBaseQuantity).HasPrecision(38, 18);
        modelBuilder.Entity<BaseUnitAllocationChangeRow>().Property(x => x.TargetRemainingBaseQuantity).HasPrecision(38, 18);
        entity.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        entity.Property(x => x.ChangedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasIndex(x => new { x.CompanyId, x.SourceAllocationId, x.SourceVersion })
            .IsUnique()
            .HasDatabaseName("UX_AllocationChanges_SourceVersion");
        entity.HasIndex(x => new { x.CompanyId, x.TargetAllocationId, x.QuantityKind })
            .HasDatabaseName("IX_AllocationChanges_Target");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<AllocationStorageRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SourceAllocationId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.QuantityKind })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<AllocationStorageRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TargetAllocationId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.QuantityKind })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LabelRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SourceLabelId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.StockQuantityKind })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<LabelRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TargetLabelId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.StockQuantityKind })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// SAT-D262 moving-average purchase cost ledger: one row per (company, location, product, cost class), company-filtered, versioned.
    /// No price input is connected yet (Purchasing price input: NEEDS-SINAN, #66), so nothing writes it and the port
    /// answers NoSource; the table only fixes the owner-side shape.
    /// </summary>
    private void ConfigureAverageCostLedger(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<AverageCostLedgerRow>();
        entity.ToTable("AverageCostLedger", Schema, table =>
        {
            table.HasCheckConstraint("CK_AverageCostLedger_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LocationId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProductId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_AverageCostLedger_State", AverageCostLedgerStateCheck);
            table.HasCheckConstraint("CK_AverageCostLedger_CostClass", InventoryCostClasses.Check);
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.QuantityKg).HasPrecision(18, 3);
        entity.Property(x => x.AverageCostPerKg).HasPrecision(18, 4);
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.Property(x => x.CostClass).HasDefaultValue(InventoryCostClasses.NotChosen).ValueGeneratedNever();
        entity.HasIndex(x => new { x.CompanyId, x.LocationId, x.ProductId, x.CostClass })
            .IsUnique()
            .HasDatabaseName("UX_AverageCostLedger_Position");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        LocationOf(entity);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureOutboxMessages(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<InventoryOutboxRow>();
        entity.ToTable("OutboxMessages", Schema, table =>
        {
            table.HasCheckConstraint("CK_OutboxMessages_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [AggregateId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OutboxMessages_Envelope",
                "LEN([EventType]) > 0 AND [SchemaVersion] >= 1 AND LEN([SourceOperation]) > 0 "
                + "AND LEN([AggregateType]) > 0 AND [AggregateVersion] >= 1 AND [Sequence] >= 1 "
                + "AND LEN([CorrelationId]) > 0 AND ISJSON([PayloadJson]) = 1");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.EventType).HasMaxLength(160).IsUnicode(false).IsRequired();
        entity.Property(x => x.SourceOperation).HasMaxLength(128).IsUnicode(false).IsRequired();
        entity.Property(x => x.AggregateType).HasMaxLength(160).IsUnicode(false).IsRequired();
        entity.Property(x => x.PayloadJson).HasColumnType("nvarchar(max)").IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2").IsRequired();
        entity.Property(x => x.CausationId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        entity.Property(x => x.Position).IsRowVersion().HasConversion<byte[]>();
        entity.HasIndex(x => new { x.CompanyId, x.Position }).HasDatabaseName("IX_OutboxMessages_CompanyId_Position");
        entity.HasIndex(x => new { x.CompanyId, x.EventType, x.AggregateId, x.Sequence })
            .IsUnique().HasDatabaseName("UX_OutboxMessages_AggregateSequence");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// INV-OPEN-1: the count document and its counted pieces. A count is at one of its company's
    /// locations; every line names a label of the company and its one receipt movement (the line id is
    /// the movement id), so no line exists without its posted receipt. Append-only.
    /// </summary>
    private void ConfigureOpeningCounts(ModelBuilder modelBuilder)
    {
        var count = modelBuilder.Entity<OpeningCountRow>();
        count.ToTable("OpeningCounts", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningCounts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LocationId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OpeningCounts_Text",
                "LEN([SheetReference]) > 0 AND LEN([ContentHash]) = 64 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        count.HasKey(x => x.Id);
        count.HasAlternateKey(x => new { x.CompanyId, x.Id });
        count.Property(x => x.Id).ValueGeneratedNever();
        count.Property(x => x.SheetReference).HasMaxLength(128).IsRequired();
        count.Property(x => x.ContentHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        count.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        count.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        count.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        LocationOf(count);
        count.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<OpeningCountLineRow>();
        line.ToTable("OpeningCountLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningCountLines_LineNumber", "[LineNumber] >= 1");
            table.HasCheckConstraint("CK_OpeningCountLines_Quantity", "[QuantityKg] > 0");
            // KIM-D128 (B5): a counted piece number is positive; null = the label does not track pieces.
            table.HasCheckConstraint("CK_OpeningCountLines_Pieces", "[PieceCount] IS NULL OR [PieceCount] > 0");
        });
        line.HasKey(x => new { x.CompanyId, x.CountId, x.LineNumber });
        line.Property(x => x.QuantityKg).HasPrecision(18, 3);
        line.HasIndex(x => new { x.CompanyId, x.LineId }).IsUnique();
        line.HasOne<OpeningCountRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasOne<MovementRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        LabelOf(line);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// ADR-011 commands of the company (INV-OPEN-1 part 2): one row per (company, command, key hash), the
    /// actor, the canonical payload hash and the result a replay repeats. Append-only.
    /// </summary>
    private void ConfigureCommands(ModelBuilder modelBuilder)
    {
        var command = modelBuilder.Entity<InventoryCommandRow>();
        command.ToTable("Commands", Schema, table =>
        {
            table.HasCheckConstraint("CK_Commands_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64");
            table.HasCheckConstraint("CK_Commands_Text",
                "LEN([CommandName]) > 0 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0 AND ISJSON([ResultJson]) = 1");
        });
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        command.Property(x => x.CommandName).HasMaxLength(128).IsUnicode(false);
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// ST-05 / AT-037 (DEC-STK-007): a count of one stocked label at its stored position, and at most one decision
    /// on it. A count names its company's label and location; an approval names the adjustment movement it posted
    /// (both by (company, id)), a rejection none. Both are append-only: history is never deleted.
    /// </summary>
    private void ConfigureStockCounts(ModelBuilder modelBuilder)
    {
        var count = modelBuilder.Entity<StockCountRow>();
        count.ToTable("StockCounts", Schema, table =>
        {
            table.HasCheckConstraint("CK_StockCounts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OwnerId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CustodianId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProductId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_StockCounts_State", StockCountStateCheck);
            table.HasCheckConstraint("CK_StockCounts_PieceCount", StockCountPieceCountCheck);
            table.HasCheckConstraint("CK_StockCounts_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
        });
        count.HasKey(x => x.Id);
        count.HasAlternateKey(x => new { x.CompanyId, x.Id });
        count.Property(x => x.Id).ValueGeneratedNever();
        count.Property(x => x.BookKg).HasPrecision(18, 3);
        count.Property(x => x.CountedKg).HasPrecision(18, 3);
        count.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        count.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        count.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        count.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        count.HasIndex(x => new { x.CompanyId, x.LabelId, x.RecordedAtUtc, x.Id });
        count.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        LabelOf(count);
        LocationOf(count);
        count.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var decision = modelBuilder.Entity<StockCountDecisionRow>();
        decision.ToTable("StockCountDecisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_StockCountDecisions_Decision",
                "([Decision] = 1 AND [MovementId] IS NOT NULL "
                + "AND [MovementId] <> '00000000-0000-0000-0000-000000000000') "
                + "OR ([Decision] = 2 AND [MovementId] IS NULL)");
            table.HasCheckConstraint("CK_StockCountDecisions_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([DecidedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
        });
        decision.HasKey(x => new { x.CompanyId, x.CountId });
        decision.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        decision.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        decision.Property(x => x.DecidedBy).HasMaxLength(128).IsRequired();
        decision.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        decision.HasIndex(x => new { x.CompanyId, x.MovementId })
            .IsUnique()
            .HasFilter("[MovementId] IS NOT NULL");
        decision.HasOne<StockCountRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        decision.HasOne<MovementRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.MovementId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        decision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// ST-02 scrap write-off: a scrap of one stocked label at its stored position, and at most one decision on it. A
    /// scrap names its company's label and location; an approval names the scrap movement it posted (both by
    /// (company, id)), a rejection none. The scrap is positive and never more than the book. Both are append-only.
    /// </summary>
    private void ConfigureCustomerGoodsReceipts(ModelBuilder modelBuilder)
    {
        const string empty = "'00000000-0000-0000-0000-000000000000'";
        var arrival = modelBuilder.Entity<CustomerGoodsArrivalRow>();
        arrival.ToTable("CustomerGoodsArrivals", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerGoodsArrivals_Identity",
                $"[Id] <> {empty} AND [CompanyId] <> {empty} AND [OwnerPartyId] <> {empty} AND [OwnerPartyId] <> [CompanyId] "
                + $"AND [OwnerCompanyAccountId] <> {empty}");
            table.HasCheckConstraint("CK_CustomerGoodsArrivals_Missing",
                "([DocumentMissing] = 1 OR [WeighingMissing] = 1) AND ([DeclaredKg] IS NULL OR [DeclaredKg] > 0)");
            table.HasCheckConstraint("CK_CustomerGoodsArrivals_Text",
                "LEN([TemporaryReference]) > 0 AND LEN([ResponsiblePerson]) > 0 AND LEN([OwnerPartyVersion]) > 0 "
                + "AND LEN([OwnerAccountVersion]) > 0 AND ([Note] IS NULL OR LEN([Note]) > 0) AND LEN([PayloadHash]) = 64 "
                + "AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        arrival.HasKey(x => x.Id);
        arrival.HasAlternateKey(x => new { x.CompanyId, x.Id, x.OwnerPartyId });
        arrival.Property(x => x.Id).ValueGeneratedNever();
        arrival.Property(x => x.OwnerPartyVersion).HasMaxLength(128).IsRequired();
        arrival.Property(x => x.OwnerAccountVersion).HasMaxLength(128).IsRequired();
        arrival.Property(x => x.TemporaryReference).HasMaxLength(64).IsRequired();
        arrival.Property(x => x.ResponsiblePerson).HasMaxLength(128).IsRequired();
        arrival.Property(x => x.DeclaredKg).HasPrecision(18, 3);
        arrival.Property(x => x.Note).HasMaxLength(1000);
        arrival.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        arrival.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        arrival.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        arrival.HasIndex(x => new { x.CompanyId, x.TemporaryReference }).IsUnique();
        arrival.HasIndex(x => new { x.CompanyId, x.ArrivedAtUtc, x.Id });
        arrival.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        LocationOf(arrival);
        arrival.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var receipt = modelBuilder.Entity<CustomerGoodsReceiptRow>();
        receipt.ToTable("CustomerGoodsReceipts", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerGoodsReceipts_Identity",
                $"[Id] <> {empty} AND [CompanyId] <> {empty} AND [OwnerPartyId] <> {empty} AND [OwnerPartyId] <> [CompanyId] "
                + $"AND [OwnerCompanyAccountId] <> {empty}");
            table.HasCheckConstraint("CK_CustomerGoodsReceipts_Evidence", CustomerGoodsReceiptEvidenceCheck);
            table.HasCheckConstraint("CK_CustomerGoodsReceipts_Text",
                "LEN([OwnerPartyVersion]) > 0 AND LEN([OwnerAccountVersion]) > 0 AND ([Note] IS NULL OR LEN([Note]) > 0) "
                + "AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        receipt.HasKey(x => x.Id);
        receipt.HasAlternateKey(x => new { x.CompanyId, x.Id });
        receipt.Property(x => x.Id).ValueGeneratedNever();
        receipt.Property(x => x.OwnerPartyVersion).HasMaxLength(128).IsRequired();
        receipt.Property(x => x.OwnerAccountVersion).HasMaxLength(128).IsRequired();
        receipt.Property(x => x.DocumentNumber).HasMaxLength(64).IsRequired();
        receipt.Property(x => x.WeighingTicketNumber).HasMaxLength(64).IsRequired();
        receipt.Property(x => x.Note).HasMaxLength(1000);
        receipt.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        receipt.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        receipt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        receipt.HasIndex(x => new { x.CompanyId, x.RecordedAtUtc, x.Id });
        // One receipt completes a waiting record, and only for the owner it was recorded for.
        receipt.HasIndex(x => new { x.CompanyId, x.ArrivalId }).IsUnique().HasFilter("[ArrivalId] IS NOT NULL");
        receipt.HasOne<CustomerGoodsArrivalRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ArrivalId, x.OwnerPartyId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.OwnerPartyId }).OnDelete(DeleteBehavior.Restrict);
        receipt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        LocationOf(receipt);
        receipt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<CustomerGoodsReceiptLineRow>();
        line.ToTable("CustomerGoodsReceiptLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerGoodsReceiptLines_Quantity",
                "[LineNumber] >= 1 AND [QuantityKg] > 0 AND ([PieceCount] IS NULL OR [PieceCount] > 0)");
            table.HasCheckConstraint("CK_CustomerGoodsReceiptLines_Text", "LEN([ProductCode]) > 0 AND LEN([ProductName]) > 0");
        });
        line.HasKey(x => new { x.CompanyId, x.LineId });
        line.Property(x => x.ProductCode).HasMaxLength(256).IsRequired();
        line.Property(x => x.ProductName).HasMaxLength(512).IsRequired();
        line.Property(x => x.QuantityKg).HasPrecision(18, 3);
        line.HasIndex(x => new { x.CompanyId, x.ReceiptId, x.LineNumber }).IsUnique();
        line.HasOne<CustomerGoodsReceiptRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ReceiptId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        line.HasOne<MovementRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        LabelOf(line);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var reversal = modelBuilder.Entity<CustomerGoodsReceiptReversalRow>();
        reversal.ToTable("CustomerGoodsReceiptReversals", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerGoodsReceiptReversals_Movement", "[MovementId] <> [LineId]");
            table.HasCheckConstraint("CK_CustomerGoodsReceiptReversals_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([ReversedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        reversal.HasKey(x => new { x.CompanyId, x.LineId });
        reversal.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        reversal.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        reversal.Property(x => x.ReversedBy).HasMaxLength(128).IsRequired();
        reversal.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        reversal.HasIndex(x => new { x.CompanyId, x.MovementId }).IsUnique();
        reversal.HasOne<CustomerGoodsReceiptLineRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.LineId }).OnDelete(DeleteBehavior.Restrict);
        reversal.HasOne<MovementRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.MovementId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        reversal.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// AG-042: a document is a number and a date together, and no reference is an empty text. Whether they may be missing is
    /// the domain's evidence rule (Q-20261222-11), so the schema accepts null.
    /// </summary>
    internal const string CustomerGoodsReceiptEvidenceCheck =
        "LEN([DocumentNumber]) > 0 AND LEN([WeighingTicketNumber]) > 0";

    private void ConfigureStockScraps(ModelBuilder modelBuilder)
    {
        var scrap = modelBuilder.Entity<StockScrapRow>();
        scrap.ToTable("StockScraps", Schema, table =>
        {
            table.HasCheckConstraint("CK_StockScraps_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OwnerId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CustodianId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProductId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_StockScraps_State",
                "[OwnerKind] IN (1, 2) AND [CustodianKind] IN (1, 2) AND [Block] IN (1, 2) AND [LabelVersion] >= 1 "
                + "AND (([QuantityKind] = 1 AND [BookKg] IS NOT NULL AND [ScrapKg] IS NOT NULL AND [BookKg] > 0 AND [ScrapKg] > 0 AND [ScrapKg] <= [BookKg] "
                + "AND [BookBaseQuantity] IS NULL AND [ScrapBaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) "
                + "OR ([QuantityKind] = 2 AND [BookKg] IS NULL AND [ScrapKg] IS NULL AND [BookPieceCount] IS NULL AND [ScrapPieceCount] IS NULL "
                + "AND [BookBaseQuantity] IS NOT NULL AND [ScrapBaseQuantity] IS NOT NULL AND [BookBaseQuantity] > 0 AND [ScrapBaseQuantity] > 0 AND [ScrapBaseQuantity] <= [BookBaseQuantity] "
                + "AND [UnitId] IS NOT NULL AND [UnitId] <> '00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion] > 0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 "
                + "AND ROUND([BookBaseQuantity], [QuantityScale]) = [BookBaseQuantity] AND ROUND([ScrapBaseQuantity], [QuantityScale]) = [ScrapBaseQuantity]))");
            table.HasCheckConstraint("CK_StockScraps_PieceCount", StockScrapPieceCountCheck);
            table.HasCheckConstraint("CK_StockScraps_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
        });
        scrap.HasKey(x => x.Id);
        scrap.HasAlternateKey(x => new { x.CompanyId, x.Id });
        scrap.Property(x => x.Id).ValueGeneratedNever();
        scrap.Property(x => x.QuantityKind).HasDefaultValue(1);
        scrap.Property(x => x.BookBaseQuantity).HasPrecision(38, 18);
        scrap.Property(x => x.ScrapBaseQuantity).HasPrecision(38, 18);
        scrap.HasOne<LabelRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LabelId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.StockQuantityKind }).OnDelete(DeleteBehavior.Restrict);
        scrap.Property(x => x.BookKg).HasPrecision(18, 3);
        scrap.Property(x => x.ScrapKg).HasPrecision(18, 3);
        scrap.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        scrap.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        scrap.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        scrap.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        scrap.HasIndex(x => new { x.CompanyId, x.LabelId, x.RecordedAtUtc, x.Id });
        scrap.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        LabelOf(scrap);
        LocationOf(scrap);
        scrap.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var decision = modelBuilder.Entity<StockScrapDecisionRow>();
        decision.ToTable("StockScrapDecisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_StockScrapDecisions_Decision",
                "([Decision] = 1 AND [MovementId] IS NOT NULL "
                + "AND [MovementId] <> '00000000-0000-0000-0000-000000000000') "
                + "OR ([Decision] = 2 AND [MovementId] IS NULL)");
            table.HasCheckConstraint("CK_StockScrapDecisions_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([DecidedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
        });
        decision.HasKey(x => new { x.CompanyId, x.ScrapId });
        decision.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        decision.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        decision.Property(x => x.DecidedBy).HasMaxLength(128).IsRequired();
        decision.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        decision.HasIndex(x => new { x.CompanyId, x.MovementId })
            .IsUnique()
            .HasFilter("[MovementId] IS NOT NULL");
        decision.HasOne<StockScrapRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ScrapId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        decision.HasOne<MovementRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.MovementId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        decision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// SAT-D304 opening-stock cost: a submission of one (location, product) unit cost and at most one decision on it. A
    /// submission names its company's location (by (company, id)); the product is another module's record, referenced by
    /// identity only. The cost is positive at the ledger's precision; an approval keeps the positive stock it costed, a
    /// rejection none. Both are append-only; the cost ledger row an approval opens is the ledger's own.
    /// </summary>
    private void ConfigureOpeningCosts(ModelBuilder modelBuilder)
    {
        var openingCost = modelBuilder.Entity<OpeningCostRow>();
        openingCost.ToTable("OpeningCosts", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningCosts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LocationId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProductId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OpeningCosts_CostClass", InventoryCostClasses.Check);
            table.HasCheckConstraint("CK_OpeningCosts_Cost", "[UnitCostPerKg] > 0");
            table.HasCheckConstraint("CK_OpeningCosts_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
        });
        openingCost.HasKey(x => x.Id);
        openingCost.HasAlternateKey(x => new { x.CompanyId, x.Id });
        openingCost.Property(x => x.Id).ValueGeneratedNever();
        openingCost.Property(x => x.UnitCostPerKg).HasPrecision(18, 4);
        openingCost.Property(x => x.CostClass).HasDefaultValue(InventoryCostClasses.NotChosen).ValueGeneratedNever();
        openingCost.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        openingCost.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        openingCost.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        openingCost.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        openingCost.HasIndex(x => new { x.CompanyId, x.LocationId, x.ProductId, x.RecordedAtUtc, x.Id });
        openingCost.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        LocationOf(openingCost);
        openingCost.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var decision = modelBuilder.Entity<OpeningCostDecisionRow>();
        decision.ToTable("OpeningCostDecisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_OpeningCostDecisions_Decision",
                "([Decision] = 1 AND [CostedStockKg] IS NOT NULL AND [CostedStockKg] > 0) "
                + "OR ([Decision] = 2 AND [CostedStockKg] IS NULL)");
            table.HasCheckConstraint("CK_OpeningCostDecisions_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([DecidedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
        });
        decision.HasKey(x => new { x.CompanyId, x.OpeningCostId });
        decision.Property(x => x.CostedStockKg).HasPrecision(18, 3);
        decision.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        decision.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        decision.Property(x => x.DecidedBy).HasMaxLength(128).IsRequired();
        decision.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        decision.HasOne<OpeningCostRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpeningCostId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        decision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureInventoryTransfers(ModelBuilder modelBuilder)
    {
        var transfer = modelBuilder.Entity<InventoryTransferRow>();
        transfer.ToTable("Transfers", Schema, table =>
        {
            table.HasCheckConstraint("CK_Transfers_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceLocationId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [DestinationLocationId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceCustodianId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [DestinationCustodianId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Transfers_State",
                "[Version] >= 1 AND [Status] BETWEEN 1 AND 6 AND [SourceCustodianKind] IN (1, 2) "
                + "AND [DestinationCustodianKind] IN (1, 2) AND NOT ([SourceLocationId] = [DestinationLocationId] "
                + "AND [SourceCustodianKind] = [DestinationCustodianKind] AND [SourceCustodianId] = [DestinationCustodianId])");
            table.HasCheckConstraint("CK_Transfers_QuantityKind", "[QuantityKind] IN (1,2)");
            table.HasCheckConstraint("CK_Transfers_Text",
                "LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        transfer.HasKey(x => x.Id);
        transfer.Property(x => x.QuantityKind).HasDefaultValue(1);
        transfer.HasAlternateKey(x => new { x.CompanyId, x.Id, x.QuantityKind });
        transfer.HasAlternateKey(x => new { x.CompanyId, x.Id });
        transfer.Property(x => x.Id).ValueGeneratedNever();
        transfer.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        transfer.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        transfer.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        transfer.Property(x => x.RowVersion).IsRowVersion();
        transfer.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        transfer.HasOne<OrganizationLocationReference>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SourceLocationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        transfer.HasOne<OrganizationLocationReference>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DestinationLocationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        transfer.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<InventoryTransferLineRow>();
        line.ToTable("TransferLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferLines_Identity",
                "[LineId] <> '00000000-0000-0000-0000-000000000000' AND [LabelId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_TransferLines_State",
                "[Sequence] >= 1 AND [ExpectedLabelVersion] >= 1 AND (" + TransferPhysicalQuantityCheck("PlannedKg", "PlannedBaseQuantity") + ")");
        });
        line.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId });
        line.Property(x => x.StoredPlannedKg).HasColumnName("PlannedKg").HasPrecision(18, 3);
        line.Property(x => x.PlannedBaseQuantity).HasPrecision(38, 18);
        line.Property(x => x.QuantityKind).HasDefaultValue(1);
        line.HasAlternateKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.QuantityKind });
        line.HasOne<InventoryTransferRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TransferId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.QuantityKind }).OnDelete(DeleteBehavior.Restrict);
        line.HasOne<LabelRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LabelId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id, x.StockQuantityKind }).OnDelete(DeleteBehavior.Restrict);
        line.HasIndex(x => new { x.CompanyId, x.TransferId, x.Sequence }).IsUnique();
        line.HasIndex(x => new { x.CompanyId, x.TransferId, x.LabelId }).IsUnique();
        TransferOf(line);
        LabelOf(line);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var dispatch = modelBuilder.Entity<InventoryTransferDispatchRow>();
        dispatch.ToTable("TransferDispatches", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferDispatches_Identity",
                "[MovementId] <> '00000000-0000-0000-0000-000000000000' AND [DocumentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND ([DocumentLineId] IS NULL OR [DocumentLineId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_TransferDispatches_Text",
                "LEN([DocumentKind]) > 0 AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_TransferDispatches_DocumentVersion", TransferDispatchDocumentVersionCheck);
            table.HasCheckConstraint("CK_TransferDispatches_SourceScaleSetting", TransferDispatchSourceScaleSettingCheck);
            table.HasCheckConstraint("CK_TransferDispatches_SubcontractOrder", TransferDispatchSubcontractOrderCheck);
        });
        dispatch.HasKey(x => new { x.CompanyId, x.TransferId });
        dispatch.Property(x => x.DocumentKind).HasMaxLength(64).IsRequired();
        dispatch.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        dispatch.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        dispatch.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        dispatch.Property(x => x.SourceScaleSettingAtDispatch)
            .HasDefaultValue((int)Domain.Transfers.InventoryTransferSourceScaleSetting.Off);
        dispatch.HasIndex(x => new { x.CompanyId, x.MovementId }).IsUnique();
        TransferOf(dispatch);
        MovementOf(dispatch);
        dispatch.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        // kural: the coils that took a shipment over its subcontract order, insert-only.
        var coilExcess = modelBuilder.Entity<InventoryTransferCoilExcessRow>();
        coilExcess.ToTable("TransferCoilExcesses", Schema, table => table.HasCheckConstraint("CK_TransferCoilExcesses_State", TransferCoilExcessCheck));
        coilExcess.HasKey(x => new { x.CompanyId, x.TransferId, x.LabelId });
        coilExcess.Property(x => x.CoilNumber).HasMaxLength(64).IsRequired();
        coilExcess.Property(x => x.CoilKg).HasPrecision(18, 3);
        coilExcess.Property(x => x.OrderedKg).HasPrecision(18, 3);
        coilExcess.Property(x => x.PreviouslySentKg).HasPrecision(18, 3);
        coilExcess.Property(x => x.SendingKg).HasPrecision(18, 3);
        coilExcess.Property(x => x.ExcessKg).HasPrecision(18, 3);
        coilExcess.Property(x => x.Reason).HasMaxLength(Application.InventoryWholeCoilExcessV1.MaximumReasonLength).IsRequired();
        coilExcess.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        coilExcess.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        coilExcess.HasOne<LabelRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LabelId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        coilExcess.HasIndex(x => new { x.CompanyId, x.SubcontractOrderId });
        TransferDispatchOf(coilExcess);
        coilExcess.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        // KLN-D27 (5): one final closure per dispatch (moment and basis), insert-only.
        var closure = modelBuilder.Entity<InventoryTransferDispatchCancelClosureRow>();
        closure.ToTable("TransferDispatchCancelClosures", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferDispatchCancelClosures_Basis", "[Basis] IN (1, 2, 3, 4)");
            table.HasCheckConstraint("CK_TransferDispatchCancelClosures_Text",
                "LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        closure.HasKey(x => new { x.CompanyId, x.TransferId });
        closure.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        closure.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        TransferDispatchOf(closure);
        closure.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        // KLN-D20: one immutable cancellation per dispatch, linked to its one reverse movement.
        var cancellation = modelBuilder.Entity<InventoryTransferDispatchCancellationRow>();
        cancellation.ToTable("TransferDispatchCancellations", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferDispatchCancellations_Identity",
                "[MovementId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_TransferDispatchCancellations_Confirmations",
                "([LogisticsConfirmationVersion] IS NULL OR [LogisticsConfirmationVersion] >= 1) "
                + "AND ([EDispatchConfirmationVersion] IS NULL OR [EDispatchConfirmationVersion] >= 1)");
            table.HasCheckConstraint("CK_TransferDispatchCancellations_Text",
                "LEN([Reason]) > 0 AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        cancellation.HasKey(x => new { x.CompanyId, x.TransferId });
        cancellation.Property(x => x.Reason).HasMaxLength(Application.CancelInventoryTransferDispatchV1.MaximumReasonLength)
            .IsRequired();
        cancellation.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        cancellation.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        cancellation.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        cancellation.HasIndex(x => new { x.CompanyId, x.MovementId }).IsUnique();
        TransferDispatchOf(cancellation);
        MovementOf(cancellation);
        cancellation.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var dispatchedLine = modelBuilder.Entity<InventoryTransferDispatchLineRow>();
        dispatchedLine.ToTable("TransferDispatchLines", Schema, table =>
            table.HasCheckConstraint("CK_TransferDispatchLines_State",
                "[LabelVersionAfterDispatch] >= 2 AND (" + TransferPhysicalQuantityCheck("ActualKg", "ActualBaseQuantity") + ") AND "
                + "(([QuantityKind]=1 AND [DifferenceKg] IS NOT NULL AND [DifferenceBaseQuantity] IS NULL) OR ([QuantityKind]=2 AND [DifferenceKg] IS NULL AND [DifferenceBaseQuantity] IS NOT NULL "
                + "AND ROUND([DifferenceBaseQuantity],[QuantityScale])=[DifferenceBaseQuantity]))"));
        dispatchedLine.ToTable("TransferDispatchLines", Schema, table => table.HasCheckConstraint("CK_TransferDispatchLines_PhysicalSplit",
            "([PhysicalLabelId] IS NULL AND [PhysicalExpectedLabelVersion] IS NULL AND [SplitTransformationId] IS NULL) OR "
            + "([QuantityKind]=2 AND [PhysicalLabelId] IS NOT NULL AND [PhysicalLabelId]<>'00000000-0000-0000-0000-000000000000' AND "
            + "[PhysicalExpectedLabelVersion] IS NOT NULL AND [PhysicalExpectedLabelVersion]>=1 AND [SplitTransformationId] IS NOT NULL "
            + "AND [SplitTransformationId]<>'00000000-0000-0000-0000-000000000000')"));
        dispatchedLine.HasOne<LabelRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PhysicalLabelId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        dispatchedLine.HasOne<LabelTransformationRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SplitTransformationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        dispatchedLine.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId });
        dispatchedLine.Property(x => x.StoredActualKg).HasColumnName("ActualKg").HasPrecision(18, 3);
        dispatchedLine.Property(x => x.StoredDifferenceKg).HasColumnName("DifferenceKg").HasPrecision(18, 3);
        dispatchedLine.Property(x => x.ActualBaseQuantity).HasPrecision(38, 18);
        dispatchedLine.Property(x => x.DifferenceBaseQuantity).HasPrecision(38, 18);
        dispatchedLine.Property(x => x.QuantityKind).HasDefaultValue(1);
        dispatchedLine.HasOne<InventoryTransferLineRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.QuantityKind }).OnDelete(DeleteBehavior.Restrict);
        TransferLineOf(dispatchedLine);
        dispatchedLine.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var bucket = modelBuilder.Entity<InventoryTransferBucketRow>();
        bucket.ToTable("TransferBuckets", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferBuckets_Identity",
                "[OwnerId] <> '00000000-0000-0000-0000-000000000000' AND [CustodianId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LabelId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_TransferBuckets_State",
                "[Sequence] >= 1 AND [OwnerKind] IN (1, 2) AND [CustodianKind] IN (1, 2) AND [Block] IN (1, 2) AND (" + TransferPhysicalQuantityCheck("QuantityKg", "BaseQuantity") + ")");
            table.HasCheckConstraint("CK_TransferBuckets_PieceCount", "([QuantityKind]=1 AND (" + TransferBucketPieceCountCheck + ")) OR ([QuantityKind]=2 AND [PieceCount] IS NULL)");
        });
        bucket.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.Sequence });
        bucket.Property(x => x.StoredQuantityKg).HasColumnName("QuantityKg").HasPrecision(18, 3);
        bucket.Property(x => x.BaseQuantity).HasPrecision(38, 18);
        bucket.Property(x => x.QuantityKind).HasDefaultValue(1);
        bucket.HasOne<InventoryTransferLineRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.QuantityKind }).OnDelete(DeleteBehavior.Restrict);
        bucket.HasIndex(x => new { x.CompanyId, x.TransferId, x.LineId, x.Block }).IsUnique();
        TransferLineOf(bucket);
        LabelOf(bucket);
        LocationOf(bucket);
        bucket.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var acceptance = modelBuilder.Entity<InventoryTransferAcceptanceRow>();
        acceptance.ToTable("TransferAcceptances", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferAcceptances_Identity",
                "[MovementId] <> '00000000-0000-0000-0000-000000000000' AND [DocumentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND ([DocumentLineId] IS NULL OR [DocumentLineId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_TransferAcceptances_BaseQuantity", "[Sequence]>=1 AND (([QuantityKind]=1 AND [Sequence]=1 AND [AcceptedBaseQuantity] IS NULL AND [LabelVersionAfterAcceptance] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR "
                + "([QuantityKind]=2 AND [AcceptedBaseQuantity] IS NOT NULL AND [AcceptedBaseQuantity]>0 AND [AcceptedBaseQuantity]<100000000000000000000 AND [LabelVersionAfterAcceptance] IS NOT NULL AND [LabelVersionAfterAcceptance]>=2 "
                + "AND [UnitId] IS NOT NULL AND [UnitId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId]<>'00000000-0000-0000-0000-000000000000' "
                + "AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion]>0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([AcceptedBaseQuantity],[QuantityScale])=[AcceptedBaseQuantity]))");
            table.HasCheckConstraint("CK_TransferAcceptances_Buckets", "([QuantityKind]=1 AND [AcceptedBucketsJson] IS NULL) OR ([QuantityKind]=2 AND ([AcceptedBucketsJson] IS NULL OR (ISJSON([AcceptedBucketsJson])=1 AND LEFT([AcceptedBucketsJson],1)='[')))");
            table.HasCheckConstraint("CK_TransferAcceptances_Text",
                "LEN([DocumentKind]) > 0 AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        acceptance.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.Sequence });
        acceptance.Property(x => x.Sequence).HasDefaultValue(1);
        acceptance.Property(x => x.QuantityKind).HasDefaultValue(1);
        acceptance.HasOne<InventoryTransferLineRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.QuantityKind })
            .HasPrincipalKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.QuantityKind }).OnDelete(DeleteBehavior.Restrict);
        acceptance.Property(x => x.AcceptedBaseQuantity).HasPrecision(38, 18);
        acceptance.Property(x => x.AcceptedBucketsJson).HasMaxLength(4000);
        acceptance.HasIndex(x => new { x.CompanyId, x.DocumentId, x.DocumentLineId }).IsUnique().HasFilter("[AcceptedBaseQuantity] IS NOT NULL");
        acceptance.Property(x => x.DocumentKind).HasMaxLength(64).IsRequired();
        acceptance.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        acceptance.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        acceptance.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        acceptance.HasIndex(x => new { x.CompanyId, x.MovementId }).IsUnique();
        TransferLineOf(acceptance);
        MovementOf(acceptance);
        acceptance.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        ConfigureInventoryTransferReceipts(modelBuilder);
        ConfigureInventoryTransferReversals(modelBuilder);
    }

    /// <summary>
    /// B-22c receipt facts (KLN-D21/KLN-D23/KLN-D24). Every row is immutable and keyed by its transfer line (loss
    /// requests and their decisions also by the per-line request number, KLN-D97); the kilogram identity, the shortage
    /// movement and the excess reason are enforced by the table itself.
    /// </summary>
    private void ConfigureInventoryTransferReceipts(ModelBuilder modelBuilder)
    {
        var receipt = modelBuilder.Entity<InventoryTransferReceiptRow>();
        receipt.ToTable("TransferReceipts", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferReceipts_Quantities",
                "[DispatchedKg] > 0 AND [ReceivedKg] > 0 AND [ShortageKg] >= 0 AND [OverageKg] >= 0 "
                + "AND ([ShortageKg] = 0 OR [OverageKg] = 0) "
                + "AND [ReceivedKg] + [ShortageKg] - [OverageKg] = [DispatchedKg]");
            table.HasCheckConstraint("CK_TransferReceipts_Shortage",
                "([ShortageKg] = 0 AND [ShortageMovementId] IS NULL) OR ([ShortageKg] > 0 "
                + "AND [ShortageMovementId] IS NOT NULL AND [ShortageMovementId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_TransferReceipts_Overage",
                "([OverageKg] = 0 AND [OverageReason] IS NULL) OR ([OverageKg] > 0 "
                + "AND [OverageReason] IS NOT NULL AND LEN(LTRIM(RTRIM([OverageReason]))) > 0)");
            table.HasCheckConstraint("CK_TransferReceipts_State", "[LabelVersionAfterReceipt] >= 3");
            table.HasCheckConstraint("CK_TransferReceipts_PieceCount", TransferReceiptPieceCountCheck);
            table.HasCheckConstraint("CK_TransferReceipts_Text",
                "LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        receipt.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId });
        receipt.Property(x => x.DispatchedKg).HasPrecision(18, 3);
        receipt.Property(x => x.ReceivedKg).HasPrecision(18, 3);
        receipt.Property(x => x.ShortageKg).HasPrecision(18, 3);
        receipt.Property(x => x.OverageKg).HasPrecision(18, 3);
        receipt.Property(x => x.OverageReason).HasMaxLength(Application.InventoryTransferReceiptApiV1.MaximumTextLength);
        receipt.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        receipt.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        receipt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        receipt.HasIndex(x => new { x.CompanyId, x.ShortageMovementId })
            .IsUnique()
            .HasFilter("[ShortageMovementId] IS NOT NULL");
        receipt.Property(x => x.AcceptanceSequence).HasDefaultValue(1);
        receipt.HasOne<InventoryTransferAcceptanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.AcceptanceSequence })
            .HasPrincipalKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.Sequence })
            .OnDelete(DeleteBehavior.Restrict);
        receipt.HasOne<MovementRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ShortageMovementId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        receipt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var overage = modelBuilder.Entity<InventoryTransferOverageDecisionRow>();
        overage.ToTable("TransferOverageDecisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferOverageDecisions_Decision",
                "([Decision] = 1 AND [MovementId] IS NOT NULL "
                + "AND [MovementId] <> '00000000-0000-0000-0000-000000000000') "
                + "OR ([Decision] = 2 AND [MovementId] IS NULL)");
            table.HasCheckConstraint("CK_TransferOverageDecisions_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([DecidedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_TransferOverageDecisions_RequestNumber", TransferOverageRequestNumberCheck);
        });
        overage.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.RequestNumber });
        overage.Property(x => x.Reason).HasMaxLength(Application.InventoryTransferReceiptApiV1.MaximumTextLength)
            .IsRequired();
        overage.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        overage.Property(x => x.DecidedBy).HasMaxLength(128).IsRequired();
        overage.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        overage.HasIndex(x => new { x.CompanyId, x.MovementId })
            .IsUnique()
            .HasFilter("[MovementId] IS NOT NULL");
        overage.HasIndex(x => new { x.CompanyId, x.TransferId, x.LineId })
            .IsUnique()
            .HasFilter(TransferOverageApprovalFilter);
        overage.HasOne<InventoryTransferReceiptRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TransferId, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.TransferId, x.LineId })
            .OnDelete(DeleteBehavior.Restrict);
        overage.HasOne<MovementRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.MovementId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        overage.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var overageRenewal = modelBuilder.Entity<InventoryTransferOverageRenewalRow>();
        overageRenewal.ToTable("TransferOverageRenewals", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferOverageRenewals_Quantity", "[OverageKg] > 0");
            table.HasCheckConstraint("CK_TransferOverageRenewals_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_TransferOverageRenewals_RequestNumber", TransferOverageRenewalNumberCheck);
            table.HasCheckConstraint("CK_TransferOverageRenewals_PieceCount", TransferOverageRenewalPieceCountCheck);
        });
        overageRenewal.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.RequestNumber });
        overageRenewal.Property(x => x.OverageKg).HasPrecision(18, 3);
        overageRenewal.Property(x => x.Reason)
            .HasMaxLength(Application.InventoryTransferReceiptApiV1.MaximumTextLength).IsRequired();
        overageRenewal.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        overageRenewal.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        overageRenewal.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        overageRenewal.HasOne<InventoryTransferReceiptRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TransferId, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.TransferId, x.LineId })
            .OnDelete(DeleteBehavior.Restrict);
        overageRenewal.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var lossRequest = modelBuilder.Entity<InventoryTransferLossRequestRow>();
        lossRequest.ToTable("TransferLossRequests", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferLossRequests_Text",
                "LEN(LTRIM(RTRIM([Explanation]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_TransferLossRequests_RequestNumber", TransferLossRequestNumberCheck);
        });
        lossRequest.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.RequestNumber });
        lossRequest.Property(x => x.Explanation)
            .HasMaxLength(Application.InventoryTransferReceiptApiV1.MaximumTextLength).IsRequired();
        lossRequest.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        lossRequest.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        lossRequest.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        TransferLineOf(lossRequest);
        lossRequest.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var lossDecision = modelBuilder.Entity<InventoryTransferLossDecisionRow>();
        lossDecision.ToTable("TransferLossDecisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferLossDecisions_Decision",
                "([Decision] = 1 AND [MovementId] IS NOT NULL "
                + "AND [MovementId] <> '00000000-0000-0000-0000-000000000000') "
                + "OR ([Decision] = 2 AND [MovementId] IS NULL)");
            table.HasCheckConstraint("CK_TransferLossDecisions_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([DecidedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0");
        });
        lossDecision.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.RequestNumber });
        lossDecision.Property(x => x.Reason).HasMaxLength(Application.InventoryTransferReceiptApiV1.MaximumTextLength)
            .IsRequired();
        lossDecision.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        lossDecision.Property(x => x.DecidedBy).HasMaxLength(128).IsRequired();
        lossDecision.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        lossDecision.HasIndex(x => new { x.CompanyId, x.MovementId })
            .IsUnique()
            .HasFilter("[MovementId] IS NOT NULL");
        lossDecision.HasIndex(x => new { x.CompanyId, x.TransferId, x.LineId })
            .IsUnique()
            .HasFilter(TransferLossApprovalFilter);
        lossDecision.HasOne<InventoryTransferLossRequestRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.RequestNumber })
            .HasPrincipalKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.RequestNumber })
            .OnDelete(DeleteBehavior.Restrict);
        lossDecision.HasOne<MovementRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.MovementId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        lossDecision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var lossWithdrawal = modelBuilder.Entity<InventoryTransferLossWithdrawalRow>();
        lossWithdrawal.ToTable("TransferLossWithdrawals", Schema, table =>
            table.HasCheckConstraint("CK_TransferLossWithdrawals_Text",
                "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([WithdrawnBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0"));
        lossWithdrawal.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.RequestNumber });
        lossWithdrawal.Property(x => x.Reason)
            .HasMaxLength(Application.InventoryTransferReceiptApiV1.MaximumTextLength).IsRequired();
        lossWithdrawal.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        lossWithdrawal.Property(x => x.WithdrawnBy).HasMaxLength(128).IsRequired();
        lossWithdrawal.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        lossWithdrawal.HasOne<InventoryTransferLossRequestRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.RequestNumber })
            .HasPrincipalKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.RequestNumber })
            .OnDelete(DeleteBehavior.Restrict);
        lossWithdrawal.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// KLN-D22 reverse transfer links. The reverse transfer is an ordinary transfer row; this link adds the mandatory
    /// reason and the original transfer. Each reverse line points at an ACCEPTED original line (the foreign key targets
    /// the acceptance), so the database refuses a link to a line that was never accepted. Every row is immutable.
    /// </summary>
    private void ConfigureInventoryTransferReversals(ModelBuilder modelBuilder)
    {
        var reversal = modelBuilder.Entity<InventoryTransferReversalRow>();
        reversal.ToTable("TransferReversals", Schema, table =>
        {
            table.HasCheckConstraint("CK_TransferReversals_Identity", TransferReversalIdentityCheck);
            table.HasCheckConstraint("CK_TransferReversals_Text", TransferReversalTextCheck);
        });
        reversal.HasKey(x => new { x.CompanyId, x.TransferId });
        reversal.HasAlternateKey(x => new { x.CompanyId, x.TransferId, x.OriginalTransferId });
        reversal.Property(x => x.Reason).HasMaxLength(Application.InventoryTransferReverseApiV1.MaximumReasonLength)
            .IsRequired();
        reversal.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        reversal.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        reversal.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        reversal.HasIndex(x => new { x.CompanyId, x.OriginalTransferId });
        TransferOf(reversal);
        reversal.HasOne<InventoryTransferRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OriginalTransferId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        reversal.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<InventoryTransferReversalLineRow>();
        line.ToTable("TransferReversalLines", Schema, table =>
            table.HasCheckConstraint("CK_TransferReversalLines_Identity", TransferReversalLineIdentityCheck));
        line.HasKey(x => new { x.CompanyId, x.TransferId, x.LineId });
        line.HasIndex(x => new { x.CompanyId, x.TransferId, x.OriginalLineId }).IsUnique();
        line.HasIndex(x => new { x.CompanyId, x.OriginalTransferId, x.OriginalLineId });
        TransferLineOf(line);
        line.HasOne<InventoryTransferReversalRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.TransferId, x.OriginalTransferId })
            .HasPrincipalKey(x => new { x.CompanyId, x.TransferId, x.OriginalTransferId })
            .OnDelete(DeleteBehavior.Restrict);
        line.Property(x => x.AcceptanceSequence).HasDefaultValue(1);
        line.HasOne<InventoryTransferAcceptanceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OriginalTransferId, x.OriginalLineId, x.AcceptanceSequence })
            .HasPrincipalKey(x => new { x.CompanyId, x.TransferId, x.LineId, x.Sequence })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private static void TransferOf<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : class, IInventoryTenantRow
    {
        entity.HasOne<InventoryTransferRow>().WithMany()
            .HasForeignKey("CompanyId", "TransferId")
            .HasPrincipalKey(nameof(InventoryTransferRow.CompanyId), nameof(InventoryTransferRow.Id))
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void TransferDispatchOf<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : class, IInventoryTenantRow
    {
        entity.HasOne<InventoryTransferDispatchRow>().WithMany()
            .HasForeignKey("CompanyId", "TransferId")
            .HasPrincipalKey(nameof(InventoryTransferDispatchRow.CompanyId), nameof(InventoryTransferDispatchRow.TransferId))
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void TransferLineOf<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : class, IInventoryTenantRow
    {
        entity.HasOne<InventoryTransferLineRow>().WithMany()
            .HasForeignKey("CompanyId", "TransferId", "LineId")
            .HasPrincipalKey(nameof(InventoryTransferLineRow.CompanyId), nameof(InventoryTransferLineRow.TransferId),
                nameof(InventoryTransferLineRow.LineId))
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void MovementOf<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : class, IInventoryTenantRow
    {
        entity.HasOne<MovementRow>().WithMany()
            .HasForeignKey("CompanyId", "MovementId")
            .HasPrincipalKey(nameof(MovementRow.CompanyId), nameof(MovementRow.Id))
            .OnDelete(DeleteBehavior.Restrict);
    }

    /// <summary>A row of one label, bound by (company, label) so it can never name another company's label.</summary>
    private static void LabelOf<TRow>(EntityTypeBuilder<TRow> entity)
        where TRow : class, IInventoryTenantRow
    {
        entity.HasOne<LabelRow>().WithMany()
            .HasForeignKey("CompanyId", "LabelId")
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    /// <summary>A row at one location, bound by (company, location) to Organization's alternate key.</summary>
    private static void LocationOf<TRow>(EntityTypeBuilder<TRow> entity)
        where TRow : class, IInventoryTenantRow
    {
        entity.HasOne<OrganizationLocationReference>().WithMany()
            .HasForeignKey("CompanyId", "LocationId")
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    /// <summary>
    /// F-017 STOK §3.2 (F017-b): future supply allocations and their per purchase line ledger. The purchase line and the Sales line
    /// are other modules' records, referenced by identity only (no foreign key across modules). Every allocation names its ledger
    /// row (company, purchase order, purchase line); both rows are company-filtered and never deleted.
    /// </summary>
    private void ConfigureFutureSupply(ModelBuilder modelBuilder)
    {
        var ledger = modelBuilder.Entity<FutureSupplyLineRow>();
        ledger.ToTable("FutureSupplyLines", Schema, table =>
            table.HasCheckConstraint("CK_FutureSupplyLines_Ledger", FutureSupplyLineLedgerCheck));
        ledger.HasKey(x => new { x.CompanyId, x.PurchaseOrderId, x.PurchaseOrderLineId });
        ledger.Property(x => x.AllocatableSnapshot).HasPrecision(18, 3);
        ledger.Property(x => x.ActiveAllocated).HasPrecision(18, 3);
        ledger.Property(x => x.RowVersion).IsRowVersion();
        ledger.HasIndex(x => new { x.CompanyId, x.PurchaseOrderLineId })
            .IsUnique()
            .HasDatabaseName("UX_FutureSupplyLines_PurchaseLine");
        ledger.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        ledger.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var entity = modelBuilder.Entity<FutureSupplyAllocationRow>();
        entity.ToTable("FutureSupplyAllocations", Schema, table =>
        {
            table.HasCheckConstraint("CK_FutureSupplyAllocations_Identity", FutureSupplyAllocationIdentityCheck);
            table.HasCheckConstraint("CK_FutureSupplyAllocations_Kinds", FutureSupplyAllocationKindsCheck);
            table.HasCheckConstraint("CK_FutureSupplyAllocations_Quantity", FutureSupplyAllocationQuantityCheck);
            table.HasCheckConstraint("CK_FutureSupplyAllocations_Release", FutureSupplyAllocationReleaseCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.SourceKind).HasMaxLength(64).IsUnicode(false);
        entity.Property(x => x.DemandKind).HasMaxLength(64).IsUnicode(false);
        entity.Property(x => x.ProductVersion).HasMaxLength(128).IsUnicode(false);
        entity.Property(x => x.AllocatedQuantity).HasPrecision(18, 3);
        entity.Property(x => x.RemainingQuantity).HasPrecision(18, 3);
        entity.Property(x => x.ReleasedQuantity).HasPrecision(18, 3);
        entity.Property(x => x.Reason).HasMaxLength(1000);
        entity.Property(x => x.ReleaseReasonCode).HasMaxLength(64).IsUnicode(false);
        entity.Property(x => x.ReleaseOrigin).HasMaxLength(16).IsUnicode(false);
        entity.Property(x => x.ReleaseReason).HasMaxLength(1000);
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.HasIndex(x => new { x.CompanyId, x.PurchaseOrderLineId, x.Status })
            .HasDatabaseName("IX_FutureSupplyAllocations_PurchaseLine");
        entity.HasIndex(x => new { x.CompanyId, x.DemandKind, x.DemandId, x.DemandLineId, x.Status })
            .HasDatabaseName("IX_FutureSupplyAllocations_Demand");
        entity.HasOne<FutureSupplyLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PurchaseOrderId, x.PurchaseOrderLineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.PurchaseOrderId, x.PurchaseOrderLineId })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        // F-017 STOK §3.5 (F017-c): the receipt's link from a future allocation to the physical allocation it became (or to the
        // failed business link). Insert-only; one row per acceptance and future allocation.
        var conversion = modelBuilder.Entity<FutureSupplyConversionRow>();
        conversion.ToTable("FutureSupplyConversions", Schema, table =>
        {
            table.HasCheckConstraint("CK_FutureSupplyConversions_Identity", FutureSupplyConversionIdentityCheck);
            table.HasCheckConstraint("CK_FutureSupplyConversions_Outcome", FutureSupplyConversionOutcomeCheck);
        });
        conversion.HasKey(x => x.Id);
        conversion.HasAlternateKey(x => new { x.CompanyId, x.Id });
        conversion.Property(x => x.Id).ValueGeneratedNever();
        conversion.Property(x => x.Quantity).HasPrecision(18, 3);
        conversion.Property(x => x.PhysicalQuantityKg).HasPrecision(18, 3);
        conversion.Property(x => x.FailureReason).HasMaxLength(64).IsUnicode(false);
        conversion.HasIndex(x => new { x.CompanyId, x.AcceptanceId, x.FutureAllocationId })
            .IsUnique()
            .HasDatabaseName("UX_FutureSupplyConversions_Acceptance");
        conversion.HasIndex(x => new { x.CompanyId, x.FutureAllocationId })
            .HasDatabaseName("IX_FutureSupplyConversions_FutureAllocation");
        conversion.HasIndex(x => new { x.CompanyId, x.PhysicalAllocationId })
            .IsUnique()
            .HasFilter("[PhysicalAllocationId] IS NOT NULL")
            .HasDatabaseName("UX_FutureSupplyConversions_PhysicalAllocation");
        conversion.HasOne<FutureSupplyAllocationRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FutureAllocationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        conversion.HasOne<AllocationStorageRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PhysicalAllocationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        LabelOf(conversion);
        conversion.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        conversion.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureGoodsReceiptReversals(ModelBuilder modelBuilder)
    {
        var receipt = modelBuilder.Entity<GoodsReceiptReversalRow>();
        receipt.ToTable("GoodsReceiptReversals", Schema, table =>
        {
            table.HasCheckConstraint("CK_GoodsReceiptReversals_Identity", GoodsReceiptReversalIdentityCheck);
            table.HasCheckConstraint("CK_GoodsReceiptReversals_Quantity", "[QuantityKg] > 0");
            table.HasCheckConstraint("CK_GoodsReceiptReversals_Text", GoodsReceiptReversalTextCheck);
        });
        receipt.HasKey(row => new { row.CompanyId, row.Id });
        receipt.Property(row => row.QuantityKg).HasPrecision(18, 3);
        receipt.Property(row => row.Reason).HasMaxLength(1000);
        receipt.Property(row => row.RecordedBy).HasMaxLength(128);
        receipt.Property(row => row.CorrelationId).HasMaxLength(128);
        receipt.HasIndex(row => new { row.CompanyId, row.AcceptanceId });
        receipt.HasIndex(row => new { row.CompanyId, row.MovementId }).IsUnique();
        MovementOf(receipt);
        receipt.HasOne<MovementRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.OriginalMovementId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        LabelOf(receipt);
        receipt.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);

        var conversion = modelBuilder.Entity<FutureSupplyConversionReversalRow>();
        conversion.ToTable("FutureSupplyConversionReversals", Schema, table =>
            table.HasCheckConstraint("CK_FutureSupplyConversionReversals_Quantity", FutureSupplyConversionReversalQuantityCheck));
        conversion.HasKey(row => new { row.CompanyId, row.ReversalId, row.ConversionId });
        foreach (var property in new[] { nameof(FutureSupplyConversionReversalRow.UndoneQuantity),
                     nameof(FutureSupplyConversionReversalRow.UndoneKg), nameof(FutureSupplyConversionReversalRow.ReopenedQuantity),
                     nameof(FutureSupplyConversionReversalRow.OverflowReleasedQuantity), nameof(FutureSupplyConversionReversalRow.UnheldQuantity) })
            conversion.Property<decimal>(property).HasPrecision(18, 3);
        conversion.HasOne<GoodsReceiptReversalRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.ReversalId })
            .OnDelete(DeleteBehavior.Restrict);
        conversion.HasOne<FutureSupplyConversionRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.ConversionId })
            .HasPrincipalKey(row => new { row.CompanyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        conversion.HasIndex(row => new { row.CompanyId, row.ConversionId });
        conversion.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }

    private void ApplyWriteGuards()
    {
        InventoryAuditEventTenantGuard.Validate(this, companyContext);

        foreach (var entry in ChangeTracker.Entries<IInventoryTenantRow>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException("Stok kayıtları silinmez; düzeltme yeni bir harekettir.");
            }

            if (entry.Entity.CompanyId == Guid.Empty)
            {
                throw new InvalidOperationException("Stok kaydı CompanyId olmadan yazılamaz.");
            }

            if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException("Stok kaydı yalnız aktif şirket bağlamında ve o şirket için yazılır.");
            }

            if (entry.State == EntityState.Modified)
            {
                string[] allowed = entry.Entity switch
                {
                    NegativeStockValidationGuardRow => [nameof(NegativeStockValidationGuardRow.Version)],
                    SubcontractProcessingRow { Status: not SubcontractProcessingRow.Pending } =>
                    [
                        nameof(SubcontractProcessingRow.Status), nameof(SubcontractProcessingRow.ClosedBy),
                        nameof(SubcontractProcessingRow.ClosedAtUtc), nameof(SubcontractProcessingRow.ClosingReason),
                    ],
                    ShipmentShortfallRow { Status: not ShipmentShortfallRow.Pending } =>
                    [
                        nameof(ShipmentShortfallRow.Status), nameof(ShipmentShortfallRow.DecidedBy),
                        nameof(ShipmentShortfallRow.DecidedAtUtc), nameof(ShipmentShortfallRow.DecisionReason),
                    ],
                    SubcontractOwnerPermissionRow { Status: not SubcontractOwnerPermissionRow.Pending } =>
                    [
                        nameof(SubcontractOwnerPermissionRow.Status), nameof(SubcontractOwnerPermissionRow.DecidedBy),
                        nameof(SubcontractOwnerPermissionRow.DecidedAtUtc), nameof(SubcontractOwnerPermissionRow.DecisionReason),
                    ],
                    CustomerReturnStockRow =>
                    [
                        nameof(CustomerReturnStockRow.AcceptedKg), nameof(CustomerReturnStockRow.AcceptedPieces),
                        nameof(CustomerReturnStockRow.RejectedKg), nameof(CustomerReturnStockRow.RejectedPieces),
                        nameof(CustomerReturnStockRow.SentBackKg), nameof(CustomerReturnStockRow.SentBackPieces),
                    ],
                    LabelRow =>
                    [
                        nameof(LabelRow.Classification), nameof(LabelRow.Version), nameof(LabelRow.UpdatedAtUtc),
                        // URT-D128: goods get another class only together with the record of the change.
                        nameof(LabelRow.CostClass),
                    ],
                    // AK-2b: a piece-tracking position moves its piece count with its kg (null stays null on a kg-only position).
                    BalanceRow => [nameof(BalanceRow.QuantityKg), nameof(BalanceRow.PieceCount)],
                    BaseUnitBalanceRow => [nameof(BaseUnitBalanceRow.BaseQuantity)],
                    AverageCostLedgerRow =>
                    [
                        // SAT-D262: the position's state moves; its identity (company, location, product) never does.
                        nameof(AverageCostLedgerRow.Status), nameof(AverageCostLedgerRow.UnreadableReason),
                        nameof(AverageCostLedgerRow.QuantityKg), nameof(AverageCostLedgerRow.AverageCostPerKg),
                        nameof(AverageCostLedgerRow.Version), nameof(AverageCostLedgerRow.UpdatedAtUtc),
                    ],
                    CurrencyAverageCostLedgerRow =>
                    [
                        nameof(CurrencyAverageCostLedgerRow.Status), nameof(CurrencyAverageCostLedgerRow.UnreadableReason),
                        nameof(CurrencyAverageCostLedgerRow.QuantityKg), nameof(CurrencyAverageCostLedgerRow.AverageCostPerKg),
                        nameof(CurrencyAverageCostLedgerRow.Version), nameof(CurrencyAverageCostLedgerRow.UpdatedAtUtc),
                    ],
                    ExactCostPoolRow =>
                    [
                        nameof(ExactCostPoolRow.Status), nameof(ExactCostPoolRow.UnreadableReason),
                        nameof(ExactCostPoolRow.QuantityRatioJson), nameof(ExactCostPoolRow.AverageCostPerKg),
                        nameof(ExactCostPoolRow.AverageCostPerBaseUnit),
                        nameof(ExactCostPoolRow.Version), nameof(ExactCostPoolRow.UpdatedAtUtc),
                    ],
                    ManufacturingCostGenerationRow =>
                    [
                        nameof(ManufacturingCostGenerationRow.Version), nameof(ManufacturingCostGenerationRow.State),
                        nameof(ManufacturingCostGenerationRow.LastResultJson), nameof(ManufacturingCostGenerationRow.UpdatedAtUtc),
                    ],
                    AllocationRow =>
                    [
                        // INV-AL-1 change: an in-place resize re-states AllocatedKg (consumed part kept exactly).
                        nameof(AllocationRow.AllocatedKg),
                        nameof(AllocationRow.RemainingKg), nameof(AllocationRow.Status),
                        nameof(AllocationRow.Version), nameof(AllocationRow.UpdatedAtUtc),
                        nameof(AllocationRow.ReleasedAtUtc), nameof(AllocationRow.ReleaseReason),
                        // B-01: a plan-input release records the kg it returned to free stock.
                        nameof(AllocationRow.ReleasedKg),
                        // AK-4b: a piece-holding allocation re-states its pieces with its kg (resize, move, consume, release).
                        nameof(AllocationRow.AllocatedPieces), nameof(AllocationRow.RemainingPieces),
                    ],
                    BaseUnitAllocationRow =>
                    [
                        nameof(BaseUnitAllocationRow.AllocatedBaseQuantity), nameof(BaseUnitAllocationRow.RemainingBaseQuantity),
                        nameof(BaseUnitAllocationRow.Status), nameof(BaseUnitAllocationRow.Version), nameof(BaseUnitAllocationRow.UpdatedAtUtc),
                        nameof(BaseUnitAllocationRow.ReleasedAtUtc), nameof(BaseUnitAllocationRow.ReleaseReason),
                    ],
                    // F-017 STOK §3.3: a release moves the remainder and records its reason; identity and demand never move.
                    FutureSupplyAllocationRow =>
                    [
                        nameof(FutureSupplyAllocationRow.RemainingQuantity),
                        nameof(FutureSupplyAllocationRow.ReleasedQuantity), nameof(FutureSupplyAllocationRow.Status),
                        nameof(FutureSupplyAllocationRow.ReleaseReasonCode), nameof(FutureSupplyAllocationRow.ReleaseOrigin),
                        nameof(FutureSupplyAllocationRow.ReleaseReason), nameof(FutureSupplyAllocationRow.Version),
                        nameof(FutureSupplyAllocationRow.UpdatedAtUtc), nameof(FutureSupplyAllocationRow.ReleasedAtUtc),
                    ],
                    // F-017 STOK §3.2 step 4: the ledger's sums move; its purchase line identity and unit never do.
                    FutureSupplyLineRow =>
                    [
                        nameof(FutureSupplyLineRow.AllocatableSnapshot), nameof(FutureSupplyLineRow.ActiveAllocated),
                        nameof(FutureSupplyLineRow.Version), nameof(FutureSupplyLineRow.UpdatedAtUtc),
                    ],
                    InventoryTransferRow =>
                    [
                        nameof(InventoryTransferRow.Version), nameof(InventoryTransferRow.Status),
                        nameof(InventoryTransferRow.UpdatedAtUtc),
                    ],
                    // P2-b (YOL-D51): only the whole-batch decision and the apply outcome move; the file, its hash and
                    // totals never do. A line changes only by being released when its batch is rejected.
                    InventoryOpeningBatchRow =>
                    [
                        nameof(InventoryOpeningBatchRow.Status), nameof(InventoryOpeningBatchRow.DecidedBy),
                        nameof(InventoryOpeningBatchRow.DecidedAtUtc), nameof(InventoryOpeningBatchRow.DecisionReason),
                        nameof(InventoryOpeningBatchRow.Version), nameof(InventoryOpeningBatchRow.ApplyFailureCode),
                    ],
                    InventoryOpeningBatchLineRow => [nameof(InventoryOpeningBatchLineRow.Released)],
                    LotTraceReservationRow => [nameof(LotTraceReservationRow.LinkedAtUtc)],
                    _ => [],
                };
                var changed = entry.Properties
                    .Where(property => property.IsModified && !property.Metadata.IsConcurrencyToken)
                    .Select(property => property.Metadata.Name)
                    .Where(name => !allowed.Contains(name))
                    .ToArray();
                if (changed.Length > 0 || (allowed.Length == 0))
                {
                    throw new InvalidOperationException(
                        "Stok kaydının yalnız izinli alanı değişir; hareketler, satırlar, baskılar ve belge ekleri değişmez.");
                }
            }
        }
    }
}
