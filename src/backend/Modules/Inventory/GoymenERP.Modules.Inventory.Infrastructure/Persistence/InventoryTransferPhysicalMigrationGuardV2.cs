namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;
/// <summary>First Down operation for the additive base-transfer forward fix. Never discard real physical evidence or collapse partial history.</summary>
internal static class InventoryTransferPhysicalMigrationGuardV2
{
    internal const int ThrowCode = 52380;
    internal const string CommandText = "IF EXISTS (SELECT 1 FROM [inventory].[Transfers] WHERE [QuantityKind]<>1) "
        + "OR EXISTS (SELECT 1 FROM [inventory].[TransferLines] WHERE [QuantityKind]<>1 OR [PlannedKg] IS NULL OR [PlannedBaseQuantity] IS NOT NULL) "
        + "OR EXISTS (SELECT 1 FROM [inventory].[TransferDispatchLines] WHERE [QuantityKind]<>1 OR [ActualKg] IS NULL OR [DifferenceKg] IS NULL OR [ActualBaseQuantity] IS NOT NULL) "
        + "OR EXISTS (SELECT 1 FROM [inventory].[TransferBuckets] WHERE [QuantityKind]<>1 OR [QuantityKg] IS NULL OR [BaseQuantity] IS NOT NULL) "
        + "OR EXISTS (SELECT 1 FROM [inventory].[TransferAcceptances] WHERE [QuantityKind]<>1 OR [Sequence]<>1 OR [AcceptedBaseQuantity] IS NOT NULL OR [LabelVersionAfterAcceptance] IS NOT NULL OR [AcceptedBucketsJson] IS NOT NULL) "
        + "OR EXISTS (SELECT 1 FROM [inventory].[TransferReceipts] WHERE [AcceptanceSequence]<>1) "
        + "OR EXISTS (SELECT 1 FROM [inventory].[TransferReversalLines] WHERE [AcceptanceSequence]<>1) "
        + "OR EXISTS (SELECT 1 FROM [inventory].[TransferReceiptDocumentVersions] WHERE JSON_VALUE([LinesJson], '$[0].receivedQuantity') IS NOT NULL) "
        + "THROW 52380, 'Cannot remove base-unit transfer quantities or partial physical acceptance history.', 1;";
}
