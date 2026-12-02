using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.WorkRuntime;

public sealed partial class WorkDecisionHostV1
{
    private static bool ValidBaseStockScrapProof(WorkApprovalDecisionSnapshotV1 snapshot)
    {
        if (snapshot.InventoryBaseUnitStockScrapProof is not { Scrap: { } scrap } proof
            || proof.CompanyId != snapshot.CompanyId || proof.ScrapId != snapshot.Item.ItemId
            || scrap.LabelId == Guid.Empty || scrap.OwnerId == Guid.Empty || scrap.CustodianId == Guid.Empty
            || scrap.LocationId == Guid.Empty || scrap.ProductId == Guid.Empty
            || scrap.UnitId == Guid.Empty || scrap.UnitProfileId == Guid.Empty
            || !StockScrapLabelVersion(scrap.LabelVersion) || !StockScrapLabelVersion(scrap.UnitProfileVersion)
            || scrap.QuantityScale is < 0 or > 28
            || !BaseScrapQuantity(scrap.BookQuantity, scrap.QuantityScale, out var book) || book <= 0
            || !BaseScrapQuantity(scrap.ScrapQuantity, scrap.QuantityScale, out var quantity) || quantity <= 0
            || !BaseScrapQuantity(scrap.RemainingQuantity, scrap.QuantityScale, out var remaining)
            || quantity > book || remaining != book - quantity
            || scrap.OwnerKind is not ("Company" or "Counterparty") || scrap.CustodianKind is not ("Company" or "Counterparty")
            || scrap.Block is not ("Free" or "Blocked") || scrap.RecordedBy != snapshot.Item.PreparedBy
            || string.IsNullOrWhiteSpace(scrap.RecordedBy) || scrap.RecordedBy.Length > 128
            || string.IsNullOrWhiteSpace(scrap.Reason) || scrap.Reason.Length > 1000
            || scrap.ScrappedAtUtc == default || scrap.ScrappedAtUtc.Offset != TimeSpan.Zero
            || scrap.RecordedAtUtc == default || scrap.RecordedAtUtc.Offset != TimeSpan.Zero
            || snapshot.Item.WaitingSinceUtc != scrap.RecordedAtUtc
            || proof.Status is not ("PendingApproval" or "Approved" or "Rejected")
            || snapshot.Pending != (proof.Status == "PendingApproval") || snapshot.SourceVersion != (snapshot.Pending ? "1" : "2")
            || snapshot.Item.ExcludedDeciders is { Count: > 0 } || snapshot.Item.Scope is not null
            || snapshot.Item.References.Count != 3
            || snapshot.Item.References.Count(row => row.Role == "inventory-label" && row.RecordId == scrap.LabelId && row.Link is null) != 1
            || snapshot.Item.References.Count(row => row.Role == "product" && row.RecordId == scrap.ProductId) != 1
            || snapshot.Item.References.Count(row => row.Role == "location" && row.RecordId == scrap.LocationId) != 1
            || snapshot.Item.Rules.Count != 1
            || snapshot.Item.Rules[0] is not { } rule || rule.Actual != scrap.ScrapQuantity
            || rule.Unit != scrap.UnitId.ToString("D")) return false;
        return true;
    }

    private static bool BaseScrapQuantity(string value, int scale, out decimal quantity) =>
        decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out quantity)
        && quantity >= 0 && value == quantity.ToString(scale == 0 ? "0" : "0." + new string('#', scale), CultureInfo.InvariantCulture);

    private async Task<WorkDecisionResultV1> DecideBaseStockScrapAsync(Guid id, WorkDecisionRequestV1 request,
        string key, WorkApprovalDecisionSnapshotV1 snapshot, string actor, CancellationToken token)
    {
        if (stockScraps is null || snapshot.InventoryBaseUnitStockScrapProof is not { } proof) throw new WorkDecisionException(503);
        try
        {
            var answer = await stockScraps.DecideBaseAsync(id,
                new(request.Approve ? InventoryStockScrapDecisionKindV1.Approve : InventoryStockScrapDecisionKindV1.Reject, request.Reason!),
                new(actor, string.Empty, [], correlation.CorrelationId, correlation.CausationId, key, "Web"), token);
            if (answer is not { CommandReceiptProven: true, Scrap: { Decision: { } decision } scrap }
                || scrap.CompanyId != snapshot.CompanyId || scrap.ScrapId != id
                || !snapshot.Pending && !answer.IsReplay || !snapshot.Pending && proof.Status != scrap.Status
                || scrap.Status != (request.Approve ? "Approved" : "Rejected") || decision.Decision != scrap.Status
                || decision.Reason != request.Reason!.Trim() || decision.DecidedAtUtc == default || decision.DecidedAtUtc.Offset != TimeSpan.Zero
                || (request.Approve ? decision.ScrapMovementId is null || decision.ScrapMovementId == Guid.Empty : decision.ScrapMovementId is not null)
                || string.IsNullOrWhiteSpace(answer.OriginalCorrelationId)
                || !answer.IsReplay && answer.OriginalCorrelationId != correlation.CorrelationId
                || new WorkInventoryBaseUnitStockScrapPreviewV1(scrap.LabelId, scrap.LabelVersion, scrap.OwnerKind, scrap.OwnerId,
                    scrap.CustodianKind, scrap.CustodianId, scrap.LocationId, scrap.ProductId, scrap.Block, scrap.UnitId,
                    scrap.UnitProfileId, scrap.UnitProfileVersion, scrap.QuantityScale, scrap.BookQuantity, scrap.ScrapQuantity,
                    scrap.RemainingQuantity, scrap.ScrappedAtUtc, scrap.Reason, proof.Scrap.RecordedBy, scrap.RecordedAtUtc) != proof.Scrap)
                throw new WorkDecisionException(503);
            return new(snapshot.CompanyId, InventoryStockScrap, id, scrap.Status, answer.IsReplay, answer.OriginalCorrelationId);
        }
        catch (InventoryStockScrapException error) { throw new WorkDecisionException(error.Status, error.Code); }
    }
}
