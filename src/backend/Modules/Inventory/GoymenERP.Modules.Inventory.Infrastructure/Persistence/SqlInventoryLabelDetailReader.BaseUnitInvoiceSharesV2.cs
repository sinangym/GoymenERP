using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

internal sealed partial class SqlInventoryLabelDetailReader
{
    private static readonly JsonSerializerOptions InvoiceShareJson = new(JsonSerializerDefaults.Web);
    public async Task<IReadOnlyList<InventoryLabelBaseUnitInvoiceShareV2>?> ReadBaseUnitInvoiceSharesAsync(
        InventoryLabelPhysicalRecordV2 record, CancellationToken token)
    {
        var label = record.Label;
        if (label.BaseUnitBinding is null) return null;
        var effects = await db.PurchaseInvoiceReceiptCostEffects.AsNoTracking()
            .Where(x => x.CompanyId == label.CompanyId && db.PhysicalMovementLines.Any(line => line.CompanyId == label.CompanyId
                && line.LabelId == label.Id && line.MovementId == x.MovementId && line.LineNumber == x.MovementLineNumber))
            .OrderBy(x => x.SourceEventId).ThenBy(x => x.InvoiceLineId).Take(101).ToArrayAsync(token);
        if (effects.Length > 100) throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
        var answer = new List<InventoryLabelBaseUnitInvoiceShareV2>();
        foreach (var effect in effects)
        {
            var app = await db.PurchaseInvoiceCostApplications.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == label.CompanyId
                && x.SourceEventId == effect.SourceEventId, token);
            if (app is null || app.SourceSha256 != HashInvoiceShare(app.SourceJson)) throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
            try
            {
                var application = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(app.ResultJson, InvoiceShareJson);
                if (application is null || application.CompanyId != label.CompanyId || application.SourceEventId != effect.SourceEventId
                    || application.InvoiceId != app.InvoiceId || application.InvoiceVersion != app.InvoiceVersion || application.AdmissionId != app.AdmissionId
                    || application.SourceSha256 != app.SourceSha256) throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
                var matches = application.UnorderedBaseUnitInvoiceShares?.Where(x => x is not null && x.Source is not null && x.InvoiceLineId == effect.InvoiceLineId
                    && x.Source.AcceptanceId == effect.AcceptanceId && x.Source.MovementId == effect.MovementId
                    && effect.MovementLineNumber == 1).ToArray();
                // The previously supported whole-receipt recognition has no partial-share evidence. It remains on the native pool path.
                if (matches is null && application.UnorderedBaseUnitRecognitions?.Any(x => x is not null && x.CompanyId == label.CompanyId
                    && x.LabelId == label.Id && x.SourceEventId == effect.SourceEventId && x.InvoiceLineId == effect.InvoiceLineId
                    && x.AcceptanceId == effect.AcceptanceId && x.MovementId == effect.MovementId
                    && JsonSerializer.Serialize(x, InvoiceShareJson) == effect.ResultJson) == true) continue;
                if (matches is not { Length: 1 }) throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
                var share = matches[0];
                if (share.CompanyId != app.CompanyId || share.InvoiceId != app.InvoiceId || share.InvoiceVersion != app.InvoiceVersion
                    || share.AdmissionId != app.AdmissionId || share.SourceEventId != effect.SourceEventId || share.InvoiceLineId != effect.InvoiceLineId
                    || share.Source.MovementId != effect.MovementId || effect.MovementLineNumber != 1 || share.MatchedQuantity != effect.MatchedQuantity
                    || share.AcceptedQuantity != effect.AcceptedQuantity || JsonSerializer.Serialize(share, InvoiceShareJson) != effect.ResultJson)
                    throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
                var commands = await db.Commands.AsNoTracking().Where(x => x.CompanyId == label.CompanyId && x.TargetId == share.Source.ReceiptId
                    && x.CommandName == InventoryUnorderedGoodsReceiptContractV2.CommandName).Take(2).ToArrayAsync(token);
                if (commands.Length != 1 || commands[0].ResultJson != share.PhysicalSourceJson || share.PhysicalSourceSha256 != HashInvoiceShare(share.PhysicalSourceJson))
                    throw Error(503, InventoryLabelDetailCodesV1.Unavailable);
                var physical = InventoryGoodsReceiptParticipant.RestoreUnorderedProof(commands[0], label.CompanyId);
                answer.Add(BaseInvoiceShareView(record, share, physical) ?? throw Error(503, InventoryLabelDetailCodesV1.Unavailable));
            }
            catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or OverflowException or InventoryGoodsReceiptException)
            { throw Error(503, InventoryLabelDetailCodesV1.Unavailable); }
        }
        return answer.AsReadOnly();
    }
    internal static InventoryLabelBaseUnitInvoiceShareV2? BaseInvoiceShareView(InventoryLabelPhysicalRecordV2 record,
        InventoryUnorderedBaseUnitInvoiceShareV1 share, InventoryUnorderedGoodsReceiptSourceV2 physical)
    {
        var label = record.Label; var binding = label.BaseUnitBinding; var source = share.Source;
        var request = physical.OriginalRequest; var frozen = request.Source; var result = physical.OriginalResult;
        if (binding is null || source is null || share.InvoiceValue is null || share.ShareVersion != "inventory.unordered-base-invoice-share.v1" || share.CompanyId != label.CompanyId
            || share.InvoiceId == Guid.Empty || share.SourceEventId == Guid.Empty || share.InvoiceLineId == Guid.Empty || share.InvoiceLineNo < 1 || share.InvoiceVersion < 1
            || source.LabelId != label.Id || source.ProductId != label.ProductId || source.ProductVersion != label.ProductVersion
            || source.UnitId != binding.UnitId || source.UnitProfileId != binding.ProfileId || source.UnitProfileVersion != binding.ProfileVersion || source.QuantityScale != binding.Scale
            || source.MatchedQuantity != share.MatchedQuantity || source.AcceptedQuantity != share.AcceptedQuantity || share.MatchedQuantity <= 0 || share.AcceptedQuantity < share.MatchedQuantity
            || decimal.Round(share.AcceptedQuantity, binding.Scale) != share.AcceptedQuantity || decimal.Round(share.MatchedQuantity, binding.Scale) != share.MatchedQuantity
            || request.BaseQuantity != share.AcceptedQuantity || request.QuantityKg is not null || request.PieceCount is not null
            || request.LabelId != label.Id || request.LotId != label.LotId || request.ReceiptId != source.ReceiptId || request.MovementId != source.MovementId
            || frozen.CompanyId != label.CompanyId || frozen.AcceptanceId != source.AcceptanceId || frozen.AcceptanceLineId != source.AcceptanceLineId
            || frozen.ExpectedAcceptanceVersion != source.AcceptanceVersion.ToString(CultureInfo.InvariantCulture)
            || frozen.ProductId != label.ProductId || frozen.ExpectedProductVersion != label.ProductVersion || frozen.UnitId != binding.UnitId
            || frozen.UnitProfileId != binding.ProfileId || frozen.UnitProfileVersion != binding.ProfileVersion || result.LabelVersion != source.LabelVersion
            || request.OwnerKind != StockPartyKind.Company || request.OwnerId != label.CompanyId || request.CustodianKind != StockPartyKind.Company || request.CustodianId != label.CompanyId
            || !ExactCostRatio.TryParse(share.InvoiceValue.Numerator, share.InvoiceValue.Denominator, out var amount) || amount!.Sign <= 0) return null;
        return new(share.InvoiceId, share.InvoiceLineId, share.InvoiceLineNo, share.SourceEventId, source.ReceiptId, request.LocationId,
            binding.UnitId, binding.ProfileId, binding.ProfileVersion.ToString(CultureInfo.InvariantCulture), binding.Scale,
            share.AcceptedQuantity.ToString("0.############################", CultureInfo.InvariantCulture),
            share.MatchedQuantity.ToString("0.############################", CultureInfo.InvariantCulture), SettingsCurrencyIdentitiesV1.TurkishLira,
            share.InvoiceValue, amount.TryToDecimal(out var exact) ? exact.ToString("0.############################", CultureInfo.InvariantCulture) : null);
    }
    private static string HashInvoiceShare(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
