using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Modules.Inventory.Infrastructure.WorkInbox;

internal sealed partial class InventoryStockScrapWorkInboxSourceV1
{
    private static bool TryBaseSnapshot(Guid company, StockScrapRow row, StockScrapDecisionRow? decision,
        string? labelCode, out WorkApprovalDecisionSnapshotV1 snapshot)
    {
        snapshot = null!;
        if (row.CompanyId != company || row.Id == Guid.Empty || row.LabelId == Guid.Empty || row.LabelVersion < 1
            || row.OwnerId == Guid.Empty || row.CustodianId == Guid.Empty || row.LocationId == Guid.Empty || row.ProductId == Guid.Empty
            || row.OwnerKind is not (1 or 2) || row.CustodianKind is not (1 or 2) || row.Block is not (1 or 2)
            || row.BookKg is not null || row.ScrapKg is not null || row.BookPieceCount is not null || row.ScrapPieceCount is not null
            || row.BookBaseQuantity is not > 0 || row.ScrapBaseQuantity is not > 0 || row.ScrapBaseQuantity > row.BookBaseQuantity
            || row.UnitId is null || row.UnitId == Guid.Empty || row.UnitProfileId is null || row.UnitProfileId == Guid.Empty
            || row.UnitProfileVersion is not > 0 || row.QuantityScale is null or < 0 or > 18
            || string.IsNullOrWhiteSpace(row.RecordedBy) || row.RecordedBy.Length > 128
            || string.IsNullOrWhiteSpace(row.Reason) || row.Reason.Length > 1000
            || row.ScrappedAtUtc == default || row.ScrappedAtUtc.Offset != TimeSpan.Zero
            || row.RecordedAtUtc == default || row.RecordedAtUtc.Offset != TimeSpan.Zero
            || labelCode is not null && !InventoryPendingApprovalReadContractV1.IsCanonicalLabelCode(labelCode)
            || decision is not null && (decision.CompanyId != company || decision.ScrapId != row.Id
                || decision.Decision is not (1 or 2) || string.IsNullOrWhiteSpace(decision.DecidedBy)
                || decision.DecidedBy == row.RecordedBy || string.IsNullOrWhiteSpace(decision.Reason)
                || decision.Reason.Length > 1000 || decision.DecidedAtUtc == default || decision.DecidedAtUtc.Offset != TimeSpan.Zero
                || (decision.Decision == 1 ? decision.MovementId is null || decision.MovementId == Guid.Empty : decision.MovementId is not null))) return false;
        InventoryStockScrapViewV2 view;
        try { view = InventoryStore.BaseStockScrapView(row, decision); }
        catch (InventoryStockScrapException) { return false; }
        catch (ArgumentException) { return false; }
        var scrap = new WorkInventoryBaseUnitStockScrapPreviewV1(view.LabelId, view.LabelVersion, view.OwnerKind, view.OwnerId,
            view.CustodianKind, view.CustodianId, view.LocationId, view.ProductId, view.Block, view.UnitId, view.UnitProfileId,
            view.UnitProfileVersion, view.QuantityScale, view.BookQuantity, view.ScrapQuantity, view.RemainingQuantity,
            view.ScrappedAtUtc, view.Reason, row.RecordedBy, view.RecordedAtUtc);
        var item = new WorkInboxItemV1("inventory", KindName, row.Id, labelCode ?? Short(row.LabelId), row.RecordedAtUtc,
            "/onaylarim/" + KindName + "/" + row.Id.ToString("D"), row.RecordedBy,
            [new(RequestRule, null, view.ScrapQuantity, null, view.UnitId.ToString("D"))],
            [new("inventory-label", labelCode ?? Short(row.LabelId), row.LabelId, null),
             new("product", Short(row.ProductId), row.ProductId, null), new("location", Short(row.LocationId), row.LocationId, null)], null);
        snapshot = new(company, item, decision is null ? "1" : "2", decision is null)
            { InventoryBaseUnitStockScrapProof = new(company, row.Id, scrap, view.Status) };
        return true;
    }
}
