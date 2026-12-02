using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>Purchasing's append-only claim of one entire occurrence line. Inventory remains the stock owner.
/// All methods use the host's borrowed Serializable transaction; this store never commits it.</summary>
public sealed class PurchaseUnorderedPhysicalReceiptStoreV1(PurchasingDbContext db, ICompanyContext company,
    IAuditEventCollector audit, IAuditTransactionWriterV1 auditWriter, TimeProvider clock)
{
    public async Task<PurchaseUnorderedAcceptanceRecordV1?> ReadOccurrenceAsync(Guid companyId, Guid acceptanceId,
        Guid acceptanceLineId, CancellationToken token)
    {
        RequireTransaction(companyId);
        var row = await (from fact in db.UnorderedAcceptances.AsNoTracking()
            join attempt in db.UnorderedAcceptanceAttempts.AsNoTracking()
                on new { fact.CompanyId, fact.AcceptanceId, fact.AcceptanceLineId }
                equals new { attempt.CompanyId, attempt.AcceptanceId, attempt.AcceptanceLineId }
            where fact.CompanyId == companyId && fact.AcceptanceId == acceptanceId && fact.AcceptanceLineId == acceptanceLineId
            select new { Fact = fact, Attempt = attempt }).SingleOrDefaultAsync(token);
        RequireTransaction(companyId);
        if (row is null) return null;
        var record = PurchaseUnorderedAcceptanceStoreV1.Restore(row.Fact);
        if (row.Attempt.RecordJson != row.Fact.RecordJson || row.Attempt.ActorId != record.RecordedBy
            || row.Attempt.RequestHash != PurchaseUnorderedAcceptanceOwnerContractV1.RequestHash(record)) throw Failure(503);
        return record;
    }

    public async Task<PurchaseUnorderedPhysicalReceiptRecordV1?> ReadExistingAsync(Guid companyId, Guid acceptanceId,
        Guid acceptanceLineId, CancellationToken token)
    {
        RequireTransaction(companyId);
        var row = await (from fact in db.UnorderedPhysicalReceipts.AsNoTracking()
            join attempt in db.UnorderedPhysicalReceiptAttempts.AsNoTracking()
                on new { fact.CompanyId, fact.AcceptanceId, fact.AcceptanceLineId }
                equals new { attempt.CompanyId, attempt.AcceptanceId, attempt.AcceptanceLineId }
            where fact.CompanyId == companyId && fact.AcceptanceId == acceptanceId && fact.AcceptanceLineId == acceptanceLineId
            select new { Fact = fact, Attempt = attempt }).SingleOrDefaultAsync(token);
        RequireTransaction(companyId);
        if (row is null) return null;
        var record = Restore(row.Fact);
        if (record.RecordedBy != row.Attempt.ActorId || record.Stock.OriginalCorrelationId != row.Attempt.CorrelationId
            || row.Attempt.RequestHash != PurchaseUnorderedPhysicalReceiptContractV1.Hash(acceptanceId, acceptanceLineId, record.Physical)) throw Failure(503);
        return record;
    }

    public async Task<PurchaseUnorderedPhysicalReceiptWriteV1?> ReadReplayAsync(Guid companyId, Guid acceptanceId,
        Guid acceptanceLineId, RecordPurchaseUnorderedPhysicalReceiptV1 request, PurchasingWriteEnvelope envelope, CancellationToken token)
    {
        RequireTransaction(companyId);
        var key = PurchaseUnorderedPhysicalReceiptContractV1.Sha(envelope.IdempotencyKey);
        var row = await (from attempt in db.UnorderedPhysicalReceiptAttempts.AsNoTracking()
            join fact in db.UnorderedPhysicalReceipts.AsNoTracking()
                on new { attempt.CompanyId, attempt.AcceptanceId, attempt.AcceptanceLineId }
                equals new { fact.CompanyId, fact.AcceptanceId, fact.AcceptanceLineId }
            where attempt.CompanyId == companyId && attempt.KeyHash == key
            select new { Attempt = attempt, Fact = fact }).SingleOrDefaultAsync(token);
        RequireTransaction(companyId);
        if (row is null) return null;
        if (row.Attempt.ActorId != envelope.ActorId || row.Attempt.AcceptanceId != acceptanceId || row.Attempt.AcceptanceLineId != acceptanceLineId
            || row.Attempt.RequestHash != PurchaseUnorderedPhysicalReceiptContractV1.Hash(acceptanceId, acceptanceLineId, request)) throw Failure(409);
        var record = Restore(row.Fact);
        if (record.RecordedBy != envelope.ActorId || record.Stock.OriginalCorrelationId != row.Attempt.CorrelationId
            || JsonSerializer.Serialize(record.Physical, PurchasingJson.Options) != JsonSerializer.Serialize(request, PurchasingJson.Options)) throw Failure(503);
        return new(record, true, row.Attempt.CorrelationId);
    }

    public async Task<PurchaseUnorderedPhysicalReceiptWriteV1> StageAsync(PurchaseUnorderedAcceptanceRecordV1 occurrence,
        RecordPurchaseUnorderedPhysicalReceiptV1 request, PurchaseUnorderedPhysicalStockResultV1 stock,
        PurchasingWriteEnvelope envelope, Func<CancellationToken, Task> fence, CancellationToken token)
    {
        var source = occurrence.Source;
        RequireTransaction(source.CompanyId);
        if (envelope.PermissionCode != PurchasingPermissionManifestV1.GoodsReceiptsRecord || !Text(envelope.ActorId)
            || !Text(envelope.IdempotencyKey) || !Text(envelope.CorrelationId) || !PurchaseUnorderedPhysicalReceiptContractV1.Valid(request)) throw Failure(400);
        await fence(token);
        var fresh = await ReadOccurrenceAsync(source.CompanyId, source.AcceptanceId, source.AcceptanceLineId, token);
        await fence(token);
        if (fresh is null || JsonSerializer.Serialize(fresh, PurchasingJson.Options) != JsonSerializer.Serialize(occurrence, PurchasingJson.Options)) throw Failure(409);
        if (await db.UnorderedPhysicalReceipts.AsNoTracking().AnyAsync(x => x.CompanyId == source.CompanyId
            && (x.AcceptanceId == source.AcceptanceId && x.AcceptanceLineId == source.AcceptanceLineId || x.ReceiptId == request.ReceiptId), token)) throw Failure(409);
        await fence(token);
        var record = new PurchaseUnorderedPhysicalReceiptRecordV1(occurrence, request, stock, envelope.ActorId, clock.GetUtcNow());
        Validate(record);
        if (stock.OriginalCorrelationId != envelope.CorrelationId) throw Failure(503);
        var json = JsonSerializer.Serialize(record, PurchasingJson.Options);
        db.UnorderedPhysicalReceipts.Add(new() { CompanyId = source.CompanyId, AcceptanceId = source.AcceptanceId,
            AcceptanceLineId = source.AcceptanceLineId, ReceiptId = request.ReceiptId, RecordJson = json,
            RecordHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(json) });
        db.UnorderedPhysicalReceiptAttempts.Add(new() { CompanyId = source.CompanyId,
            KeyHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(envelope.IdempotencyKey),
            RequestHash = PurchaseUnorderedPhysicalReceiptContractV1.Hash(source.AcceptanceId, source.AcceptanceLineId, request),
            AcceptanceId = source.AcceptanceId, AcceptanceLineId = source.AcceptanceLineId, ActorId = envelope.ActorId,
            CorrelationId = envelope.CorrelationId });
        await db.SaveChangesAsync(token);
        await fence(token);
        audit.Enqueue(new AuditEventDraft(source.CompanyId, PurchaseUnorderedPhysicalReceiptContractV1.Command,
            "Purchasing.UnorderedPhysicalReceipt", request.ReceiptId.ToString("D"), "RecordPhysicalReceipt", 0, 1,
            AuditActorTypes.User, envelope.ActorId, envelope.PermissionCode, envelope.RoleCodes, "{}", json,
            "Siparişsiz kabulün fiziksel stok girişi kaydedildi; maliyet değerlemesi ayrı bekler.", null, AuditAiInvolvement.None,
            null, envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent, envelope.CorrelationId, envelope.CausationId, envelope.IdempotencyKey));
        await auditWriter.WritePendingAsync(db.Database.CurrentTransaction!.GetDbTransaction(), token);
        await fence(token);
        if (auditWriter.HasPendingDrafts) throw Failure(503);
        return new(record, false, envelope.CorrelationId);
    }

    internal static PurchaseUnorderedPhysicalReceiptRecordV1 Restore(PurchaseUnorderedPhysicalReceiptRow row)
    {
        if (row.RecordHash != PurchaseUnorderedPhysicalReceiptContractV1.Sha(row.RecordJson)) throw Failure(503);
        var record = JsonSerializer.Deserialize<PurchaseUnorderedPhysicalReceiptRecordV1>(row.RecordJson, PurchaseUnorderedAcceptanceStoreV1.Json)
            ?? throw Failure(503);
        Validate(record);
        if (record.Occurrence.Source.CompanyId != row.CompanyId || record.Occurrence.Source.AcceptanceId != row.AcceptanceId
            || record.Occurrence.Source.AcceptanceLineId != row.AcceptanceLineId || record.Physical.ReceiptId != row.ReceiptId) throw Failure(503);
        return record;
    }

    private static void Validate(PurchaseUnorderedPhysicalReceiptRecordV1 record)
    {
        if (!PurchaseUnorderedAcceptanceOwnerContractV1.Valid(record.Occurrence) || !PurchaseUnorderedPhysicalReceiptContractV1.Valid(record.Physical)
            || record.Occurrence.Source.Subject is not PurchaseUnorderedGoodsSubjectV1 goods || record.Occurrence.Declaration is not { } declaration
            || record.Stock is not { } stock || !Text(record.RecordedBy) || record.RecordedAtUtc == default || record.RecordedAtUtc.Offset != TimeSpan.Zero) throw Failure(503);
        var source = record.Occurrence.Source; var physical = record.Physical;
        if (stock.CompanyId != source.CompanyId || stock.ReceiptId != physical.ReceiptId || stock.AcceptanceId != source.AcceptanceId
            || stock.AcceptanceLineId != source.AcceptanceLineId || stock.AcceptanceVersion != source.Version.ToString(CultureInfo.InvariantCulture)
            || physical.ExpectedAcceptanceVersion != stock.AcceptanceVersion || stock.ProductId != goods.ProductId || stock.ProductVersion != goods.ProductVersion
            || stock.UnitId != source.UnitId || stock.UnitProfileId != record.Occurrence.UnitProfile.ProfileId
            || stock.UnitProfileVersion != record.Occurrence.UnitProfile.Version || stock.AcceptedQuantity != source.AcceptedQuantity
            || stock.BusinessDate != declaration.BusinessDate || stock.OccurredAtUtc != source.OccurredAtUtc
            || stock.LotId != physical.LotId || stock.LabelId != physical.LabelId || stock.MovementId != physical.MovementId
            || stock.QuantityKg != physical.MeasuredQuantityKg || stock.PieceCount != physical.PieceCount
            || stock.BaseQuantity != physical.BaseQuantity || physical.BaseQuantity is not null && physical.BaseQuantity != source.AcceptedQuantity
            || !Text(stock.LabelVersion) || !Text(stock.OriginalCorrelationId)) throw Failure(503);
    }

    private void RequireTransaction(Guid companyId)
    {
        if (companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId || !db.Database.IsRelational()
            || db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable
            || System.Transactions.Transaction.Current is not null) throw Failure(503);
    }
    private static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() && value.Length <= 128;
    private static PurchasingServiceException Failure(int status) => new(status, status == 400 ? "validation_failed"
        : status == 409 ? PurchasingProblemCodesV1.SameKeyPayloadMismatch : "service_unavailable");
}
