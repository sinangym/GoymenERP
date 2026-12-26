using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>A stock event without a voucher rule becomes one waiting document with its original event. It posts nothing.</summary>
public sealed class AccountingStockEventHoldStoreV1(AccountingDbContext db, ICompanyContext company, IAuditEventCollector audit, TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null) : IAccountingStockEventHoldStoreV1
{
    internal const string SourceConflict = "stock_event_source_conflict";

    public async Task HoldAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default)
    {
        if (db.ChangeTracker.HasChanges() || auditOwner is { HasPendingDrafts: true })
            throw new InvalidOperationException("Stok olayının kabulü başka bir bekleyen yazıyla birleştirilemez.");
        var held = AccountingStockEventHoldV1.Read(envelope, company);
        var companyId = envelope.CompanyId;
        var hash = AccountingInventoryCostSourceValidationV1.Sha256(envelope.PayloadJson);
        var known = await db.SourceDocumentAdmissions.AsNoTracking().Where(x => x.SourceDocumentId == held.SourceDocumentId)
            .Select(x => x.RequestHash).SingleOrDefaultAsync(cancellationToken);
        Fence(companyId);
        if (known is not null)
        {
            if (known == hash) return;
            throw new OutboxPermanentFailureException(SourceConflict, "Bu stok olayı başka içerikle zaten kayıtlı.");
        }

        var now = clock.GetUtcNow();
        db.SourceDocumentAdmissions.Add(new AccountingSourceDocumentAdmissionRow
        {
            CompanyId = companyId, SourceDocumentId = held.SourceDocumentId, DocumentKind = held.DocumentKind, InvoiceId = held.SourceId,
            FinalizedVersion = held.SourceVersion, SourceActorId = held.RecordedBy,
            IdempotencyKeyHash = AccountingInventoryCostSourceValidationV1.Sha256(held.DocumentKind + "|" + envelope.EventId.ToString("D")),
            RequestHash = hash, RequestJson = AccountingStockEventHoldV1.Freeze(envelope),
            Status = (int)AccountingSourceDocumentAdmissionStatusV1.Waiting, ReasonCode = held.Reason, AttemptCount = 1,
            Version = 1, FirstAttemptedAtUtc = now, LastAttemptedAtUtc = now, CorrelationId = envelope.CorrelationId, CreatedAtUtc = now, UpdatedAtUtc = now,
        });
        const string actor = "inbox." + AccountingStockEventHoldInboxV1.ConsumerName;
        audit.Enqueue(new AuditEventDraft(companyId, "accounting.stock-event.waiting.v1", "Accounting.SourceDocumentAdmission",
            held.SourceDocumentId.ToString("D"), "waiting", null, 1, AuditActorTypes.System, actor, actor, [], "{}",
            JsonSerializer.Serialize(new { held.SourceDocumentId, held.DocumentKind, held.SourceId, held.SourceVersion, held.Day }),
            "Stok olayı kaydedildi ve bekliyor; fiş oluşmadı.", JsonSerializer.Serialize(new { envelope.EventId, PayloadHash = hash }),
            AuditAiInvolvement.None, null, SourceChannels.System, null, null, envelope.CorrelationId,
            envelope.CausationId ?? envelope.EventId.ToString("D"), envelope.EventId.ToString("D")));
        try
        {
            Fence(companyId);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            db.ChangeTracker.Clear();
            auditOwner?.DiscardPending();
            throw;
        }
    }

    private void Fence(Guid companyId)
    {
        if (!company.IsResolved || companyId == Guid.Empty || company.CompanyId != companyId)
            throw new InvalidOperationException("Stok olayının şirket bağlamı değişti.");
    }
}
