using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryPurchaseInvoiceCostStoreV1
{
    private const string UnorderedBaseShareVersion = "inventory.unordered-base-invoice-share.v1";

    private async Task ApplyUnorderedBaseUnitSharesAsync(WorkInboxEventV1 envelope,
        InventoryPurchaseInvoiceCostProjectionV1 source, CancellationToken token)
    {
        if (source.UnorderedReceipts is not { Count: > 0 } || source.Receipts.Count != 0
            || source.UnorderedReceipts.Any(x => x.Source.AcceptedQuantity is null)
            || source.UnorderedReceipts.Select(x => (x.InvoiceLineId, x.Source.AcceptanceId, x.Source.AcceptanceLineId)).Distinct().Count() != source.UnorderedReceipts.Count
            || auditWriter.HasPendingDrafts || db.ChangeTracker.HasChanges() || db.Database.CurrentTransaction is not null
            || System.Transactions.Transaction.Current is not null || !db.Database.IsRelational()) throw BasePending();
        RequireCompany(source.CompanyId);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(envelope.PayloadJson)));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var committing = false; var deadlock = false;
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
            var results = new List<InventoryUnorderedBaseUnitInvoiceShareV1>();
            var stagedShares = new Dictionary<(Guid AcceptanceId, Guid AcceptanceLineId), (InventoryUnorderedBaseUnitInvoiceShareV1 Last, ExactCostRatio Quantity, ExactCostRatio Value)>();
            var plans = new List<(UnorderedBaseBasis Basis, InventoryUnorderedBaseUnitInvoiceShareV1 Result)>();
            foreach (var share in source.UnorderedReceipts.OrderBy(x => x.Source.AcceptanceId).ThenBy(x => x.Source.AcceptanceLineId).ThenBy(x => x.InvoiceLineNo).ThenBy(x => x.InvoiceLineId))
            {
                var accepted = share.Source.AcceptedQuantity!.Value;
                var basis = await ReadUnorderedBaseUnitBasisAsync(source, share, accepted, true, token);
                // Keep the native acceptance range locked, but count only this immutable physical receipt line.
                // ReadUnorderedBaseUnitBasisAsync binds its original command to AcceptanceLineId and movement line 1.
                var prior = await db.PurchaseInvoiceReceiptCostEffects.AsNoTracking().Where(x => x.AcceptanceId == share.Source.AcceptanceId
                    && x.MovementId == share.Source.MovementId && x.MovementLineNumber == 1)
                    .OrderBy(x => x.SourceEventId).ThenBy(x => x.InvoiceLineId).ToArrayAsync(token);
                RequireCompany(source.CompanyId);
                var batchQuantity = ExactCostRatio.Of(share.Source.MatchedQuantity); var batchValue = share.TlNetValue.Value();
                var quantity = batchQuantity; var value = batchValue;
                if (value.Sign <= 0) throw BasePending();
                foreach (var row in prior)
                {
                    InventoryUnorderedBaseUnitInvoiceShareV1? saved;
                    try { saved = JsonSerializer.Deserialize<InventoryUnorderedBaseUnitInvoiceShareV1>(row.ResultJson, Json); }
                    catch (JsonException) { throw BasePending(); }
                    if (saved is null || saved.ShareVersion != UnorderedBaseShareVersion || saved.CompanyId != source.CompanyId
                        || saved.SourceEventId != row.SourceEventId || saved.InvoiceLineId != row.InvoiceLineId || saved.AcceptedQuantity != accepted
                        || saved.MatchedQuantity != row.MatchedQuantity || row.AcceptedQuantity != accepted || row.MovementId != share.Source.MovementId
                        || saved.PoolRecognized || saved.Recognition is not null || !SameBaseReceipt(saved.Source, share.Source)
                        || saved.PhysicalSourceJson != basis.PhysicalJson || saved.PhysicalSourceSha256 != basis.PhysicalHash
                        || saved.InvoiceValue.Value().Sign <= 0) throw BasePending();
                    var app = await db.PurchaseInvoiceCostApplications.AsNoTracking().SingleOrDefaultAsync(x => x.SourceEventId == row.SourceEventId, token);
                    RequireCompany(source.CompanyId);
                    if (app is null || app.InvoiceId != saved.InvoiceId || app.InvoiceVersion != saved.InvoiceVersion || app.AdmissionId != saved.AdmissionId
                        || app.SourceSha256 != Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(app.SourceJson)))) throw BasePending();
                    InventoryPurchaseInvoiceCostApplicationResultV1? application;
                    try { application = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(app.ResultJson, Json); }
                    catch (JsonException) { throw BasePending(); }
                    var retained = application?.UnorderedBaseUnitInvoiceShares?.SingleOrDefault(x => x.Source.AcceptanceId == row.AcceptanceId && x.Source.AcceptanceLineId == share.Source.AcceptanceLineId
                        && x.Source.MovementId == row.MovementId && x.InvoiceLineId == row.InvoiceLineId);
                    if (retained is null || JsonSerializer.Serialize(retained, Json) != row.ResultJson) throw BasePending();
                    quantity = quantity.Add(ExactCostRatio.Of(row.MatchedQuantity)); value = value.Add(saved.InvoiceValue.Value());
                }
                // Earlier fiscal lines in this same event are not yet in the database. They still
                // consume the same receipt range and contribute value exactly once before recognition.
                if (stagedShares.TryGetValue((share.Source.AcceptanceId, share.Source.AcceptanceLineId), out var staged))
                {
                    if (!SameBaseReceipt(staged.Last.Source, share.Source) || staged.Last.PhysicalSourceJson != basis.PhysicalJson
                        || staged.Last.PhysicalSourceSha256 != basis.PhysicalHash || staged.Last.PoolRecognized || staged.Last.Recognition is not null)
                        throw BasePending();
                    quantity = quantity.Add(staged.Quantity); value = value.Add(staged.Value);
                    batchQuantity = batchQuantity.Add(staged.Quantity); batchValue = batchValue.Add(staged.Value);
                }
                if (quantity.CompareTo(ExactCostRatio.Of(accepted)) > 0) throw Invalid("purchase_invoice_cost_receipt_share_conflict");
                var complete = quantity.CompareTo(ExactCostRatio.Of(accepted)) == 0;
                var recognition = complete ? RecognizeUnorderedBaseUnit(source, share, envelope.EventId, basis, value) : null;
                var result = new InventoryUnorderedBaseUnitInvoiceShareV1(UnorderedBaseShareVersion, source.CompanyId, source.InvoiceId,
                    source.InvoiceVersion, envelope.EventId, source.AdmissionId, share.InvoiceLineId, share.InvoiceLineNo, share.Source,
                    accepted, share.Source.MatchedQuantity, share.TlNetValue, Ratio(quantity), Ratio(value), basis.PhysicalJson,
                    basis.PhysicalHash, complete, recognition);
                results.Add(result); plans.Add((basis, result));
                stagedShares[(share.Source.AcceptanceId, share.Source.AcceptanceLineId)] = (result, batchQuantity, batchValue);
            }
            // All actual source ranges and current pools are validated before any effect is staged.
            foreach (var plan in plans)
            {
                var result = plan.Result;
                if (result.Recognition is { } recognition)
                {
                    plan.Basis.Label.Version = recognition.LabelVersionAfter; plan.Basis.Label.UpdatedAtUtc = clock.GetUtcNow();
                    plan.Basis.Pool.Status = (int)AverageCostStatus.Known; plan.Basis.Pool.UnreadableReason = null;
                    plan.Basis.Pool.QuantityRatioJson = JsonSerializer.Serialize(Ratio(ExactCostRatio.Of(result.AcceptedQuantity)), Json);
                    plan.Basis.Pool.AverageCostPerBaseUnit = recognition.AverageCostPerBaseUnit;
                    plan.Basis.Pool.Version = recognition.PoolVersionAfter; plan.Basis.Pool.UpdatedAtUtc = clock.GetUtcNow();
                }
                db.PurchaseInvoiceReceiptCostEffects.Add(new() { CompanyId = source.CompanyId, SourceEventId = envelope.EventId,
                    AcceptanceId = result.Source.AcceptanceId, InvoiceLineId = result.InvoiceLineId, MovementId = result.Source.MovementId,
                    MovementLineNumber = 1, MatchedQuantity = result.MatchedQuantity, AcceptedQuantity = result.AcceptedQuantity,
                    ResultJson = JsonSerializer.Serialize(result, Json) });
            }
            var applicationResult = new InventoryPurchaseInvoiceCostApplicationResultV1(source.CompanyId, source.InvoiceId, source.InvoiceVersion,
                envelope.EventId, source.AdmissionId, source.InvoiceDate, source.OfficialDocument, hash, [], [], null, Ratio(ExactCostRatio.Of(0m)),
                UnorderedBaseUnitInvoiceShares: results.AsReadOnly());
            var resultJson = JsonSerializer.Serialize(applicationResult, Json);
            db.PurchaseInvoiceCostApplications.Add(new() { CompanyId = source.CompanyId, SourceEventId = envelope.EventId,
                InvoiceId = source.InvoiceId, InvoiceVersion = source.InvoiceVersion, AdmissionId = source.AdmissionId,
                SourceSha256 = hash, SourceJson = envelope.PayloadJson, ResultJson = resultJson, OccurredAtUtc = envelope.OccurredAtUtc,
                RecordedAtUtc = clock.GetUtcNow(), CorrelationId = envelope.CorrelationId });
            RequireCompany(source.CompanyId); await db.SaveChangesAsync(token); RequireCompany(source.CompanyId);
            var actor = "inbox." + InventoryPurchaseInvoiceCostInboxV1.ConsumerName;
            audit.Enqueue(new AuditEventDraft(source.CompanyId, InventoryPurchaseInvoiceCostInboxV1.ConsumerName,
                InventoryPurchaseInvoiceCostDifferenceV1.AggregateType, source.InvoiceId.ToString("D"), "InitialBaseUnitInvoiceShare", null,
                source.InvoiceVersion, AuditActorTypes.System, actor, actor, [], "{}", resultJson,
                "Gerçek faturalanan temel birim payı; kalan kabul miktarının maliyeti bekler.", null, AuditAiInvolvement.None, null,
                SourceChannels.System, null, null, envelope.CorrelationId, envelope.EventId.ToString("D"), envelope.EventId.ToString("D")));
            await auditWriter.WritePendingAsync(transaction.GetDbTransaction(), token); RequireCompany(source.CompanyId);
            if (auditWriter.HasPendingDrafts) throw BasePending();
            committing = true; await transaction.CommitAsync(token);
        }
        catch (SqlException error) when (error.Number == 1205) { deadlock = true; throw BasePending(); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 1205 }) { deadlock = true; throw BasePending(); }
        finally
        {
            try
            {
                if (!committing && !(deadlock && transaction.GetDbTransaction() is SqlTransaction { Connection: null }))
                    await transaction.RollbackAsync(CancellationToken.None);
            }
            finally { db.ChangeTracker.Clear(); auditWriter.DiscardPending(); }
        }
    }

    private static bool SameBaseReceipt(InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1 first,
        InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1 next) => first.AcceptanceId == next.AcceptanceId
        && first.AcceptanceLineId == next.AcceptanceLineId && first.AcceptanceVersion == next.AcceptanceVersion
        && first.ReceiptId == next.ReceiptId && first.MovementId == next.MovementId && first.LabelId == next.LabelId
        && first.LabelVersion == next.LabelVersion && first.ProductId == next.ProductId && first.ProductVersion == next.ProductVersion
        && first.UnitId == next.UnitId && first.UnitProfileId == next.UnitProfileId && first.UnitProfileVersion == next.UnitProfileVersion
        && first.QuantityScale == next.QuantityScale && first.AcceptedQuantity == next.AcceptedQuantity;
}
