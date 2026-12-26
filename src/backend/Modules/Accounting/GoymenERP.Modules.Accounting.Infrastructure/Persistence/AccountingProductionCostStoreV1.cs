using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>Production cost facts as Inventory sent them, and what they add up to. It posts nothing.</summary>
public sealed class AccountingProductionCostStoreV1(AccountingDbContext db, ICompanyContext company, IAuditEventCollector audit, TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null) : IAccountingProductionCostStoreV1
{
    internal const string SourceConflict = "production_cost_source_conflict";

    public async Task AcceptAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default)
    {
        if (db.ChangeTracker.HasChanges() || auditOwner is { HasPendingDrafts: true })
            throw new InvalidOperationException("Üretim maliyeti kabulü başka bir bekleyen yazıyla birleştirilemez.");
        var (material, output) = AccountingProductionCostInboxConsumerV1.Read(envelope, company);
        var companyId = envelope.CompanyId;
        var kind = material is null ? AccountingProductionCostFactKind.Output : AccountingProductionCostFactKind.Material;
        var (orderId, subjectId, revision) = material is null ? (output!.OrderId, output.GenerationId, output.Revision) : (material.OrderId, material.MovementId, material.Revision);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(envelope.PayloadJson)));
        // Two revisions of one record are compared one after the other, whichever delivery brings them; the lock ends with the transaction.
        var owned = db.Database.CurrentTransaction is not null;
        await using var transaction = owned ? null : await db.Database.BeginTransactionAsync(cancellationToken);
        await AccountingStore.LockUntilCommitAsync(db, $"goymen:accounting:production-cost:{companyId:N}:{kind}:{subjectId:N}",
            "Aynı üretim maliyeti kaydının başka bir sürümü işleniyor; hiçbir şey kaydedilmedi.", cancellationToken);
        var known = await db.ProductionCostFacts.AsNoTracking().Where(x => x.Id == envelope.EventId || x.Kind == kind && x.SubjectId == subjectId).ToArrayAsync(cancellationToken);
        Fence(companyId);
        if (known.SingleOrDefault(x => x.Id == envelope.EventId) is { } replay)
        {
            if (replay.SourceHash != hash) throw Conflict();
            return;
        }

        // One revision has one content, and a revision never moves a record to another order or changes what physically happened.
        if (known.Any(x => x.Revision == revision || x.OrderId != orderId)) throw Conflict();
        if (material is not null && known.Any(x => !AccountingProductionCostRulesV1.SamePhysicalMovement(x.SourceJson, material))) throw Conflict();

        var row = new AccountingProductionCostFactRow
        {
            Id = envelope.EventId, CompanyId = companyId, Kind = kind, OrderId = orderId, SubjectId = subjectId, Revision = revision, SourceHash = hash,
            SourceJson = envelope.PayloadJson, SourceOccurredAtUtc = envelope.OccurredAtUtc, SourceCorrelationId = envelope.CorrelationId, ReceivedAtUtc = clock.GetUtcNow(),
        };
        db.ProductionCostFacts.Add(row);
        const string actor = "inbox." + AccountingProductionCostInboxV1.ConsumerName;
        audit.Enqueue(new AuditEventDraft(companyId, "accounting.production-cost-fact.received.v1", "Accounting.ProductionCostFact", row.Id.ToString("D"), "Receive",
            null, 1, AuditActorTypes.System, actor, actor, [], "{}", envelope.PayloadJson, "Üretim maliyeti kaydı alındı; bu kayıttan fiş oluşmaz.", "{}",
            AuditAiInvolvement.None, null, SourceChannels.System, null, null, envelope.CorrelationId, envelope.CausationId ?? envelope.EventId.ToString("D"), envelope.EventId.ToString("D")));
        try
        {
            Fence(companyId);
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            db.ChangeTracker.Clear();
            auditOwner?.DiscardPending();
            throw;
        }
    }

    public async Task<AccountingProductionCostOverviewV1> ReadAsync(CancellationToken cancellationToken = default)
    {
        var companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        Fence(companyId);
        var rows = await db.ProductionCostFacts.AsNoTracking().Select(x => new { x.Kind, x.SourceJson }).ToListAsync(cancellationToken);
        Fence(companyId);
        return AccountingProductionCostRulesV1.Overview(companyId, rows.Where(x => x.Kind == AccountingProductionCostFactKind.Material).Select(x => x.SourceJson),
            rows.Where(x => x.Kind == AccountingProductionCostFactKind.Output).Select(x => x.SourceJson));
    }

    private static OutboxPermanentFailureException Conflict() => new OutboxPermanentFailureException(SourceConflict, "Üretim maliyeti aynı kimlikle farklı içerik taşıyor.");

    private void Fence(Guid companyId)
    {
        if (!company.IsResolved || companyId == Guid.Empty || company.CompanyId != companyId)
            throw new InvalidOperationException("Üretim maliyeti kaynağının şirket bağlamı değişti.");
    }
}
