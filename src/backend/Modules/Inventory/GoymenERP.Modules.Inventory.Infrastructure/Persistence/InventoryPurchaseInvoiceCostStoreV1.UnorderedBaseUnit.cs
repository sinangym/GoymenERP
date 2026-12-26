using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryPurchaseInvoiceCostStoreV1
{
    private const string UnorderedBaseRecognitionVersion = "inventory.unordered-base-first-cost.v1";

    // Closed native query/save wrapper policy: only SQL Server deadlock 1205 is a retryable pending source.
    internal static bool IsUnorderedBaseUnitDeadlock(Exception error) => error is SqlException { Number: 1205 }
        || error is DbUpdateException { InnerException: SqlException { Number: 1205 } }
        || error is InvalidOperationException { InnerException: SqlException { Number: 1205 } }
        || error is InvalidOperationException
            { InnerException: DbUpdateException { InnerException: SqlException { Number: 1205 } } };

    private async Task ApplyWholeUnorderedBaseUnitAsync(WorkInboxEventV1 envelope,
        InventoryPurchaseInvoiceCostProjectionV1 source, CancellationToken token)
    {
        if (source.UnorderedReceipts is not { Count: 1 } || source.Receipts.Count != 0
            || auditWriter.HasPendingDrafts || db.ChangeTracker.HasChanges() || db.Database.CurrentTransaction is not null
            || System.Transactions.Transaction.Current is not null || !db.Database.IsRelational()) throw BasePending();
        RequireCompany(source.CompanyId);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(envelope.PayloadJson)));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var committing = false; var knownDeadlock = false;
        try
        {
            var previous = await db.PurchaseInvoiceCostApplications.AsNoTracking().SingleOrDefaultAsync(x => x.SourceEventId == envelope.EventId, token);
            RequireCompany(source.CompanyId);
            if (previous is not null)
            {
                if (previous.SourceSha256 != hash || previous.InvoiceId != source.InvoiceId || previous.AdmissionId != source.AdmissionId)
                    throw Invalid("purchase_invoice_cost_source_conflict");
                committing = true; await transaction.CommitAsync(token); return;
            }
            if (await db.PurchaseInvoiceCostApplications.AnyAsync(x => x.InvoiceId == source.InvoiceId || x.AdmissionId == source.AdmissionId, token))
                throw Invalid("purchase_invoice_cost_duplicate_invoice");
            RequireCompany(source.CompanyId);
            var share = source.UnorderedReceipts[0];
            var plan = await PrepareWholeUnorderedBaseUnitAsync(source, share, envelope.EventId, token);
            RequireCompany(source.CompanyId);
            var result = plan.Recognition;
            // Only the current pointer changes. Frozen physical rows, quantities and historical movement stamps remain intact.
            plan.Label.Version = result.LabelVersionAfter; plan.Label.UpdatedAtUtc = clock.GetUtcNow();
            plan.Pool.Status = (int)AverageCostStatus.Known; plan.Pool.UnreadableReason = null;
            plan.Pool.QuantityRatioJson = JsonSerializer.Serialize(Ratio(ExactCostRatio.Of(result.Quantity)), Json);
            plan.Pool.AverageCostPerBaseUnit = result.AverageCostPerBaseUnit;
            plan.Pool.Version = result.PoolVersionAfter; plan.Pool.UpdatedAtUtc = clock.GetUtcNow();
            var application = new InventoryPurchaseInvoiceCostApplicationResultV1(source.CompanyId, source.InvoiceId, source.InvoiceVersion,
                envelope.EventId, source.AdmissionId, source.InvoiceDate, source.OfficialDocument, hash, [], [], null,
                Ratio(ExactCostRatio.Of(0m)), UnorderedBaseUnitRecognitions: [result]);
            var resultJson = JsonSerializer.Serialize(application, Json);
            db.PurchaseInvoiceReceiptCostEffects.Add(new() { CompanyId = source.CompanyId, SourceEventId = envelope.EventId,
                AcceptanceId = result.AcceptanceId, InvoiceLineId = result.InvoiceLineId, MovementId = result.MovementId,
                MovementLineNumber = 1, MatchedQuantity = result.Quantity, AcceptedQuantity = result.Quantity,
                ResultJson = JsonSerializer.Serialize(result, Json) });
            db.PurchaseInvoiceCostApplications.Add(new() { CompanyId = source.CompanyId, SourceEventId = envelope.EventId,
                InvoiceId = source.InvoiceId, InvoiceVersion = source.InvoiceVersion, AdmissionId = source.AdmissionId,
                SourceSha256 = hash, SourceJson = envelope.PayloadJson, ResultJson = resultJson, OccurredAtUtc = envelope.OccurredAtUtc,
                RecordedAtUtc = clock.GetUtcNow(), CorrelationId = envelope.CorrelationId });
            RequireCompany(source.CompanyId); await db.SaveChangesAsync(token); RequireCompany(source.CompanyId);
            await ReviseMaterialClassAsync(envelope, source.FinalizedBy, token); RequireCompany(source.CompanyId);
            var actor = "inbox." + InventoryPurchaseInvoiceCostInboxV1.ConsumerName;
            audit.Enqueue(new AuditEventDraft(source.CompanyId, InventoryPurchaseInvoiceCostInboxV1.ConsumerName,
                InventoryPurchaseInvoiceCostDifferenceV1.AggregateType, source.InvoiceId.ToString("D"), "InitialBaseUnitCost", null,
                source.InvoiceVersion, AuditActorTypes.System, actor, actor, [], "{}", resultJson,
                "Hiç hareket görmemiş tam siparişsiz kabulün kanıtlı temel birim ilk maliyeti.", null, AuditAiInvolvement.None, null,
                SourceChannels.System, null, null, envelope.CorrelationId, envelope.EventId.ToString("D"), envelope.EventId.ToString("D")));
            await auditWriter.WritePendingAsync(transaction.GetDbTransaction(), token); RequireCompany(source.CompanyId);
            if (auditWriter.HasPendingDrafts) throw BasePending();
            committing = true; await transaction.CommitAsync(token);
        }
        catch (Exception error) when (IsUnorderedBaseUnitDeadlock(error)) { knownDeadlock = true; throw BasePending(); }
        finally
        {
            try
            {
                if (!committing && !(knownDeadlock && transaction.GetDbTransaction() is SqlTransaction { Connection: null }))
                    await transaction.RollbackAsync(CancellationToken.None);
            }
            finally { db.ChangeTracker.Clear(); auditWriter.DiscardPending(); }
        }
    }

    private async Task<UnorderedBasePlan> PrepareWholeUnorderedBaseUnitAsync(InventoryPurchaseInvoiceCostProjectionV1 invoice,
        InventoryPurchaseInvoiceUnorderedReceiptCostV1 share, Guid sourceEventId, CancellationToken token)
    {
        var basis = await ReadUnorderedBaseUnitBasisAsync(invoice, share, share.Source.MatchedQuantity, false, token);
        return new(basis.Label, basis.Pool, RecognizeUnorderedBaseUnit(invoice, share, sourceEventId, basis, share.TlNetValue.Value()));
    }

    private async Task<UnorderedBaseBasis> ReadUnorderedBaseUnitBasisAsync(InventoryPurchaseInvoiceCostProjectionV1 invoice,
        InventoryPurchaseInvoiceUnorderedReceiptCostV1 share, decimal acceptedQuantity, bool permitPriorShares, CancellationToken token)
    {
        var source = share.Source;
        var commands = await db.Commands.AsNoTracking().Where(x => x.CommandName == InventoryUnorderedGoodsReceiptContractV2.CommandName
            && x.TargetId == source.ReceiptId).Take(2).ToArrayAsync(token);
        RequireCompany(invoice.CompanyId);
        if (commands.Length != 1) throw BasePending();
        InventoryUnorderedGoodsReceiptSourceV2 saved;
        try { saved = InventoryGoodsReceiptParticipant.RestoreUnorderedProof(commands[0], invoice.CompanyId); }
        catch (Exception error) when (error is InventoryGoodsReceiptException or ArgumentException) { throw BasePending(); }
        var request = saved.OriginalRequest; var original = request.Source; var result = saved.OriginalResult;
        if (request.BaseQuantity is not { } quantity || request.QuantityKg is not null || request.PieceCount is not null
            || quantity != acceptedQuantity || original.AcceptanceId != source.AcceptanceId
            || original.AcceptanceLineId != source.AcceptanceLineId || original.ExpectedAcceptanceVersion != Text(source.AcceptanceVersion)
            || original.ProductId != source.ProductId || original.ExpectedProductVersion != source.ProductVersion
            || original.UnitId != source.UnitId || original.UnitProfileId != source.UnitProfileId || original.UnitProfileVersion != source.UnitProfileVersion
            || request.MovementId != source.MovementId || request.LabelId != source.LabelId || result.LabelVersion != source.LabelVersion
            || request.OwnerKind != StockPartyKind.Company || request.OwnerId != invoice.CompanyId
            || request.CustodianKind != StockPartyKind.Company || request.CustodianId != invoice.CompanyId) throw BasePending();
        if (!permitPriorShares && await db.PurchaseInvoiceReceiptCostEffects.AnyAsync(x => x.AcceptanceId == source.AcceptanceId || x.MovementId == source.MovementId, token)) throw BasePending();
        RequireCompany(invoice.CompanyId);
        var label = await db.Labels.SingleOrDefaultAsync(x => x.Id == source.LabelId, token); RequireCompany(invoice.CompanyId);
        if (label is null || label.CompanyId != invoice.CompanyId || Text(label.Version) != source.LabelVersion
            || label.ProductId != source.ProductId || label.ProductVersion != source.ProductVersion || label.LotId != request.LotId
            || label.Code != request.LabelCode || label.HeatNumber != request.HeatNumber || label.CoilNumber != request.CoilNumber
            || label.StockQuantityKind != 2 || label.StockUnitId != source.UnitId || label.StockUnitProfileId != source.UnitProfileId
            || label.StockUnitProfileVersion != source.UnitProfileVersion || label.StockQuantityScale != source.QuantityScale) throw BasePending();
        var lot = await db.Lots.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.LotId, token); RequireCompany(invoice.CompanyId);
        if (lot is null || lot.ProductId != source.ProductId || lot.HeatNumber != request.HeatNumber || lot.CoilNumber != request.CoilNumber) throw BasePending();
        var labelLines = await db.PhysicalMovementLines.AsNoTracking().Where(x => x.LabelId == source.LabelId).Take(2).ToArrayAsync(token);
        RequireCompany(invoice.CompanyId);
        var poolLines = await db.PhysicalMovementLines.AsNoTracking().Where(x => x.LocationId == request.LocationId && x.ProductId == source.ProductId)
            .Take(2).ToArrayAsync(token); RequireCompany(invoice.CompanyId);
        if (labelLines.Length != 1 || poolLines.Length != 1 || poolLines[0] is not BaseUnitMovementLineRow line
            || labelLines[0].MovementId != source.MovementId || line.MovementId != source.MovementId || line.LineNumber != 1
            || line.LabelId != source.LabelId || line.Direction != (int)StockDirection.In || line.BaseQuantity != quantity
            || line.UnitId != source.UnitId || line.UnitProfileId != source.UnitProfileId || line.UnitProfileVersion != source.UnitProfileVersion
            || line.QuantityScale != source.QuantityScale || line.OwnerKind != (int)StockPartyKind.Company || line.OwnerId != invoice.CompanyId
            || line.CustodianKind != (int)StockPartyKind.Company || line.CustodianId != invoice.CompanyId || line.Block != (int)InventoryGoodsReceiptContractV1.OpeningBlock(request.InitialBlock, request.TraceHold)) throw BasePending();
        var movement = await db.Movements.AsNoTracking().SingleOrDefaultAsync(x => x.Id == source.MovementId, token); RequireCompany(invoice.CompanyId);
        if (movement is null || movement.Kind != (int)StockMovementKind.Receipt || movement.SourceKind != InventoryUnorderedGoodsReceiptContractV2.SourceKind
            || movement.SourceId != source.ReceiptId || movement.SourceLineId is not null || movement.OccurredAtUtc != original.OccurredAtUtc
            || movement.CostStatus != (int)CostStatus.NotCalculated) throw BasePending();
        var balances = await db.PhysicalBalances.AsNoTracking().Where(x => x.LocationId == request.LocationId && x.ProductId == source.ProductId)
            .Take(2).ToArrayAsync(token); RequireCompany(invoice.CompanyId);
        if (balances.Length != 1 || balances[0] is not BaseUnitBalanceRow balance || balance.LabelId != source.LabelId
            || balance.BaseQuantity != quantity || balance.UnitId != source.UnitId || balance.UnitProfileId != source.UnitProfileId
            || balance.UnitProfileVersion != source.UnitProfileVersion || balance.QuantityScale != source.QuantityScale
            || balance.OwnerKind != line.OwnerKind || balance.OwnerId != line.OwnerId || balance.CustodianKind != line.CustodianKind
            || balance.CustodianId != line.CustodianId || balance.Block != line.Block) throw BasePending();
        var stamp = await db.MovementCostStamps.AsNoTracking().SingleOrDefaultAsync(x => x.MovementId == source.MovementId && x.LineNumber == 1 && x.CurrencyId == Tl, token);
        RequireCompany(invoice.CompanyId);
        if (stamp is null || stamp.QuantityKind != 2 || stamp.Status != (int)InventoryMovementCostStampStatusV1.Unavailable
            || stamp.StampVersion < 1 || stamp.BaseUnitCost is not null || stamp.BaseAmount is not null || stamp.BaseLedgerVersion is not null
            || stamp.UnitCostPerKg is not null || stamp.UnitCostRatioJson is not null || stamp.Amount is not null) throw BasePending();
        var pool = await db.ExactCostPools.SingleOrDefaultAsync(x => x.LocationId == request.LocationId && x.ProductId == source.ProductId && x.CurrencyId == Tl
            && x.CostClass == InventoryCostClasses.NotChosen, token);
        RequireCompany(invoice.CompanyId);
        if (pool is null || pool.Version != 1 || pool.QuantityKind != 2 || pool.UnitId != source.UnitId
            || pool.UnitProfileId != source.UnitProfileId || pool.UnitProfileVersion != source.UnitProfileVersion || pool.QuantityScale != source.QuantityScale
            || pool.Status != (int)AverageCostStatus.Unreadable || pool.AverageCostPerKg is not null || pool.AverageCostPerBaseUnit is not null
            || pool.QuantityRatioJson is not null) throw BasePending();
        // Same native first-recognition currency/profile prerequisite as the existing kg owner; no new FX/policy default.
        if (firstCostPrerequisites is null) throw BasePending();
        var prerequisites = await firstCostPrerequisites.ReadAsync(invoice.CompanyId, invoice.InvoiceDate, [request.LocationId], token);
        RequireCompany(invoice.CompanyId);
        var profile = prerequisites?.Profile;
        if (profile is null || profile.CompanyId != invoice.CompanyId || profile.CurrencyId != Tl || profile.Operation != "accounting.journal-amount.v1"
            || profile.Profile is not { Version: > 0 } identity || identity.ProfileId == Guid.Empty || profile.Scale is < 0 or > 28
            || !profile.IsActive || profile.EffectiveFrom > invoice.InvoiceDate || profile.EffectiveThrough is { } end && end < invoice.InvoiceDate
            || prerequisites!.LocationCodes.Count != 1 || !prerequisites.LocationCodes.TryGetValue(request.LocationId, out var locationCode)
            || string.IsNullOrWhiteSpace(locationCode)) throw BasePending();
        var binding = new AverageCostBaseUnitBindingV1(invoice.CompanyId, source.UnitId, source.UnitProfileId, source.UnitProfileVersion, source.QuantityScale, profile.CurrencyId);
        var physicalJson = commands[0].ResultJson;
        var physicalHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(physicalJson)));
        return new(label, pool, quantity, binding, physicalJson, physicalHash);
    }

    private static InventoryUnorderedBaseUnitCostRecognitionV1 RecognizeUnorderedBaseUnit(InventoryPurchaseInvoiceCostProjectionV1 invoice,
        InventoryPurchaseInvoiceUnorderedReceiptCostV1 share, Guid sourceEventId, UnorderedBaseBasis basis, ExactCostRatio totalValue)
    {
        var source = share.Source; var binding = basis.Binding; var quantity = basis.Quantity;
        var after = ExactAverageCostPool.InBaseUnit(binding, ExactCostRatio.Of(0m), 0m)
            .AddInBaseUnit(binding, ExactCostRatio.Of(quantity), totalValue);
        if (after.AverageCostPerBaseUnit <= 0m || after.AverageCostPerBaseUnit >= 100000000000000m) throw BasePending();
        return new(UnorderedBaseRecognitionVersion, invoice.CompanyId, invoice.InvoiceId, invoice.InvoiceVersion,
            sourceEventId, invoice.AdmissionId, share.InvoiceLineId, share.InvoiceLineNo, source.AcceptanceId, source.AcceptanceLineId,
            source.ReceiptId, source.MovementId, source.LabelId, source.ProductId, basis.Pool.LocationId, source.UnitId, source.UnitProfileId,
            source.UnitProfileVersion, source.QuantityScale, quantity, binding.BaseCurrencyId, Ratio(totalValue),
            after.AverageCostPerBaseUnit, Ratio(after.Value), Ratio(totalValue.Subtract(after.Value)), basis.Pool.Version,
            checked(basis.Pool.Version + 1), basis.Label.Version, checked(basis.Label.Version + 1), basis.PhysicalJson, basis.PhysicalHash);
    }
    private sealed record UnorderedBaseBasis(LabelRow Label, ExactCostPoolRow Pool, decimal Quantity,
        AverageCostBaseUnitBindingV1 Binding, string PhysicalJson, string PhysicalHash);
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static InvalidOperationException BasePending() => Unavailable("purchase_invoice_unordered_cost_pending");
    private sealed record UnorderedBasePlan(LabelRow Label, ExactCostPoolRow Pool, InventoryUnorderedBaseUnitCostRecognitionV1 Recognition);
}
